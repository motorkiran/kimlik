using Kimlik.Application.Abstractions;
using Kimlik.Domain.Auditing;
using Kimlik.Domain.Common;
using Kimlik.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Kimlik.Application.Accounts;

public sealed record ConfirmEmailCommand(Guid UserId, string Token);

/// <summary>The address a verification link is for.</summary>
public sealed record EmailToConfirm(string Email, bool AlreadyVerified);

/// <summary>Confirms an email address with the token from the verification email.</summary>
public sealed class ConfirmEmailHandler(
    UserManager<User> userManager, IKimlikDbContext context, IAuditLog auditLog, IOptions<IdentityOptions> identity)
{
    /// <summary>What the link would confirm, without confirming it.</summary>
    public async Task<Result<EmailToConfirm>> FindAsync(ConfirmEmailCommand command)
    {
        if (await userManager.FindByIdAsync(command.UserId.ToString()) is not { } user)
        {
            return AccountErrors.InvalidLink;
        }

        return user.EmailConfirmed
            || await userManager.VerifyUserTokenAsync(
                user, identity.Value.Tokens.EmailConfirmationTokenProvider, UserManager<User>.ConfirmEmailTokenPurpose, command.Token)
                ? new EmailToConfirm(user.Email!, user.EmailConfirmed)
                : AccountErrors.InvalidLink;
    }

    public async Task<Result> HandleAsync(ConfirmEmailCommand command, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(command.UserId.ToString());
        if (user is null)
        {
            return AccountErrors.InvalidLink;
        }

        if (user.EmailConfirmed)
        {
            return Result.Success();
        }

        var result = await userManager.ConfirmEmailAsync(user, command.Token);
        if (!result.Succeeded)
        {
            return AccountErrors.InvalidLink;
        }

        auditLog.Record(AuditActions.UserEmailVerified, AuditSubject.User(user.Id), actor: AuditActor.User(user.Id));
        await context.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}
