namespace VotingApp.Application.Elections
{
    /// <summary>Settings for result sheets (configuration section "ResultSheets").</summary>
    public sealed class ResultSheetRules
    {
        public const string Section = "ResultSheets";

        /// <summary>
        /// A sheet can be approved only with the photo or scan of the signed paper sheet attached, so the
        /// approver checks the figures against it and the public can see it. On by default.
        /// </summary>
        public bool RequireScanForApproval { get; set; } = true;
    }
}
