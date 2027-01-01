using AdminApi.Data;
using MassTransit;
using Shared.Contracts;

namespace AdminApi.Resending;

public sealed class ReprocessedConsumer(ConsoleDbContext db) : IConsumer<MessageReprocessed>
{
    public Task Consume(ConsumeContext<MessageReprocessed> context) =>
        db.Close(context.Message.FailureId, context.Message.TimesResent, context.Message.ReprocessedAtUtc, context.CancellationToken);
}
