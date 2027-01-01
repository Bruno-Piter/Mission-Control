using AdminApi.Failures;
using Microsoft.AspNetCore.Builder;

namespace IntegrationTests.Support;

static class ConsoleClient
{
    public static Task<FailureGroup[]> GetGroups(this WebApplication console) => console.Read<FailureGroup[]>("api/failures");

    public static async Task<IReadOnlyList<FailureItem>> GetMessages(this WebApplication console, FailureGroup group) =>
        (await console.Read<MessagePage>($"api/failures/messages?queue={group.Queue}&errorType={group.ErrorType}")).Messages;

    public static Task<FailureDetail> GetFailure(this WebApplication console, Guid id) => console.Read<FailureDetail>($"api/failures/{id}");
}
