using Kimlik.Server.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Kimlik.Server.Tests.Diagnostics;

public sealed class HealthCheckCommandTests
{
    [Theory]
    [InlineData(StatusCodes.Status200OK, 0)]
    [InlineData(StatusCodes.Status503ServiceUnavailable, 1)]
    public async Task ExitCode_FollowsTheReadinessProbe(int status, int exitCode)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var instance = builder.Build();
        instance.MapGet("/health/ready", () => Results.StatusCode(status));
        await instance.StartAsync(TestContext.Current.CancellationToken);

        (await HealthCheckCommand.RunAsync(instance.Urls.Single())).ShouldBe(exitCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1:1/")]
    [InlineData("8080")]
    public async Task ExitCode_IsOne_WhenNothingAnswers(string address) =>
        (await HealthCheckCommand.RunAsync(address)).ShouldBe(1);
}
