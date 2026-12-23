using Kimlik.Application.Accounts;
using Microsoft.Extensions.Caching.Memory;

namespace Kimlik.Infrastructure.Email;

/// <summary>
/// For each account and kind of email, one a minute and ten a day, so that nobody can fill an inbox through the public
/// forms. Tracked in memory: with several instances each one keeps its own count, which still bounds the rate.
/// </summary>
internal sealed class AccountEmailThrottle(IMemoryCache cache) : IAccountEmailThrottle
{
    private const int DailyLimit = 10;

    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private readonly Lock _lock = new();

    public bool TryAcquire(Guid userId, AccountEmail kind)
    {
        var key = $"account-email:{userId:N}:{kind}";
        lock (_lock)
        {
            var today = cache.GetOrCreate($"{key}:day", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Day;
                return new Counter();
            })!;
            if (today.Count >= DailyLimit || cache.TryGetValue(key, out _))
            {
                return false;
            }

            cache.Set(key, true, Cooldown);
            today.Count++;
            return true;
        }
    }

    private sealed class Counter
    {
        public int Count { get; set; }
    }
}
