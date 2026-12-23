using Kimlik.Application.Accounts;
using Kimlik.Infrastructure.Email;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;

namespace Kimlik.Infrastructure.Tests.Email;

public sealed class AccountEmailThrottleTests
{
    [Fact]
    public void Account_GetsOneEmailOfAKindAMinute_AndTenADay()
    {
        var clock = new Clock();
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = clock });
        var throttle = new AccountEmailThrottle(cache);
        var user = Guid.NewGuid();

        for (var email = 0; email < 10; email++)
        {
            throttle.TryAcquire(user, AccountEmail.PasswordReset).ShouldBeTrue();
            throttle.TryAcquire(user, AccountEmail.PasswordReset).ShouldBeFalse("one a minute");
            clock.UtcNow += TimeSpan.FromMinutes(2);
        }

        throttle.TryAcquire(user, AccountEmail.PasswordReset).ShouldBeFalse("ten a day");
        throttle.TryAcquire(user, AccountEmail.EmailVerification).ShouldBeTrue("each kind has a budget of its own");
        throttle.TryAcquire(Guid.NewGuid(), AccountEmail.PasswordReset).ShouldBeTrue("and so has each account");

        clock.UtcNow += TimeSpan.FromDays(1);
        throttle.TryAcquire(user, AccountEmail.PasswordReset).ShouldBeTrue();
    }

    private sealed class Clock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }
}
