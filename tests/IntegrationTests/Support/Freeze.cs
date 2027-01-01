using System.Data.Common;
using BillingWorker;
using BillingWorker.Data;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace IntegrationTests.Support;

public enum DiesAfter
{
    Charging,
    Saving,
    Publishing
}

/// <summary>
/// Stops a billing worker for good right after one step. With its connection cut as well, the
/// broker sees what it would see if the process had died there: a message without an ack and a
/// dead socket.
/// </summary>
public sealed class Freeze(DiesAfter step) : IDisposable
{
    readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource _forever = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

    public void Install(WebApplicationBuilder builder)
    {
        switch (step)
        {
            case DiesAfter.Charging:
                builder.Services.AddHttpClient<PaymentProvider>().AddHttpMessageHandler(() => new AfterCharging(this));
                break;
            case DiesAfter.Saving:
                builder.Services.ConfigureDbContext<BillingDbContext>(options => options.AddInterceptors(new AfterSaving(this)));
                break;
            case DiesAfter.Publishing:
                builder.Services.AddPublishObserver(_ => new AfterPublishing(this));
                break;
        }
    }

    // Lets go only when the test is over, so that the host can stop.
    public void Dispose() => _forever.TrySetCanceled();

    Task Hold()
    {
        _reached.TrySetResult();
        return _forever.Task;
    }

    sealed class AfterCharging(Freeze freeze) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            await freeze.Hold();
            return response;
        }
    }

    sealed class AfterSaving(Freeze freeze) : DbCommandInterceptor
    {
        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("INSERT INTO charges", StringComparison.Ordinal))
                await freeze.Hold();
            return result;
        }
    }

    sealed class AfterPublishing(Freeze freeze) : IPublishObserver
    {
        public Task PrePublish<T>(PublishContext<T> context) where T : class => Task.CompletedTask;
        public Task PostPublish<T>(PublishContext<T> context) where T : class => freeze.Hold();
        public Task PublishFault<T>(PublishContext<T> context, Exception exception) where T : class => Task.CompletedTask;
    }
}
