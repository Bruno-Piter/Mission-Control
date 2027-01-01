using System.Net;
using BillingWorker;
using ServiceDefaults;
using Shared.Contracts;

namespace UnitTests;

public class PaymentProviderTests
{
    static readonly OrderCreated Order = new(Guid.NewGuid(), "ana", 120, "card", DateTimeOffset.UnixEpoch);

    /// <summary>Only these answers are worth waiting for. Any other goes to the console at once.</summary>
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(ProviderUnavailableException), true)]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(ProviderUnavailableException), true)]
    [InlineData(HttpStatusCode.InternalServerError, typeof(ChargeOutcomeUnknownException), true)]
    [InlineData(HttpStatusCode.GatewayTimeout, typeof(ChargeOutcomeUnknownException), true)]
    [InlineData(HttpStatusCode.Conflict, typeof(ChargeOutcomeUnknownException), true)]
    [InlineData(HttpStatusCode.BadRequest, typeof(UnexpectedProviderAnswerException), false)]
    [InlineData(HttpStatusCode.Unauthorized, typeof(UnexpectedProviderAnswerException), false)]
    public async Task What_the_provider_answers_decides_whether_waiting_will_help(HttpStatusCode answer, Type expected, bool worthWaiting)
    {
        using var http = new HttpClient(new Answers(answer, "")) { BaseAddress = new Uri("http://provider") };
        var provider = new PaymentProvider(http, TimeProvider.System);

        var exception = await Assert.ThrowsAsync(expected, () => provider.Charge(Order, CancellationToken.None));

        Assert.Equal(worthWaiting, TransientException.Find(exception) is not null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("<html>maintenance</html>")]
    [InlineData("""{"status":"approved"}""")]
    [InlineData("""{"status":"pending","reference":"ch_1"}""")]
    public async Task An_answer_that_is_not_clearly_an_approval_is_not_taken_for_one(string body)
    {
        using var http = new HttpClient(new Answers(HttpStatusCode.OK, body)) { BaseAddress = new Uri("http://provider") };
        var provider = new PaymentProvider(http, TimeProvider.System);

        await Assert.ThrowsAsync<UnexpectedProviderAnswerException>(() => provider.Charge(Order, CancellationToken.None));
    }

    sealed class Answers(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
