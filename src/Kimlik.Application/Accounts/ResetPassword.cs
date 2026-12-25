using Kimlik.Application.Abstractions;
using Kimlik.Domain.Auditing;
using Kimlik.Domain.Common;
using Kimlik.Domain.Users;
using Microsoft.AspNetCore.Identity;

namespace Kimlik.Application.Accounts;

public sealed record ResetPasswordCommand(Guid UserId, string Token, string NewPassword);

/// <summary>
/// Sets a new password with the token from the reset email. Every existing session and token of the user
/// is revoked, because a reset usually means the old password can no longer be trusted, and a lockout is lifted.
/// When the address was not verified yet, the reset is the first proof that the person owns it, so the account is handed
/// to them with the new password only (<see cref="AddressOwnership"/>). When it was, but the account had no password,
/// accounts at other providers linked before are unlinked. A verified account keeps its passkeys and its second factor, or
/// whoever reads the inbox could get around them.
/// </summary>
public sealed class ResetPasswordHandler(
    UserManager<User> userManager,
    AddressOwnership ownership,
    IUserSessions sessions,
    IKimlikDbContext context,
    IAuditLog auditLog)
{
    public async Task<Result> HandleAsync(ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(command.UserId.ToString());
        if (user is not { CanSignIn: true })
        {
            return AccountErrors.InvalidLink;
        }

        var hadPassword = await userManager.HasPasswordAsync(user);
        await using var transaction = await context.BeginTransactionAsync(cancellationToken);

        var result = await userManager.ResetPasswordAsync(user, command.Token, command.NewPassword);
        if (!result.Succeeded)
        {
            return result.Errors.Any(error => error.Code == new IdentityErrorDescriber().InvalidToken().Code)
                ? AccountErrors.InvalidLink
                : AccountErrors.FromIdentity(result.Errors);
        }

        // Lifts a lockout, as sign-in does not tell a locked account apart: whoever guessed at the old password gains nothing
        // from it now.
        if (user.LockoutEnd is not null || user.AccessFailedCount > 0)
        {
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            await userManager.UpdateAsync(user);
        }

        if (!user.EmailConfirmed)
        {
            // Following the link sent to the address proves the person owns it.
            await ownership.HandOverAsync(user, "password_reset", cancellationToken, keepPassword: true);
        }
        else if (!hadPassword)
        {
            foreach (var login in await userManager.GetLoginsAsync(user))
            {
                await userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
                auditLog.Record(
                    AuditActions.UserLoginUnlinked,
                    AuditSubject.User(user.Id),
                    new Dictionary<string, object?> { ["provider"] = login.LoginProvider, ["reason"] = "password_reset" },
                    AuditActor.User(user.Id));
            }
        }

        await sessions.RevokeAllAsync(user.Id, cancellationToken);

        auditLog.Record(AuditActions.UserPasswordReset, AuditSubject.User(user.Id), actor: AuditActor.User(user.Id));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success();
    }
}
