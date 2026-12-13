using System;
using System.Collections.Generic;
using VotingApp.Application.Elections;
using VotingApp.Domain.Entities;

namespace VotingApp.ViewModels
{
    /// <summary>The candidates page: presidential elections with their ballots, and profiles not yet on a ballot.</summary>
    public sealed class CandidatesIndexViewModel
    {
        /// <summary>Every presidential election, for the filter.</summary>
        public IReadOnlyList<PresidentialElectionCandidates> AllElections { get; init; }

        /// <summary>The elections shown: all of them, or the one chosen.</summary>
        public IReadOnlyList<PresidentialElectionCandidates> Elections { get; init; }

        public Guid? SelectedElectionId { get; init; }

        /// <summary>Every election is shown (the page opens on the latest one).</summary>
        public bool ShowAll { get; init; }

        /// <summary>Profiles that are on no counted ballot yet (shown only without a filter).</summary>
        public IReadOnlyList<Candidate> ProfilesWithoutElection { get; init; }
    }
}
