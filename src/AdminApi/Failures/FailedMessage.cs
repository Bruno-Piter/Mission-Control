using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using ServiceDefaults;

namespace AdminApi.Failures;

/// <summary>
/// What can be read from a message in an error queue. Any part of it may be missing or broken, and
/// it still has to be stored, or it would hold up every failure behind it.
/// </summary>
public sealed record FailedMessage(
    string Queue,
    string MessageKey,
    string MessageType,
    Guid? OrderId,
    decimal? Amount,
    string ErrorType,
    string ErrorMessage,
    string? StackTrace,
    DateTimeOffset FailedAt,
    int TimesResent,
    string? TraceId,
    string? ContentType,
    string? CorrelationId,
    byte[] Body,
    string Headers)
{
    // MassTransit moves here what threw, and what none of the consumers of the queue recognised.
    const string Error = "_error";
    const string Skipped = "_skipped";

    /// <summary>The queue a failure queue belongs to, or null when the name is of an ordinary queue.</summary>
    public static string? OriginOf(string queue) =>
        queue.EndsWith(Error, StringComparison.Ordinal) ? queue[..^Error.Length]
        : queue.EndsWith(Skipped, StringComparison.Ordinal) ? queue[..^Skipped.Length]
        : null;

    public static FailedMessage Read(string failureQueue, IReadOnlyBasicProperties properties, byte[] body, DateTimeOffset now)
    {
        var headers = new Dictionary<string, string?>();
        foreach (var (name, value) in properties.Headers ?? new Dictionary<string, object?>())
            headers[Text(name)!] = Text(value);
        var envelope = Envelope.Read(body);
        var wasSkipped = failureQueue.EndsWith(Skipped, StringComparison.Ordinal);

        return new FailedMessage(
            Queue: OriginOf(failureQueue) ?? failureQueue,
            MessageKey: Text(properties.MessageId) is { Length: > 0 } id ? id : $"sha256:{Convert.ToHexStringLower(SHA256.HashData(body))}",
            MessageType: LastPart(envelope.MessageType) ?? "unknown",
            envelope.OrderId,
            envelope.Amount,
            ErrorType: wasSkipped ? "UnknownMessageType" : LastPart(headers.GetValueOrDefault("MT-Fault-ExceptionType")) ?? "unknown",
            ErrorMessage: wasSkipped ? "No consumer of this queue takes this type of message." : headers.GetValueOrDefault("MT-Fault-Message") ?? "",
            StackTrace: headers.GetValueOrDefault("MT-Fault-StackTrace"),
            // When it failed, not when it was read: this service may have been away for an hour.
            FailedAt: DateTimeOffset.TryParse(headers.GetValueOrDefault("MT-Fault-Timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUniversalTime() : now,
            TimesResent: int.TryParse(headers.GetValueOrDefault(ResendHeaders.Times), CultureInfo.InvariantCulture, out var times) ? times : 0,
            TraceId: ActivityContext.TryParse(headers.GetValueOrDefault("MT-Activity-Id"), null, out var activity) ? activity.TraceId.ToString() : null,
            Text(properties.ContentType),
            Text(properties.CorrelationId),
            body,
            Headers: JsonSerializer.Serialize(headers));
    }

    /// <summary>PostgreSQL has no room for a NUL in text.</summary>
    static string? Text(object? value) => value switch
    {
        null => null,
        byte[] bytes => Encoding.UTF8.GetString(bytes).Replace("\0", ""),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)?.Replace("\0", "")
    };

    /// <summary>
    /// The type without its namespace. Cut short, because one of them goes into an index, and never
    /// in the middle of a character, because PostgreSQL takes no half of one.
    /// </summary>
    static string? LastPart(string? name) =>
        name?.Split('.', ':', '+')[^1] is { } last ? string.Concat(last.EnumerateRunes().Take(200)) : null;

    /// <summary>The part of a MassTransit envelope the console shows. Empty when the body is something else.</summary>
    readonly record struct Envelope(string? MessageType, Guid? OrderId, decimal? Amount)
    {
        /// <summary>The first number that does not fit in a numeric(18,2).</summary>
        const decimal TooLarge = 10_000_000_000_000_000m;

        public static Envelope Read(byte[] body)
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                var type = Find(root, "messageType") is { ValueKind: JsonValueKind.Array } types ? types.EnumerateArray().FirstOrDefault() : default;
                var message = Find(root, "message");

                return new Envelope(
                    type.ValueKind is JsonValueKind.String ? Text(type.GetString()) : null,
                    Find(message, "orderId") is { ValueKind: JsonValueKind.String } id && id.TryGetGuid(out var order) ? order : null,
                    // MassTransit writes decimals as strings, to keep every digit.
                    decimal.TryParse(Find(message, "amount").ToString(), CultureInfo.InvariantCulture, out var amount)
                        && Math.Abs(decimal.Round(amount, 2)) < TooLarge ? amount : null);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                // The second one comes from text that is valid JSON and not valid Unicode.
                return default;
            }
        }

        static JsonElement Find(JsonElement parent, string name) =>
            parent.ValueKind is JsonValueKind.Object && parent.TryGetProperty(name, out var child) ? child : default;
    }
}
