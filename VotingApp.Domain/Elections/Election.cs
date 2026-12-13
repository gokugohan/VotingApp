using VotingApp.Domain.Entities;
using System;
using System.Collections.Generic;

namespace VotingApp.Domain.Elections
{
    /// <summary>One election event, e.g. "Presidential Election 2027" or "Parliamentary Election 2028".</summary>
    public class Election
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public ElectionType Type { get; set; }
        public ElectionStatus Status { get; set; }
        public DateTime ElectionDate { get; set; }

        /// <summary>Parliamentary only: seats to allocate (65 for the National Parliament).</summary>
        public int? TotalSeats { get; set; }

        /// <summary>Parliamentary only: minimum share of valid votes for a list to get seats (e.g. 4.00).</summary>
        public decimal? ThresholdPercent { get; set; }

        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }

        /// <summary>Set for an election imported from published historical results (e.g. "tl-2017-parliamentary"); makes the import repeatable.</summary>
        public string ImportKey { get; set; }

        /// <summary>Imported elections are a historical record: they cannot be edited.</summary>
        public bool IsImported => ImportKey != null;

        public ICollection<ElectionRound> Rounds { get; set; } = new List<ElectionRound>();
        public ICollection<Contestant> Contestants { get; set; } = new List<Contestant>();
    }

    /// <summary>A voting day. Parliamentary elections have one; presidential may have a second-round runoff.</summary>
    public class ElectionRound
    {
        public Guid Id { get; set; }
        public Guid ElectionId { get; set; }
        public Election Election { get; set; }

        /// <summary>1 for the first round, 2 for a runoff.</summary>
        public int Number { get; set; }
        public DateTime VotingDate { get; set; }
        public ElectionStatus Status { get; set; }

        /// <summary>Contestants on this round's ballot (a runoff only has the top two).</summary>
        public ICollection<RoundContestant> Contestants { get; set; } = new List<RoundContestant>();
        public ICollection<ResultSheet> ResultSheets { get; set; } = new List<ResultSheet>();

        /// <summary>Result sheets entered in this system, or results imported from a published source.</summary>
        public ResultsSource Source { get; set; }

        /// <summary>Imported rounds: the publication the figures come from, a link to it, and what to know about it.</summary>
        public string SourceName { get; set; }
        public string SourceUrl { get; set; }
        public string SourceNote { get; set; }

        public ICollection<ImportedResult> ImportedResults { get; set; } = new List<ImportedResult>();
    }

    /// <summary>A presidential candidate, party list or coalition list standing in an election.</summary>
    public class Contestant
    {
        public Guid Id { get; set; }
        public Guid ElectionId { get; set; }
        public Election Election { get; set; }

        public ContestantType Type { get; set; }
        public string Name { get; set; }
        public string Acronym { get; set; }
        public string LogoPath { get; set; }
        public string Description { get; set; }

        /// <summary>A coalition: where its membership comes from (for imported elections), shown with the members.</summary>
        public string MembersSource { get; set; }
        public string MembersSourceUrl { get; set; }

        /// <summary>Presidential: the candidate's lasting profile (photo, biography; links results across elections).</summary>
        public Guid? CandidateId { get; set; }
        public Candidate Candidate { get; set; }

        /// <summary>Parliamentary: the lasting party or coalition record (links results across elections).</summary>
        public Guid? PartyId { get; set; }
        public Party Party { get; set; }

        /// <summary>Parliamentary: the ordered closed list.</summary>
        public ICollection<PartyListCandidate> ListCandidates { get; set; } = new List<PartyListCandidate>();

        /// <summary>A coalition: the parties that formed it for this election, in the order the source gives them.</summary>
        public ICollection<CoalitionMember> Members { get; set; } = new List<CoalitionMember>();
    }

    /// <summary>A party within a coalition contestant. Membership belongs to one election: coalitions change between them.</summary>
    public class CoalitionMember
    {
        public Guid Id { get; set; }
        public Guid ContestantId { get; set; }
        public Contestant Contestant { get; set; }
        public Guid PartyId { get; set; }
        public Party Party { get; set; }
        public int Order { get; set; }
    }

    public class RoundContestant
    {
        public Guid ElectionRoundId { get; set; }
        public ElectionRound ElectionRound { get; set; }
        public Guid ContestantId { get; set; }
        public Contestant Contestant { get; set; }

        /// <summary>Order on the ballot paper.</summary>
        public int BallotPosition { get; set; }
    }

    /// <summary>A person on a party/coalition's closed list.</summary>
    public class PartyListCandidate
    {
        public Guid Id { get; set; }
        public Guid ContestantId { get; set; }
        public Contestant Contestant { get; set; }

        public int Position { get; set; }
        public string FullName { get; set; }
        public Gender Gender { get; set; }
        public bool IsSubstitute { get; set; }

        /// <summary>
        /// Set when the person gave up their seat or place on the list after the election (joined the
        /// government, resigned, died...). Their seat passes to the next available person on the list.
        /// </summary>
        public DateTime? SteppedDownOn { get; set; }
        public StepDownReason? StepDownReason { get; set; }
        public string StepDownNote { get; set; }

        public bool HasSteppedDown => SteppedDownOn.HasValue;
    }
}
