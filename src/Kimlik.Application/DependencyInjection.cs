using Kimlik.Application.Abstractions;
using Kimlik.Application.Access;
using Kimlik.Application.Accounts;
using Kimlik.Application.ApiKeys;
using Kimlik.Application.Auditing;
using Kimlik.Application.Bootstrap;
using Kimlik.Application.Branding;
using Kimlik.Application.Mfa;
using Kimlik.Application.Organizations;
using Kimlik.Application.Plans;
using Kimlik.Application.Provisioning;
using Kimlik.Application.Users;
using Microsoft.Extensions.DependencyInjection;

namespace Kimlik.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddOptions<AccountOptions>()
            .BindConfiguration(AccountOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(options => options.LockoutDuration > TimeSpan.Zero && options.SessionLifetime > TimeSpan.Zero, $"{AccountOptions.SectionName}: durations must be positive.")
            .ValidateOnStart();

        services.AddOptions<SmsOptions>()
            .BindConfiguration(SmsOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(options => options.AllowedCountryCodes.TrueForAll(code => code is { Length: >= 1 and <= 3 } && code[0] != '0' && code.All(char.IsAsciiDigit)), $"{SmsOptions.SectionName}:AllowedCountryCodes are country calling codes, such as 90.")
            .ValidateOnStart();

        services.AddOptions<BrandingOptions>()
            .BindConfiguration(BrandingOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(options => string.IsNullOrEmpty(options.StylesheetPath) || File.Exists(options.StylesheetPath), $"{BrandingOptions.SectionName}:StylesheetPath must name an existing file.")
            .Validate(options => options.PrivacyUrl is null or { IsAbsoluteUri: true, Scheme: "https" or "http" }, $"{BrandingOptions.SectionName}:PrivacyUrl must be an absolute http or https URL.")
            .Validate(options => options.HomeUrl is null or { IsAbsoluteUri: true, Scheme: "https" or "http" }, $"{BrandingOptions.SectionName}:HomeUrl must be an absolute http or https URL.")
            .ValidateOnStart();

        services.AddOptions<OrganizationOptions>()
            .BindConfiguration(OrganizationOptions.SectionName)
            .Validate(options => options.InvitationLifetime > TimeSpan.Zero, $"{OrganizationOptions.SectionName}:InvitationLifetime must be positive.")
            .ValidateOnStart();

        services.AddOptions<PlanOptions>()
            .BindConfiguration(PlanOptions.SectionName)
            .Validate(options => options.ExpirationInterval > TimeSpan.Zero, $"{PlanOptions.SectionName}:ExpirationInterval must be positive.")
            .ValidateOnStart();

        services.AddOptions<MfaOptions>()
            .BindConfiguration(MfaOptions.SectionName)
            .Validate(options => options.RememberBrowserFor >= TimeSpan.Zero, $"{MfaOptions.SectionName}:RememberBrowserFor cannot be negative.")
            .ValidateOnStart();

        services.AddOptions<Interactions.InteractionOptions>()
            .BindConfiguration(Interactions.InteractionOptions.SectionName)
            .Validate(options => options.IsValid(), $"{Interactions.InteractionOptions.SectionName}:LoginUrl must be an absolute HTTP or HTTPS URL.")
            .ValidateOnStart();

        services.AddOptions<AuditOptions>()
            .BindConfiguration(AuditOptions.SectionName)
            .Validate(options => options.RetentionPeriod > TimeSpan.Zero, $"{AuditOptions.SectionName}:RetentionPeriod must be positive.")
            .ValidateOnStart();

        services.AddOptions<BootstrapOptions>()
            .BindConfiguration(BootstrapOptions.SectionName)
            // Compose files pass an unset variable on as an empty one.
            .PostConfigure(options => options.AdminEmail = string.IsNullOrEmpty(options.AdminEmail) ? null : options.AdminEmail)
            .ValidateDataAnnotations()
            .Validate(options => options.IsValid(), $"{BootstrapOptions.SectionName}: set both AdminEmail and AdminPassword, or neither.")
            .ValidateOnStart();

        services.AddScoped<AccessResolver>();
        services.AddScoped<AccessGuard>();
        services.AddScoped<UserOrganizations>();
        services.AddScoped<Entitlements>();
        services.AddScoped<MfaPolicy>();
        services.AddScoped<TwoFactor>();
        services.AddScoped<MyAccount>();
        services.AddScoped<ApplicationSessions>();
        services.AddScoped<UserPasskeys>();
        services.AddScoped<AddressOwnership>();
        services.AddScoped<EmailSignIn>();
        services.AddScoped<PhoneSignIn>();
        services.AddScoped<UserPhoneNumbers>();
        services.AddScoped<BackChannelLogout>();
        services.AddScoped<PersonalDataExporter>();
        services.AddScoped<DefaultUserRoles>();
        services.AddScoped<ExternalLogins>();
        services.AddScoped<SsoDirectory>();
        services.AddScoped<Interactions.LoginChallenges>();
        services.AddScoped<ApiKeyStore>();
        services.AddScoped<MyApiKeys>();
        services.AddScoped<OrganizationGuard>();
        services.AddScoped<MyOrganizations>();
        services.AddScoped<MyInvitations>();
        services.AddScoped<OrganizationSelfService>();
        services.AddScoped<PermissionProvisioner>();
        services.AddScoped<RoleProvisioner>();
        services.AddScoped<FeatureProvisioner>();
        services.AddScoped<PlanProvisioner>();
        services.AddScoped<ApiResourceProvisioner>();
        services.AddScoped<ClientProvisioner>();

        // Use case handlers are plain classes, one per use case, resolved directly by their callers;
        // outbox message handlers are also registered under their handler interface.
        foreach (var handler in typeof(DependencyInjection).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false, IsPublic: true } && type.Name.EndsWith("Handler", StringComparison.Ordinal)))
        {
            services.AddScoped(handler);

            foreach (var contract in handler.GetInterfaces()
                .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IOutboxMessageHandler<>)))
            {
                services.AddScoped(contract, provider => provider.GetRequiredService(handler));
            }
        }

        return services;
    }
}
