using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Elections;
using VotingApp.Application.Elections.Historical;
using Xunit;

namespace VotingApp.Tests
{
    /// <summary>The candidates page: who stood in which presidential election, for which term, and how it ended.</summary>
    public class CandidateHistoryTests
    {
        [Fact]
        public async Task Past_presidential_elections_show_term_place_and_outcome()
        {
            var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            var history = new CandidateHistoryService(f.Db, f.Results);

            var elections = await history.GetElectionsAsync();
            Assert.Equal(new[] { 2022, 2017 }, elections.Select(e => e.ElectionDate.Year));
            var e2022 = elections[0];
            var e2017 = elections[1];
            Assert.Equal((2022, 2027), (e2022.TermStartYear, e2022.TermEndYear));
            Assert.Equal((2017, 2022), (e2017.TermStartYear, e2017.TermEndYear));
            Assert.True(e2022.IsImported && e2022.IsFinal);
            Assert.Equal(16, e2022.Candidates.Count);
            Assert.Equal(8, e2017.Candidates.Count);

            // 2022: Ramos-Horta first in round one, elected in the runoff against Lú-Olo; the rest not elected.
            var horta = e2022.Candidates[0];
            Assert.Equal("José Ramos-Horta", horta.NameOnBallot);
            Assert.Equal(1, horta.FirstRound.Place);
            Assert.NotNull(horta.SecondRound);
            Assert.Equal(CandidateOutcome.Elected, horta.Outcome);
            var luOlo2022 = e2022.Candidates[1];
            Assert.Equal("Francisco Guterres Lú-Olo", luOlo2022.NameOnBallot);
            Assert.Equal(CandidateOutcome.LostRunoff, luOlo2022.Outcome);
            Assert.All(e2022.Candidates.Skip(2), c => Assert.Equal(CandidateOutcome.NotElected, c.Outcome));
            Assert.All(e2022.Candidates.Skip(2), c => Assert.Null(c.SecondRound));

            // 2017: Lú-Olo elected in the first round.
            Assert.Equal(CandidateOutcome.Elected, e2017.Candidates.Single(c => c.Profile?.Name == "Francisco Guterres Lú-Olo").Outcome);
            Assert.Single(e2017.Candidates, c => c.Outcome == CandidateOutcome.Elected);

            // One profile, both elections, newest first.
            var luOlo = await f.Db.Candidates.SingleAsync(c => c.Name == "Francisco Guterres Lú-Olo");
            var record = await history.GetRecordAsync(luOlo.Id);
            Assert.Equal(new[] { 2022, 2017 }, record.Select(r => r.Election.ElectionDate.Year));
            Assert.Equal(new[] { CandidateOutcome.LostRunoff, CandidateOutcome.Elected }, record.Select(r => r.Entry.Outcome));
        }

        [Fact]
        public async Task An_election_not_yet_voted_on_lists_its_ballot_without_figures()
        {
            var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            var lere = await f.Db.Candidates.SingleAsync(c => c.Name.Contains("Lere Anan Timur"));
            var election = new VotingApp.Domain.Elections.Election
            {
                Id = System.Guid.NewGuid(), Name = "Presidential Election 2027", Type = VotingApp.Domain.Elections.ElectionType.Presidential,
                ElectionDate = new System.DateTime(2027, 3, 20), Status = VotingApp.Domain.Elections.ElectionStatus.Setup,
            };
            var round = new VotingApp.Domain.Elections.ElectionRound { Id = System.Guid.NewGuid(), ElectionId = election.Id, Number = 1, VotingDate = election.ElectionDate };
            var announced = new VotingApp.Domain.Elections.Contestant
            {
                Id = System.Guid.NewGuid(), ElectionId = election.Id, Type = VotingApp.Domain.Elections.ContestantType.Candidate,
                Name = lere.Name, CandidateId = lere.Id, Description = "Announced; not yet filed.",
            };
            f.Db.Elections.Add(election);
            f.Db.ElectionRounds.Add(round);
            f.Db.Contestants.Add(announced);
            f.Db.RoundContestants.Add(new VotingApp.Domain.Elections.RoundContestant { ElectionRoundId = round.Id, ContestantId = announced.Id, BallotPosition = 1 });
            await f.Db.SaveChangesAsync();

            var history = new CandidateHistoryService(f.Db, f.Results);
            var elections = await history.GetElectionsAsync();
            Assert.Equal(new[] { 2027, 2022, 2017 }, elections.Select(e => e.ElectionDate.Year));
            var upcoming = elections[0];
            Assert.True(upcoming.IsUpcoming);
            Assert.False(upcoming.IsFinal);
            Assert.Equal((2027, 2032), (upcoming.TermStartYear, upcoming.TermEndYear));
            var entry = Assert.Single(upcoming.Candidates);
            Assert.Equal(CandidateOutcome.Upcoming, entry.Outcome);
            Assert.Empty(entry.Rounds);
            Assert.Equal("Announced; not yet filed.", entry.Note);

            // On the profile: the 2027 ballot first, then the 2022 result.
            var record = await history.GetRecordAsync(lere.Id);
            Assert.Equal(new[] { 2027, 2022 }, record.Select(r => r.Election.ElectionDate.Year));
        }
    }
}
