using Kimlik.Application.Abstractions;
using Kimlik.Application.ApiKeys;
using Kimlik.Application.Mfa;
using Kimlik.Domain.Auditing;
using Kimlik.Domain.Users;
using Microsoft.AspNetCore.Identity;

namespace Kimlik.Application.Accounts;

/// <summary>
/// Hands an account whose address was never verified to the person who just proved that they own the address, with a code
/// sent to it, a password reset or their organization's provider. Whoever registered the address may be somebody else (pre-account
/// hijacking), so what the account signed in with before goes: its password, accounts at other providers, passkeys,
/// second factor, phone number and API keys. Its sessions end too.
/// </summary>
public sealed class AddressOwnership(
    UserManager<User> userManager,
    TwoFactor twoFactor,
    ApiKeyStore apiKeys,
    IUserSessions sessions,
    IAuditLog auditLog,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Verifies the address and removes the earlier credentials, in the caller's transaction. <paramref name="reason"/> is
    /// what proved the ownership, for the audit log; <paramref name="keepPassword"/> spares a password the owner just set.
    /// </summary>
    /// <returns>Whether there was any earlier way to sign in.</returns>
    public async Task<bool> HandOverAsync(User user, string reason, CancellationToken cancellationToken, bool keepPassword = false)
    {
        if (user.EmailConfirmed)
        {
            throw new InvalidOperationException("The address was verified before, so the account has its owner already.");
        }

        var removed = await ClearCredentialsAsync(user, reason, keepPassword);
        await apiKeys.RevokeAllOfUserAsync(user.Id, reason, cancellationToken);
        user.MarkEmailVerified(timeProvider.GetUtcNow());
        await userManager.UpdateAsync(user);
        await userManager.UpdateSecurityStampAsync(user);
        await sessions.RevokeAllAsync(user.Id, cancellationToken);
        return removed;
    }

    private async Task<bool> ClearCredentialsAsync(User user, string reason, bool keepPassword)
    {
        var removed = false;
        void Record(string action, string? provider = null)
        {
            removed = true;
            var data = new Dictionary<string, object?> { ["reason"] = reason };
            if (provider is not null)
            {
                data["provider"] = provider;
            }

            auditLog.Record(action, AuditSubject.User(user.Id), data, AuditActor.User(user.Id));
        }

        foreach (var login in await userManager.GetLoginsAsync(user))
        {
            await userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
            Record(AuditActions.UserLoginUnlinked, login.LoginProvider);
        }

        if (!keepPassword && await userManager.HasPasswordAsync(user))
        {
            await userManager.RemovePasswordAsync(user);
            Record(AuditActions.UserPasswordRemoved);
        }

        foreach (var passkey in await userManager.GetPasskeysAsync(user))
        {
            await userManager.RemovePasskeyAsync(user, passkey.CredentialId);
            Record(AuditActions.UserPasskeyRemoved);
        }

        if (user.TwoFactorEnabled || await userManager.GetAuthenticatorKeyAsync(user) is not null)
        {
            await twoFactor.ClearAsync(user);
            Record(AuditActions.UserMfaReset);
        }

        if (user.PhoneNumber is not null)
        {
            await userManager.SetPhoneNumberAsync(user, null);
            Record(AuditActions.UserPhoneNumberRemoved);
        }

        return removed;
    }
}
