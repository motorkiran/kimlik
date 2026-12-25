using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kimlik.Server.Tests.Hosting;

/// <summary>
/// The key and the password in <c>compose.yaml</c> are public: they get people started on their own machine, and
/// Kimlik refuses to start with them anywhere else.
/// </summary>
public sealed partial class PublishedDefaultsTests(KimlikServerFixture server)
{
    private const string PublishedKey = "Hx+waeuN8N26ESEiMOsJMWTYMN5CjUbcDE3uSZqtbnE=";
    private const string PublishedPassword = "development-only-password";

    [Theory]
    [InlineData("https://id.example.com/")]
    [InlineData("https://192.168.1.20/")]
    [InlineData("https://localhost.example.com/")]
    public async Task PublishedMasterKey_StopsKimlikFromStarting_OnAPublicAddress(string publicUrl)
    {
        await using var kimlik = With(publicUrl, masterKey: PublishedKey);

        var message = Should.Throw<OptionsValidationException>(() => kimlik.CreateClient()).Message;

        message.ShouldContain("Kimlik:Security:MasterKey");
        message.ShouldContain("openssl rand -base64 32");
        message.ShouldContain("Kimlik:Security:AllowPublishedMasterKey");
        message.ShouldContain("Kimlik__Security__AllowPublishedMasterKey=true");
    }

    [Fact]
    public async Task PublishedPassword_StopsKimlikFromStarting_OnAPublicAddress()
    {
        await using var kimlik = With("https://id.example.com/", password: PublishedPassword, allowPublishedKey: "true");

        var message = Should.Throw<OptionsValidationException>(() => kimlik.CreateClient()).Message;

        message.ShouldContain("Kimlik:Bootstrap:AdminPassword");
        message.ShouldNotContain(PublishedPassword);
    }

    [Theory]
    [InlineData("http://localhost:8080/")]
    [InlineData("http://127.0.0.1:8080/")]
    [InlineData("http://[::1]:8080/")]
    [InlineData("http://kimlik.localhost:8080/")]
    public async Task PublishedValues_Work_OnThisMachine(string publicUrl)
    {
        await using var kimlik = With(publicUrl, PublishedKey, PublishedPassword);

        Should.NotThrow(() => kimlik.Services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    public async Task InstallationThatAlreadyUsesThePublishedKey_KeepsStarting_WhenItSaysSo()
    {
        await using var kimlik = With("https://id.example.com/", masterKey: PublishedKey, allowPublishedKey: "true");

        Should.NotThrow(() => kimlik.Services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    public async Task EmptyBootstrapSettings_MeanNone()
    {
        // The production compose file passes them on empty once the administrator exists.
        await using var kimlik = With("https://id.example.com/", email: "", password: "");

        Should.NotThrow(() => kimlik.Services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Theory]
    [InlineData("compose.yaml")]
    [InlineData("src/Kimlik.Server/appsettings.Development.json")]
    public void FilesForThisMachine_HoldNoOtherKeyOrPassword(string file)
    {
        // Kimlik recognizes these values, so a new one has to be added there first.
        var content = File.ReadAllText(PathOf(file));

        MasterKeys().Matches(content).Select(match => match.Groups["value"].Value).ShouldBe([PublishedKey]);
        AdminPasswords().Matches(content).Select(match => match.Groups["value"].Value).ShouldBe([PublishedPassword]);
    }

    [Fact]
    public void ProductionComposeFile_TakesEverySecretFromTheEnvironment()
    {
        var content = File.ReadAllText(PathOf("compose.production.yaml"));

        content.ShouldNotContain(PublishedKey);
        content.ShouldNotContain(PublishedPassword);
        Secrets().Matches(content).Select(match => match.Groups["value"].Value).ShouldAllBe(value => value.Contains("${") && value.Contains('?'));
        Secrets().Count(content).ShouldBeGreaterThanOrEqualTo(4);
        Ports().Matches(content).Select(match => match.Value).ShouldAllBe(port => port.Contains("\"127.0.0.1:"));
        content.ShouldContain("Kimlik__Mfa__RequireForAdministrators: \"true\"");
    }

    private WebApplicationFactory<Program> With(
        string publicUrl, string? masterKey = null, string? password = null, string? allowPublishedKey = null, string email = "admin@kimlik.localhost") =>
        server.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // A database of its own: the other hosts' data is encrypted with another key.
            ["ConnectionStrings:Kimlik"] = server.ConnectionStringFor($"defaults_{Guid.NewGuid():N}"),
            ["Kimlik:Server:PublicUrl"] = publicUrl,
            ["Kimlik:Security:MasterKey"] = masterKey ?? TestConfiguration.MasterKey,
            ["Kimlik:Security:AllowPublishedMasterKey"] = allowPublishedKey,
            ["Kimlik:Bootstrap:AdminEmail"] = password is null ? null : email,
            ["Kimlik:Bootstrap:AdminPassword"] = password,
        })));

    private static string PathOf(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "Kimlik.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory.FullName, file);
    }

    [GeneratedRegex("""MasterKey"?:\s*"?(?<value>[A-Za-z0-9+/=]+)""")]
    private static partial Regex MasterKeys();

    [GeneratedRegex("""AdminPassword"?:\s*"?(?<value>[^"\s]+)""")]
    private static partial Regex AdminPasswords();

    [GeneratedRegex("""(?m)^\s*\S*(MasterKey|Password|PASSWORD): (?<value>.+)$""")]
    private static partial Regex Secrets();

    [GeneratedRegex("""(?m)^\s*- "\S*:\d+["]""")]
    private static partial Regex Ports();
}
