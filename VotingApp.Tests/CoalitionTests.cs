using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Common;
using VotingApp.Application.Elections;
using VotingApp.Application.Elections.Historical;
using VotingApp.Domain.Elections;

namespace VotingApp.Tests
{
    public class CoalitionTests
    {
        [Fact]
        public async Task Imported_coalitions_list_their_member_parties()
        {
            using var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();

            var amp = await f.Db.Parties.SingleAsync(p => p.Acronym == "AMP");
            Assert.Equal(PartyKind.Coalition, amp.Kind);
            var memberships = await f.Parties.GetMembershipsAsync(amp.Id);
            var y2018 = Assert.Single(memberships);
            Assert.Equal(new[] { "CNRT", "PLP", "KHUNTO" }, y2018.Members.Select(m => m.Label));
            Assert.StartsWith("https://", y2018.SourceUrl);

            // MSD and MDN stood as coalitions in 2018; BUP in 2017.
            foreach (var acronym in new[] { "MSD", "MDN", "BUP", "FDD" })
                Assert.Equal(PartyKind.Coalition, (await f.Db.Parties.SingleAsync(p => p.Acronym == acronym)).Kind);

            // A member party sees the coalitions it stood in: PLPA was in BUP (2017) and MDN (2018).
            var plpa = await f.Db.Parties.SingleAsync(p => p.Acronym == "PLPA");
            Assert.Equal(new[] { "MDN", "BUP" }, (await f.Parties.GetCoalitionsJoinedAsync(plpa.Id)).Select(c => c.CoalitionName));

            // The results say which contestants are coalitions, with their members.
            var round = await f.Db.ElectionRounds.SingleAsync(r => r.Election.ImportKey == "tl-2018-parliamentary-early");
            var summary = await f.Results.GetSummaryAsync(round.Id);
            var ampTotal = summary.Contestants.Single(c => c.Name == "AMP");
            Assert.True(ampTotal.IsCoalition);
            Assert.Equal(new[] { "CNRT", "PLP", "KHUNTO" }, ampTotal.Members);
            Assert.False(summary.Contestants.Single(c => c.Name == "FRETILIN").IsCoalition);
        }

        [Fact]
        public async Task Parties_and_coalitions_carry_their_published_full_names()
        {
            using var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();

            var amp = await f.Db.Parties.SingleAsync(p => p.Acronym == "AMP");
            Assert.Equal("Aliança para Mudança e Progresso", amp.Name);
            Assert.StartsWith("In English: Alliance for Change and Progress.", amp.Notes);
            Assert.Equal("Frenti Dezenvolvimentu Demokratiku", (await f.Db.Parties.SingleAsync(p => p.Acronym == "FDD")).Name);

            // Results show the full name under the acronym on the ballot.
            var round = await f.Db.ElectionRounds.SingleAsync(r => r.Election.ImportKey == "tl-2018-parliamentary-early");
            Assert.Equal("Aliança para Mudança e Progresso", (await f.Results.GetSummaryAsync(round.Id)).Contestants.Single(c => c.Name == "AMP").FullName);

            // Every party on a historical ballot has a full name.
            var unnamed = await f.Db.Parties.Where(p => p.Name == p.Acronym).Select(p => p.Acronym).ToListAsync();
            Assert.Empty(unnamed);
        }

        [Fact]
        public async Task Full_names_replace_acronyms_only_where_no_one_has_named_the_record()
        {
            using var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            // As imported by an earlier version (named by acronym), and one record a manager renamed.
            var msd = await f.Db.Parties.SingleAsync(p => p.Acronym == "MSD");
            msd.Name = "MSD";
            msd.Notes = HistoricalResultsImporter.PlaceholderNotes;
            var cnrt = await f.Db.Parties.SingleAsync(p => p.Acronym == "CNRT");
            cnrt.Name = "CNRT (named by a manager)";
            await f.Db.SaveChangesAsync();

            var importer = new HistoricalResultsImporter(f.Db, f.Cache);
            Assert.Equal(1, await importer.ApplyPartyNamesAsync());
            Assert.Equal("Movimento Social Democrata", (await f.Db.Parties.SingleAsync(p => p.Acronym == "MSD")).Name);
            Assert.Equal("Name as published in Wikipedia (de), Parlamentswahlen in Osttimor 2018.", (await f.Db.Parties.SingleAsync(p => p.Acronym == "MSD")).Notes);
            Assert.Equal("CNRT (named by a manager)", (await f.Db.Parties.SingleAsync(p => p.Acronym == "CNRT")).Name);
            Assert.Equal(0, await importer.ApplyPartyNamesAsync());
        }

