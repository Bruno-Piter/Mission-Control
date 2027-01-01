using System.Net;
using System.Net.Http.Json;
using AdminApi.Data;
using AdminApi.Discarding;
using AdminApi.Failures;
using AdminApi.Resending;
using Microsoft.AspNetCore.Builder;

namespace IntegrationTests.Support;

static class ConsoleClient
{
    public static Task<FailureGroup[]> GetGroups(this WebApplication console) => console.Read<FailureGroup[]>("api/failures");

    /// <summary>Waits until there is one group and it has this many open failures.</summary>
    public static async Task<FailureGroup> OnlyGroup(this WebApplication console, int open)
    {
        await Eventually.Is(
            async () => await console.GetGroups() is [var group] && group.Open == open,
            () => $"one group with {open} open");
        return Assert.Single(await console.GetGroups());
    }

    public static async Task<IReadOnlyList<FailureItem>> GetMessages(this WebApplication console, FailureGroup group) =>
        (await console.Read<MessagePage>($"api/failures/messages?queue={group.Queue}&errorType={group.ErrorType}")).Messages;

    public static Task<FailureDetail> GetFailure(this WebApplication console, Guid id) => console.Read<FailureDetail>($"api/failures/{id}");

    /// <summary>Asks for what the group showed when it was read, as the screen does.</summary>
    public static Task<HttpResponseMessage> Resend(this WebApplication console, FailureGroup group, int? limit = null) =>
        console.Post("api/resends", new ResendRequest(group.Queue, group.ErrorType, group.LastFailedAt, limit));

    public static Task<HttpResponseMessage> Resend(this WebApplication console, Guid failure) =>
        console.Post($"api/failures/{failure}/resend");

    public static Task<HttpResponseMessage> Discard(this WebApplication console, FailureGroup group) =>
        console.Post("api/discards", new GroupDiscard(group.Queue, group.ErrorType, group.LastFailedAt, DiscardReason.TestData));

    public static async Task<Guid> Accepted(this Task<HttpResponseMessage> request)
    {
        using var answer = await request;
        Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<ResendAccepted>())!.Id;
    }

    public static Task<ResendProgress> GetResend(this WebApplication console, Guid id) => console.Read<ResendProgress>($"api/resends/{id}");

    /// <summary>Waits until nothing is left to send.</summary>
    public static async Task<ResendProgress> Finished(this WebApplication console, Guid id)
    {
        await Eventually.Is(async () => (await console.GetResend(id)).FinishedAt is not null, () => "the resend to finish");
        return await console.GetResend(id);
    }
}
