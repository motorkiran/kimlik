using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Kimlik.Application.Captcha;
using Kimlik.Server.Captcha;
using Kimlik.Server.Hosting;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.WebEncoders;

namespace Kimlik.Server.Ui;

internal static class HostedUiServiceCollectionExtensions
{
    public static readonly CultureInfo[] SupportedCultures = [new("en"), new("tr")];

    /// <summary>The hosted pages: Razor Pages and localization.</summary>
    public static IServiceCollection AddHostedUi(this IServiceCollection services)
    {
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        services.AddSingleton<BrandingStylesheet>();

        services.AddOptions<CaptchaOptions>()
            .BindConfiguration(CaptchaOptions.SectionName)
            .Validate(
                options => !options.Enabled || (!string.IsNullOrWhiteSpace(options.SiteKey) && !string.IsNullOrWhiteSpace(options.SecretKey)),
                $"{CaptchaOptions.SectionName} needs SiteKey and SecretKey for its provider.")
            .ValidateOnStart();
        services.AddHttpClient(CaptchaVerifier.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<CaptchaVerifier>();

        // Write Turkish and other non-Latin text as UTF-8 instead of numeric entities; characters that are
        // special in HTML are still encoded.
        services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

        // Like the other cookies: over HTTPS, the browser sends it back over HTTPS only.
        services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);

        services.AddRazorPages(options =>
            {
                options.Conventions.ConfigureFilter(new SecurityHeaders.ContentSecurityPolicyFilter());

                // The signed-in user's own account; anyone else is sent to sign in first.
                options.Conventions.AuthorizeFolder("/Account");
            })
            .AddViewLocalization()
            .AddDataAnnotationsLocalization(options =>
                options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));

        services.Configure<RequestLocalizationOptions>(options =>
        {
            options.DefaultRequestCulture = new RequestCulture("en");
            options.SupportedCultures = SupportedCultures;
            options.SupportedUICultures = SupportedCultures;
            options.RequestCultureProviders =
            [
                new UiLocalesRequestCultureProvider(),
                new CookieRequestCultureProvider(),
                new AcceptLanguageHeaderRequestCultureProvider(),
            ];
        });

        return services;
    }

    /// <summary>Serves the custom stylesheet of the hosted pages, when there is one.</summary>
    public static IEndpointRouteBuilder MapBrandingStylesheet(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(BrandingStylesheet.Path, (BrandingStylesheet stylesheet, HttpContext context) =>
        {
            if (stylesheet.Content is null)
            {
                return Results.NotFound();
            }

            // The pages link it under a URL that changes with its content.
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Text(stylesheet.Content, "text/css", Encoding.UTF8);
        }).ExcludeFromDescription();

        return endpoints;
    }

    /// <summary>Remembers the language a person picks in the page footer.</summary>
    public static IEndpointRouteBuilder MapCultureSwitch(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/culture/{culture}", (string culture, string? returnUrl, HttpContext context) =>
        {
            if (Array.Exists(SupportedCultures, supported => supported.Name == culture))
            {
                context.Response.Cookies.Append(
                    CookieRequestCultureProvider.DefaultCookieName,
                    CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
                    new CookieOptions { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromDays(365) });
            }

            return Results.LocalRedirect(returnUrl is { Length: > 0 } && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal) ? returnUrl : "/");
        }).ExcludeFromDescription();

        return endpoints;
    }
}
