using System.ComponentModel.DataAnnotations;

namespace Kimlik.Application.Branding;

/// <summary>Look of the hosted pages and emails, from the <c>Kimlik:Branding</c> configuration section.</summary>
public sealed class BrandingOptions
{
    public const string SectionName = "Kimlik:Branding";

    [Required]
    [StringLength(64, MinimumLength = 1)]
    public string ProductName { get; set; } = "Kimlik";

    /// <summary>Absolute URL of a logo shown above the forms and in emails; the product name is shown when unset.</summary>
    public Uri? LogoUrl { get; set; }

    /// <summary>Accent color as <c>#rrggbb</c>.</summary>
    [RegularExpression("^#[0-9a-fA-F]{6}$")]
    public string PrimaryColor { get; set; } = "#4f46e5";

    /// <summary>
    /// Path of a CSS file that the hosted pages load after their own styles, such as one mounted into the container. It
    /// is read once, so a change takes a restart.
    /// </summary>
    public string? StylesheetPath { get; set; }

    /// <summary>
    /// Absolute URL of the privacy notice, linked at the foot of the hosted pages. The page's language is added to it as
    /// <c>ui_locales</c>.
    /// </summary>
    public Uri? PrivacyUrl { get; set; }

    /// <summary>
    /// Absolute URL of the application that people come from. Their account page links back to it, with the page's language
    /// as <c>ui_locales</c>.
    /// </summary>
    public Uri? HomeUrl { get; set; }
}
