using System;

namespace VotingApp.Domain.Elections
{
    /// <summary>What a formal correction did to a locked result sheet.</summary>
    public enum CorrectionKind
    {
        /// <summary>The figures were replaced (after a recount, or to fix a proven transcription error).</summary>
        Figures = 1,
        /// <summary>The station's result was annulled and no longer counts.</summary>
        Annulment = 2,
        /// <summary>An annulment was overturned and the station counts again.</summary>
        Reinstatement = 3,
    }

    /// <summary>The legal basis of a correction.</summary>
    public enum CorrectionBasis
    {
        Recount = 1,
        /// <summary>A decision of the electoral administration (CNE).</summary>
        ElectoralCommissionDecision = 2,
        /// <summary>A ruling of the competent court.</summary>
        CourtRuling = 3,
        /// <summary>The typed figures differ from the signed paper sheet.</summary>
        TranscriptionError = 4,
    }

    /// <summary>
    /// A formal change to a sheet already in national tabulation (locked). Each one names its legal basis
    /// and the decision it comes from, and keeps the figures before and after, so the published results
    /// can always be traced back to the original count.
    /// </summary>
    public class ResultSheetCorrection
    {
        public Guid Id { get; set; }
        public Guid ResultSheetId { get; set; }
        public ResultSheet ResultSheet { get; set; }

        public CorrectionKind Kind { get; set; }
        public CorrectionBasis Basis { get; set; }

        /// <summary>The decision or record this correction comes from, e.g. "CNE deliberation 12/2027" or "recount minutes".</summary>
        public string Reference { get; set; }
        public string Reason { get; set; }

        /// <summary>The sheet's figures before and after, as JSON (see the application's correction service).</summary>
        public string Before { get; set; }
        public string After { get; set; }

        public string CorrectedByUserId { get; set; }
        public DateTime CorrectedAt { get; set; }
    }
}
