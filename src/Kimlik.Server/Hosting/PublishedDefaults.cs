using System.Security.Cryptography;
using Kimlik.Application.Bootstrap;
using Kimlik.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace Kimlik.Server.Hosting;

/// <summary>
/// Refuses to start on a public address with the master key or the administrator's password of <c>compose.yaml</c> and
/// <c>appsettings.Development.json</c>, which anyone can read. On this machine they keep working.
/// </summary>
internal sealed partial class PublishedDefaults(IConfiguration configuration, ILogger<PublishedDefaults> logger) : IValidateOptions<ServerOptions>
{
    /// <summary>Changing the values in those files takes adding the new ones here.</summary>
    private const string MasterKey = "Hx+waeuN8N26ESEiMOsJMWTYMN5CjUbcDE3uSZqtbnE=";
    private const string AdminPassword = "development-only-password";

    public ValidateOptionsResult Validate(string? name, ServerOptions options)
    {
        // An address that is missing or malformed has an error of its own.
        if (options.PublicUrl is not { IsAbsoluteUri: true } publicUrl || IsThisMachine(publicUrl))
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        var security = configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>();
        if (IsPublishedKey(security?.MasterKey))
        {
            if (security!.AllowPublishedMasterKey)
            {
                LogPublishedMasterKey(logger);
            }
            else
            {
                failures.Add($"""
                    {SecurityOptions.SectionName}:MasterKey is the key published in compose.yaml, which works only while {ServerOptions.SectionName}:PublicUrl is this machine.
                    For a new installation, generate a key with 'openssl rand -base64 32'. An installation that already stored data with the published key cannot read it with another one: to start it, set {SecurityOptions.SectionName}:AllowPublishedMasterKey to true (Kimlik__Security__AllowPublishedMasterKey=true as an environment variable), and replace the key as docs/deployment.md describes.
                    """);
            }
        }

        var bootstrap = configuration.GetSection(BootstrapOptions.SectionName).Get<BootstrapOptions>();
        if (bootstrap?.AdminPassword == AdminPassword)
        {
            failures.Add($"""
                {BootstrapOptions.SectionName}:AdminPassword is the password published in compose.yaml, which works only while {ServerOptions.SectionName}:PublicUrl is this machine.
                For a new installation, choose another one. If the administrator exists already, remove {BootstrapOptions.SectionName}:AdminEmail and AdminPassword, and change the administrator's password if it is still the published one.
                """);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>Loopback addresses, and names under <c>localhost</c>, which never leave the machine (RFC 6761).</summary>
    private static bool IsThisMachine(Uri url) =>
        url.IsLoopback || url.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>Compares the bytes, since base64 allows white space.</summary>
    private static bool IsPublishedKey(string? value)
    {
        Span<byte> key = stackalloc byte[SecurityOptions.MasterKeySizeInBytes + 1];
        return Convert.TryFromBase64String(value ?? string.Empty, key, out var length)
            && CryptographicOperations.FixedTimeEquals(key[..length], Convert.FromBase64String(MasterKey));
    }

    [LoggerMessage(LogLevel.Warning, "Kimlik runs with the master key published in compose.yaml: whoever gets a copy of the database can read its secrets. Replace the key as docs/deployment.md describes")]
    private static partial void LogPublishedMasterKey(ILogger logger);
}
