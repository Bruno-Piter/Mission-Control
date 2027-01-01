using AdminApi.Data;

namespace AdminApi.Situation;

/// <summary>Remembers since when each condition holds, which one sample cannot tell.</summary>
public sealed class Timeline
{
    readonly Dictionary<(ConditionKind Kind, string Subject), (Occurrence Occurrence, Condition Latest)> _open = [];
    readonly Dictionary<(ConditionKind Kind, string Subject), DateTimeOffset> _firstSeen = [];
    readonly List<Occurrence> _repeated = [];

    /// <param name="open">What had not ended when the console last stopped.</param>
    public Timeline(IEnumerable<Occurrence> open)
    {
        foreach (var occurrence in open.OrderBy(occurrence => occurrence.StartedAt))
        {
            var (kind, subject) = (occurrence.Kind, occurrence.Subject);
            // Two consoles on the same database write the same outage twice. One row goes on.
            if (!_open.TryAdd((kind, subject), (occurrence, new Condition(kind, subject, occurrence.Count, occurrence.StartedAt))))
                _repeated.Add(occurrence);
        }
    }

    /// <summary>Takes in what is wrong now. Gives back what is worth showing and what has to be written down.</summary>
    /// <param name="cannotTell">Whether a kind of condition could not be checked this time.</param>
    public (IReadOnlyList<Condition> Showing, IReadOnlyList<Occurrence> Changed) Follow(
        IReadOnlyList<Condition> seen, Func<ConditionKind, bool> cannotTell, DateTimeOffset now)
    {
        var showing = new List<Condition>();
        var changed = new List<Occurrence>();
        var changing = new HashSet<string>();

        foreach (var condition in seen)
        {
            var key = (condition.Kind, condition.Subject);
            Occurrence occurrence;
            if (_open.TryGetValue(key, out var open))
            {
                occurrence = open.Occurrence;
                if (condition.Count > occurrence.Count)
                {
                    occurrence.Count = condition.Count;
                    changed.Add(occurrence);
                }
            }
            else
            {
                var since = condition.Since ?? _firstSeen.GetValueOrDefault(key, now);
                _firstSeen[key] = since;
                if (now - since < condition.Kind.Patience())
                {
                    if (condition.Kind.IsStateOfService())
                        changing.Add(condition.Subject);
                    continue;
                }

                occurrence = new Occurrence { Kind = condition.Kind, Subject = condition.Subject, StartedAt = since, Count = condition.Count };
                changed.Add(occurrence);
            }

            var known = condition with { Since = occurrence.StartedAt };
            _open[key] = (occurrence, known);
            showing.Add(known);
        }

        var still = seen.Select(condition => (condition.Kind, condition.Subject)).ToHashSet();
        foreach (var key in _firstSeen.Keys.Except(still).Where(key => !cannotTell(key.Kind)).ToList())
            _firstSeen.Remove(key);
        foreach (var (key, open) in _open.ExceptBy(still, open => open.Key).ToList())
        {
            if (cannotTell(key.Kind) || (key.Kind.IsStateOfService() && changing.Contains(key.Subject)))
            {
                showing.Add(open.Latest);
                continue;
            }

            _open.Remove(key);
            End(open.Occurrence);
        }

        _repeated.ForEach(End);
        _repeated.Clear();
        return ([.. showing.OrderBy(condition => condition.Kind)], changed);

        void End(Occurrence occurrence)
        {
            occurrence.EndedAt = now;
            changed.Add(occurrence);
        }
    }
}