        [Fact]
        public async Task An_election_imported_before_members_were_listed_gets_them_on_the_next_import()
        {
            using var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            // As imported by an earlier version: MSD a plain party, no members anywhere.
            f.Db.CoalitionMembers.RemoveRange(f.Db.CoalitionMembers);
            var msd = await f.Db.Contestants.SingleAsync(c => c.Name == "MSD");
            msd.Type = ContestantType.Party;
            (await f.Db.Parties.SingleAsync(p => p.Acronym == "MSD")).Kind = PartyKind.Party;
            await f.Db.SaveChangesAsync();

            var outcomes = await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();

            Assert.Equal(5, outcomes.Sum(o => o.CoalitionsUpdated)); // BUP; AMP, FDD, MSD, MDN
            Assert.Equal(ContestantType.Coalition, (await f.Db.Contestants.SingleAsync(c => c.Name == "MSD")).Type);
            Assert.Equal(PartyKind.Coalition, (await f.Db.Parties.SingleAsync(p => p.Acronym == "MSD")).Kind);
            Assert.Equal(4, await f.Db.CoalitionMembers.CountAsync(m => m.Contestant.Name == "MSD"));
            // A second run changes nothing.
            Assert.Equal(0, (await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync()).Sum(o => o.CoalitionsUpdated));
        }

        [Fact]
        public async Task Staff_set_the_member_parties_of_a_coalition_on_a_new_ballot()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            f.User.UserId = "manager";
            var election = (await f.Admin.CreateAsync(new CreateElectionInput("Parliamentary 2028", ElectionType.Parliamentary, new DateTime(2028, 5, 20), 65, 4m))).Value;
            var a = (await f.Parties.CreateAsync(new PartyInput("Party A", "PA", PartyKind.Party, null))).Value;
            var b = (await f.Parties.CreateAsync(new PartyInput("Party B", "PB", PartyKind.Party, null))).Value;
            var other = (await f.Parties.CreateAsync(new PartyInput("Other Alliance", "OA", PartyKind.Coalition, null))).Value;
            var coalition = (await f.Admin.AddContestantAsync(election, new AddContestantInput(ContestantType.Coalition, "Alliance", "ALL", null))).Value;
            var party = (await f.Admin.AddContestantAsync(election, new AddContestantInput(ContestantType.Party, "Party C", "PC", null))).Value;

            Assert.True((await f.Parties.SetMembersAsync(coalition, new[] { b, a })).Succeeded);
            var members = (await f.Parties.GetMembersByContestantAsync(election))[coalition];
            Assert.Equal(new[] { "PB", "PA" }, members.Select(m => m.Label));

            // Replacing the list keeps only the new members.
            Assert.True((await f.Parties.SetMembersAsync(coalition, new[] { a })).Succeeded);
            Assert.Equal(new[] { "PA" }, (await f.Parties.GetMembersByContestantAsync(election))[coalition].Select(m => m.Label));

            Assert.Equal(FailureKind.Validation, (await f.Parties.SetMembersAsync(coalition, new[] { other })).Failure);
            Assert.Equal(FailureKind.Validation, (await f.Parties.SetMembersAsync(party, new[] { a })).Failure);
        }

        [Fact]
        public async Task The_members_of_an_imported_coalition_cannot_be_changed()
        {
            using var f = new Fixture();
            await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            var amp = await f.Db.Contestants.SingleAsync(c => c.Name == "AMP");
            var cnrt = await f.Db.Parties.SingleAsync(p => p.Acronym == "CNRT");
            Assert.False((await f.Parties.SetMembersAsync(amp.Id, new[] { cnrt.Id })).Succeeded);
            Assert.Equal(3, await f.Db.CoalitionMembers.CountAsync(m => m.ContestantId == amp.Id));
        }
    }
}
