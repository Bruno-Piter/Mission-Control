using System.Net;
using System.Text.Json;
using BillingWorker.Data;
using Shared.Contracts;

namespace BillingWorker;

public sealed class PaymentProvider(HttpClient http, TimeProvider clock)
{
    public async Task<Charge> Charge(OrderCreated order, CancellationToken cancel)
    {
        var answer = await Ask(order, cancel);

        return answer switch
        {
            { Status: "approved", Reference: { Length: > 0 } reference } => Decided(reference, null),
            { Status: "declined" } => Decided(null, answer.Reason ?? "unknown"),
            _ => throw new UnexpectedProviderAnswerException("The provider answered 200 without a known status.")
        };

        Charge Decided(string? reference, string? declineReason) => new()
        {
            OrderId = order.OrderId,
            CustomerId = order.CustomerId,
            Amount = order.Amount,
            ProviderReference = reference,
            DeclineReason = declineReason,
            DecidedAt = clock.GetUtcNow()
        };
    }

    async Task<Answer?> Ask(OrderCreated order, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "charges");
        request.Headers.Add("Idempotency-Key", order.OrderId.ToString());
        request.Content = JsonContent.Create(new { order.OrderId, order.Amount, order.PaymentMethod });

        try
        {
            using var response = await http.SendAsync(request, cancel);

            return response.StatusCode switch
            {
                HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<Answer>(cancel),
                HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests =>
                    throw new ProviderUnavailableException($"The provider answered {(int)response.StatusCode}."),
                // 409 is how a provider says that the first call with this key is still running.
                HttpStatusCode.Conflict or >= HttpStatusCode.InternalServerError =>
                    throw new ChargeOutcomeUnknownException($"The provider answered {(int)response.StatusCode}."),
                _ => throw new UnexpectedProviderAnswerException($"The provider answered {(int)response.StatusCode}.")
            };
        }
        catch (JsonException exception)
        {
            throw new UnexpectedProviderAnswerException("The provider answered 200 with a body that is not the agreed JSON.", exception);
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError)
        {
            throw new ProviderUnavailableException("Could not connect to the provider.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new ChargeOutcomeUnknownException("No answer came back, and the charge may have been made.", exception);
        }
    }

    sealed record Answer(string? Status, string? Reference, string? Reason);
}
