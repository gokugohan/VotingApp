using System;
using System.Collections.Generic;

namespace VotingApp.Domain.Elections
{
    /// <summary>Where a round's results come from.</summary>
    public enum ResultsSource
    {
        /// <summary>Polling station result sheets entered, verified and approved in this system.</summary>
        ResultSheets = 0,
        /// <summary>
        /// Published results of a past election, imported read-only at the level of detail the electoral body
        /// published (national, municipality, overseas). There are no polling station sheets.
        /// </summary>
        Imported = 1,
    }

    public enum ReportingUnitKind
    {
        National = 0,
        Municipality = 1,
        /// <summary>Voting abroad, reported per country.</summary>
        Abroad = 2,
    }

    /// <summary>
    /// Published results of one reporting unit (the country, a municipality or a country abroad) in an imported
    /// round. Figures the source did not publish are null; nothing is estimated.
    /// </summary>
    public class ImportedResult
    {
        public Guid Id { get; set; }
        public Guid ElectionRoundId { get; set; }
        public ElectionRound ElectionRound { get; set; }

        /// <summary>Municipality code as used by the map (e.g. "TLS002" for Aileu), or a code for a unit abroad ("ABR-AU").</summary>
        public string UnitCode { get; set; }
        public string UnitName { get; set; }
        public ReportingUnitKind Kind { get; set; }
        public int SortOrder { get; set; }

        public int? RegisteredVoters { get; set; }
        /// <summary>Ballots cast (all ballots in the box).</summary>
        public int? VotesCast { get; set; }
        public int? BlankVotes { get; set; }
        public int? InvalidVotes { get; set; }
        /// <summary>Blank and invalid together, when the source does not separate them.</summary>
        public int? BlankOrInvalidVotes { get; set; }
        public int? RejectedVotes { get; set; }
        public int? AbandonedVotes { get; set; }
        public int? PollingCentres { get; set; }
        public int? PollingStations { get; set; }

        public ICollection<ImportedResultEntry> Entries { get; set; } = new List<ImportedResultEntry>();
    }

    public class ImportedResultEntry
    {
        public Guid Id { get; set; }
        public Guid ImportedResultId { get; set; }
        public ImportedResult ImportedResult { get; set; }
        public Guid ContestantId { get; set; }
        public Contestant Contestant { get; set; }
        public int Votes { get; set; }
    }
}
