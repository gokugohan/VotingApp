namespace VotingApp.Web.Ui
{
    /// <summary>
    /// The official mark shown in the header (section "Branding"). The state emblem or the logo of the electoral
    /// body is used only once that body has formally approved the system: until then <see cref="EmblemPath"/> and
    /// <see cref="InstitutionName"/> stay empty and the header shows the system name alone.
    /// </summary>
    public class BrandingOptions
    {
        public const string Section = "Branding";

        /// <summary>The approved official emblem, e.g. "/images/brand/emblem.svg". Empty until approved.</summary>
        public string EmblemPath { get; set; }

        /// <summary>Text alternative for the approved emblem, e.g. "Emblem of the Democratic Republic of Timor-Leste".</summary>
        public string EmblemAlt { get; set; }

        /// <summary>The institution named above the system name, e.g. the electoral body. Empty until approved.</summary>
        public string InstitutionName { get; set; }

        /// <summary>
        /// Shows <see cref="PlaceholderPath"/> in the emblem's place while no emblem is approved, so the layout can
        /// be built and reviewed. On in development only; production never shows a placeholder.
        /// </summary>
        public bool ShowPlaceholder { get; set; }

        public string PlaceholderPath { get; set; } = "/images/brand/placeholder-emblem.png";

        public bool HasEmblem => !string.IsNullOrWhiteSpace(EmblemPath);
    }
}
