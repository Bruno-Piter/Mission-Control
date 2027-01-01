using System.Text;
using AdminApi.Failures;
using RabbitMQ.Client;

namespace UnitTests;

public class FailedMessageTests
{
    static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    const string Envelope = """
        {
          "messageId": "01000000-0000-0000-0000-000000000001",
          "messageType": ["urn:message:Shared.Contracts:OrderCreated"],
          "message": { "orderId": "0199c0de-0000-7000-8000-000000000001", "amount": "120.50" }
        }
        """;

    [Fact]
    public void Reads_what_failed_why_and_when()
    {
        var failed = FailedMessage.Read("billing-ordercreated_error", With(new()
        {
            ["MT-Fault-ExceptionType"] = "BillingWorker.UnexpectedProviderAnswerException",
            ["MT-Fault-Message"] = "The provider answered 200 without a known status.",
            ["MT-Fault-Timestamp"] = "2027-01-01T03:02:11.5000000Z",
            ["MT-Activity-Id"] = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            ["MC-Times-Resent"] = 2
        }), Encoding.UTF8.GetBytes(Envelope), Now);

        Assert.Equal(("billing-ordercreated", "id-1", "OrderCreated"), (failed.Queue, failed.MessageKey, failed.MessageType));
        Assert.Equal((Guid.Parse("0199c0de-0000-7000-8000-000000000001"), 120.50m), (failed.OrderId, failed.Amount));
        Assert.Equal("UnexpectedProviderAnswerException", failed.ErrorType);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 3, 2, 11, 500, TimeSpan.Zero), failed.FailedAt);
        Assert.Equal("0af7651916cd43dd8448eb211c80319c", failed.TraceId);
        Assert.Equal(2, failed.TimesResent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("""{"messageType": "text", "message": []}""")]
    [InlineData("""{"messageType": [1], "message": {"orderId": 7, "amount": {}}}""")]
    [InlineData("""{"message": {"amount": "10000000000000000"}}""")]
    [InlineData("""{"messageType": ["half of a surrogate \ud800"], "message": {"amount": "1"}}""")]
    public void Anything_else_is_still_a_failure(string body)
    {
        var failed = FailedMessage.Read("billing-ordercreated_error", new BasicProperties(), Encoding.UTF8.GetBytes(body), Now);

        Assert.Equal(("unknown", null, null, Now), (failed.MessageType, failed.OrderId, failed.Amount, failed.FailedAt));
        Assert.StartsWith("sha256:", failed.MessageKey, StringComparison.Ordinal);
    }

    [Fact]
    public void A_header_with_a_nul_loses_the_nul_and_nothing_else()
    {
        var failed = FailedMessage.Read("q_error", With(new() { ["no\0te"] = "one\0two", ["count"] = 3L }), [], Now);

        Assert.Equal("""{"note":"onetwo","count":"3"}""", failed.Headers);
    }

    [Fact]
    public void Nothing_that_postgres_would_refuse_gets_through()
    {
        var properties = With(new() { ["MT-Fault-ExceptionType"] = $"Name.Space.{new string('x', 5000)}" });
        (properties.MessageId, properties.CorrelationId, properties.ContentType) = ("a\0b", "c\0d", "e\0f");

        var failed = FailedMessage.Read("q_error", properties, """{"messageType": ["urn:message:x\u0000y"]}"""u8.ToArray(), Now);

        Assert.Equal(("ab", "cd", "ef", "xy"), (failed.MessageKey, failed.CorrelationId, failed.ContentType, failed.MessageType));
        Assert.Equal(200, failed.ErrorType.Length);
    }

    [Fact]
    public void A_long_name_is_never_cut_in_the_middle_of_a_character()
    {
        // The last one takes two chars.
        var name = $"{new string('x', 199)}\ud83d\ude00";
        var body = Encoding.UTF8.GetBytes($$"""{"messageType": ["urn:message:{{name}}y"]}""");

        Assert.Equal(name, FailedMessage.Read("q_error", new BasicProperties(), body, Now).MessageType);
    }

    [Theory]
    [InlineData("billing-ordercreated_error", "billing-ordercreated")]
    [InlineData("billing-ordercreated_skipped", "billing-ordercreated")]
    [InlineData("billing-ordercreated", null)]
    public void Knows_which_queue_a_failure_came_from(string queue, string? origin) =>
        Assert.Equal(origin, FailedMessage.OriginOf(queue));

    // Text arrives from the broker as bytes.
    static BasicProperties With(Dictionary<string, object?> headers) => new()
    {
        MessageId = "id-1",
        Headers = headers.ToDictionary(h => h.Key, h => h.Value is string text ? Encoding.UTF8.GetBytes(text) : h.Value)
    };
}
