using AdminApi.Data;

namespace AdminApi.Situation;

/// <summary>Remembers since when each condition holds, which one sample cannot tell.</summary>
/// <param name="open">What had not ended when the console last stopped.</param>
public sealed class Timeline(IEnumerable<Occurrence> open)
{
    readonly Dictionary<(ConditionKind, string), Occurrence> _open = open.ToDictionary(occurrence => (occurrence.Kind, occurrence.Subject));
    readonly Dictionary<(ConditionKind, string), DateTimeOffset> _firstSeen = [];

    /// <summary>Takes in what is wrong now. Gives back what is worth showing and what has to be written down.</summary>
    public (IReadOnlyList<Condition> Showing, IReadOnlyList<Occurrence> Changed) Follow(IReadOnlyList<Condition> seen, DateTimeOffset now)
    {
        var showing = new List<Condition>();
        var changed = new List<Occurrence>();

        foreach (var condition in seen)
        {
            var key = (condition.Kind, condition.Subject);
            if (!_open.TryGetValue(key, out var occurrence))
            {
                var since = condition.Since ?? _firstSeen.GetValueOrDefault(key, now);
                _firstSeen[key] = since;
                if (now - since < condition.Kind.Patience())
                    continue;

                _open[key] = occurrence = new Occurrence { Kind = condition.Kind, Subject = condition.Subject, StartedAt = since, Count = condition.Count };
                changed.Add(occurrence);
            }
            else if (condition.Count > occurrence.Count)
            {
                occurrence.Count = condition.Count;
                changed.Add(occurrence);
            }

            showing.Add(condition with { Since = occurrence.StartedAt });
        }

        var still = seen.Select(condition => (condition.Kind, condition.Subject)).ToHashSet();
        foreach (var key in _firstSeen.Keys.Except(still).ToList())
            _firstSeen.Remove(key);
        foreach (var key in _open.Keys.Except(still).ToList())
        {
            _open.Remove(key, out var occurrence);
            occurrence!.EndedAt = now;
            changed.Add(occurrence);
        }

        return (showing, changed);
    }
}
