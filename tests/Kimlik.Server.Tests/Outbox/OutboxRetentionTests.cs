using Kimlik.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Kimlik.Server.Tests.Outbox;

/// <summary>Messages carry personal data, such as phone numbers, so none stays for good once Kimlik is done with it.</summary>
public sealed class OutboxRetentionTests(KimlikServerFixture server)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MessagesPastTheRetentionPeriod_AreDeleted_WhetherDeliveredOrFailed()
    {
        var delivered = await StoreAsync(OutboxMessageStatus.Processed, due: Ago(8), processed: Ago(8));
        var failed = await StoreAsync(OutboxMessageStatus.Failed, due: Ago(8), processed: Ago(8));
        var failedBeforeTheTimeWasKept = await StoreAsync(OutboxMessageStatus.Failed, due: Ago(8), processed: null);
        var deliveredLately = await StoreAsync(OutboxMessageStatus.Processed, due: Ago(8), processed: Ago(6));
        var failedLately = await StoreAsync(OutboxMessageStatus.Failed, due: Ago(8), processed: Ago(6));
        Guid[] all = [delivered, failed, failedBeforeTheTimeWasKept, deliveredLately, failedLately];

        // Every instance cleans up when it starts, then every hour.
        await using var instance = server.WithWebHostBuilder(_ => { });
        await KimlikServerFixture.WaitUntilReadyAsync(instance);

        List<Guid> remaining;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken);
            remaining = await server.QueryDatabaseAsync(context => context.OutboxMessages
                .Where(message => all.Contains(message.Id)).Select(message => message.Id).ToListAsync(CancellationToken));
        }
        while (remaining.Count > 2 && DateTimeOffset.UtcNow < deadline);

        remaining.ShouldBe([deliveredLately, failedLately], ignoreOrder: true);
    }

    [Fact]
    public async Task MessageThatFailsForGood_KeepsWhenItDid()
    {
        var message = await StoreAsync(OutboxMessageStatus.Pending, due: Ago(8), processed: null, attempts: 9);

        OutboxMessage stored;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken);
            stored = await server.QueryDatabaseAsync(context => context.OutboxMessages.AsNoTracking().SingleAsync(stored => stored.Id == message, CancellationToken));
        }
        while (stored.Status == OutboxMessageStatus.Pending && DateTimeOffset.UtcNow < deadline);

        stored.Status.ShouldBe(OutboxMessageStatus.Failed);
        stored.ProcessedAt.ShouldNotBeNull().ShouldBe(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    private static DateTimeOffset Ago(int days) => DateTimeOffset.UtcNow - TimeSpan.FromDays(days);

    private Task<Guid> StoreAsync(OutboxMessageStatus status, DateTimeOffset due, DateTimeOffset? processed, int attempts = 10) =>
        server.QueryDatabaseAsync(async context =>
        {
            // No handler takes this type, so delivering it fails.
            var message = new OutboxMessage
            {
                Type = "nobody-handles-this",
                Payload = "{}",
                OccurredAt = due,
                Status = status,
                Attempts = attempts,
                NextAttemptAt = due,
                ProcessedAt = processed,
            };
            context.Add(message);
            await context.SaveChangesAsync(CancellationToken);
            return message.Id;
        });
}
