using System.Globalization;
using Kimlik.Infrastructure.Identity;

namespace Kimlik.Server.Tests.Mfa;

/// <summary>Computes authenticator codes the way an app would, for a key Kimlik handed out.</summary>
internal static class TotpCodes
{
    /// <summary>
    /// Codes for the previous, current and next 30-second steps, which Kimlik accepts in that order. It waits out the
    /// end of a step first, so all three stay within the accepted window while a test uses them.
    /// </summary>
    public static async Task<string[]> NextThreeAsync(string key)
    {
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30 >= 20)
        {
            await Task.Delay(TimeSpan.FromSeconds(11), TestContext.Current.CancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        return [At(key, now - Totp.StepLength), At(key, now), At(key, now + Totp.StepLength)];
    }

    /// <summary>The code an app shows at <paramref name="time"/>.</summary>
    public static string At(string key, DateTimeOffset time) =>
        Totp.Compute(Base32.Decode(key)!, Totp.StepAt(time)).ToString("D6", CultureInfo.InvariantCulture);
}
