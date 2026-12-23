using Bunit;
using Kimlik.Admin.Security;
using Kimlik.Domain.Access;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Kimlik.Server.Tests.Admin;

/// <summary>
/// Renders admin panel components with bUnit, as a signed-in administrator, against the real Kimlik under test: the
/// components' operations run in scopes of the test server, so they read and change its database.
/// </summary>
internal sealed class AdminComponents : BunitContext
{
    // The components wait on the database of the test server, which a parallel test run keeps busy.
    static AdminComponents() => DefaultWaitTimeout = TimeSpan.FromSeconds(10);

    // firstOperationHeldUntil: Holds the answer of the first operation back until it completes, so that later ones overtake it.
    public AdminComponents(
        KimlikServerFixture server, Guid administratorId, IReadOnlySet<string>? permissions = null, Task? firstOperationHeldUntil = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();

        var session = new AdminSession();
        session.Load(administratorId, "admin@example.com", permissions ?? SystemPermissions.Global.Keys.ToHashSet(StringComparer.Ordinal), null, null);
        Services.AddSingleton(session);
        var scopes = server.Services.GetRequiredService<IServiceScopeFactory>();
        Services.AddSingleton(new AdminOperations(firstOperationHeldUntil is null ? scopes : new HoldingScopeFactory(scopes, firstOperationHeldUntil), session));

        // Dialogs, message boxes, select menus and notifications render into these providers.
        Render<MudPopoverProvider>();
        Dialogs = Render<MudDialogProvider>();
        Notifications = Render<MudSnackbarProvider>();
    }

    public IRenderedComponent<MudDialogProvider> Dialogs { get; }

    public IRenderedComponent<MudSnackbarProvider> Notifications { get; }

    /// <summary>Waits until the administrator is told <paramref name="message"/>.</summary>
    public void WaitForNotification(string message) =>
        Notifications.WaitForAssertion(() => Notifications.Markup.ShouldContain(message));

    /// <summary>Clicks the button in the open dialog whose text is <paramref name="text"/>.</summary>
    public void Confirm(string text)
    {
        Dialogs.WaitForAssertion(() => Dialogs.FindAll("button").ShouldContain(button => button.TextContent.Trim() == text));

        // Found and clicked in one go, so that no render in between leaves the click on a stale button.
        Dialogs.InvokeAsync(() => Dialogs.FindAll("button").Single(button => button.TextContent.Trim() == text).Click());
    }

    /// <summary>An operation answers once its scope is disposed, so holding the disposal back holds the answer back.</summary>
    private sealed class HoldingScopeFactory(IServiceScopeFactory scopes, Task heldUntil) : IServiceScopeFactory
    {
        private int _created;

        public IServiceScope CreateScope() =>
            Interlocked.Increment(ref _created) == 1 ? new HeldScope(scopes.CreateAsyncScope(), heldUntil) : scopes.CreateScope();
    }

    private sealed class HeldScope(AsyncServiceScope scope, Task heldUntil) : IServiceScope, IAsyncDisposable
    {
        public IServiceProvider ServiceProvider => scope.ServiceProvider;

        public void Dispose() => scope.Dispose();

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            await heldUntil.ConfigureAwait(false);
        }
    }
}
