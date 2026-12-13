using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Elections;
using VotingApp.Application.Elections.Historical;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Elections.Rules;

namespace VotingApp.Tests
{
    /// <summary>
    /// The published results of the 2017-2023 Timor-Leste elections shipped with the application: the datasets
    /// add up, the import is read-only and repeatable, and our rules reproduce the outcomes the CNE announced.
    /// </summary>
    public class HistoricalResultsTests
    {
        private static async Task<(Fixture F, Dictionary<string, Election> Elections)> ImportedAsync()
        {
            var f = new Fixture();
            var outcomes = await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            Assert.All(outcomes, o => Assert.True(o.Imported, o.Key + ": " + o.Reason));
            var elections = await f.Db.Elections.Include(e => e.Rounds).Where(e => e.ImportKey != null).ToDictionaryAsync(e => e.ImportKey);
            return (f, elections);
        }

        private static Guid Round(Dictionary<string, Election> e, string key, int number = 1) =>
            e[key].Rounds.Single(r => r.Number == number).Id;

        [Fact]
        public void Every_dataset_adds_up()
        {
            var datasets = HistoricalResultsImporter.Datasets();
            Assert.Equal(new[] { "tl-2017-presidential", "tl-2017-parliamentary", "tl-2018-parliamentary-early", "tl-2022-presidential", "tl-2023-parliamentary" },
                datasets.Select(d => d.Key));
            foreach (var d in datasets)
            foreach (var r in d.Rounds)
            {
                var where = $"{d.Key} round {r.Number}";
                Assert.False(string.IsNullOrWhiteSpace(r.SourceName), where);
                Assert.StartsWith("https://", r.SourceUrl);
                var ballots = r.Contestants.Select(c => c.Ballot.ToString()).ToHashSet();
                Assert.Equal(r.Contestants.Count, ballots.Count);

                var national = Assert.Single(r.Units, u => u.Kind == ReportingUnitKind.National);
                var detail = r.Units.Where(u => u.Kind != ReportingUnitKind.National).ToList();
                Assert.Equal(detail.Count, detail.Select(u => u.Code).Distinct().Count());
                var counted = detail.Count > 0 ? detail : new List<HistoricalUnit> { national };
                Assert.All(counted, u => Assert.True(ballots.SetEquals(u.Votes.Keys), $"{where} {u.Code}: votes for every contestant"));

                // Ballots cast = valid + blank + invalid + rejected + abandoned, nationally.
                long valid = counted.Sum(u => u.Votes.Values.Sum(v => (long)v));
                long other = (national.Blank ?? 0) + (national.Invalid ?? 0) + (national.BlankOrInvalid ?? 0) + (national.Rejected ?? 0) + (national.Abandoned ?? 0);
                Assert.Equal((long)national.VotesCast, valid + other);
                if (detail.Count > 0 && detail.All(u => u.Registered.HasValue))
                {
                    Assert.Equal(national.Registered, detail.Sum(u => u.Registered));
                }
            }
        }

        [Fact]
        public async Task Parliamentary_seats_match_the_announced_results()
        {
            var (f, e) = await ImportedAsync();
            using var _ = f;

            async Task<Dictionary<string, int>> Seats(string key) =>
                (await f.Results.GetSummaryAsync(Round(e, key))).Contestants.Where(c => c.Seats > 0).ToDictionary(c => c.Name, c => c.Seats.Value);

            Assert.Equal(new Dictionary<string, int> { ["FRETILIN"] = 23, ["CNRT"] = 22, ["PLP"] = 8, ["PD"] = 7, ["KHUNTO"] = 5 }, await Seats("tl-2017-parliamentary"));
            Assert.Equal(new Dictionary<string, int> { ["AMP"] = 34, ["FRETILIN"] = 23, ["PD"] = 5, ["FDD"] = 3 }, await Seats("tl-2018-parliamentary-early"));
            Assert.Equal(new Dictionary<string, int> { ["CNRT"] = 31, ["FRETILIN"] = 19, ["PD"] = 6, ["KHUNTO"] = 5, ["PLP"] = 4 }, await Seats("tl-2023-parliamentary"));
        }

        [Fact]
        public async Task Presidential_outcomes_match_the_announced_results()
        {
            var (f, e) = await ImportedAsync();
            using var _ = f;
            string Name(RoundSummary s, Guid? id) => s.Contestants.Single(c => c.ContestantId == id).Name;

            var y2017 = await f.Results.GetSummaryAsync(Round(e, "tl-2017-presidential"));
            Assert.Equal(PresidentialOutcome.Elected, y2017.Presidential.Outcome);
            Assert.Equal("Francisco Guterres", Name(y2017, y2017.Presidential.WinnerId));
            Assert.Equal(516_881, y2017.ValidVotes);
            Assert.Equal(11_932, y2017.Imported.BlankOrInvalid); // published together, not as separate figures
            Assert.Equal(ReportingUnitKind.National, y2017.Imported.DetailLevel);

            var first = await f.Results.GetSummaryAsync(Round(e, "tl-2022-presidential", 1));
            Assert.Equal(PresidentialOutcome.Runoff, first.Presidential.Outcome);
            Assert.Equal(new[] { "José Ramos-Horta", "Francisco Guterres Lú-Olo" }, first.Presidential.RunoffContestantIds.Select(id => Name(first, id)));

            var runoff = await f.Results.GetSummaryAsync(Round(e, "tl-2022-presidential", 2));
            Assert.Equal("José Ramos-Horta", Name(runoff, runoff.Presidential.WinnerId));
            Assert.Equal(398_028, runoff.Contestants.Single(c => c.Name == "José Ramos-Horta").Votes);
            Assert.Equal(242_939, runoff.Contestants.Single(c => c.Name == "Francisco Guterres Lú-Olo").Votes);
        }

        [Fact]
        public async Task The_same_party_and_person_are_one_record_across_elections()
        {
            var (f, e) = await ImportedAsync();
            using var _ = f;
            Assert.Equal(1, await f.Db.Parties.CountAsync(p => p.Acronym == "FRETILIN"));
            Assert.Equal(PartyKind.Coalition, (await f.Db.Parties.SingleAsync(p => p.Acronym == "AMP")).Kind);
            var fretilin = await f.Db.Parties.SingleAsync(p => p.Acronym == "FRETILIN");
            Assert.Equal(3, await f.Db.Contestants.CountAsync(c => c.PartyId == fretilin.Id));

            // Lú-Olo stood in 2017 and 2022 under different ballot names: one profile, so results compare.
            var luOlo = await f.Db.Candidates.SingleAsync(c => c.Name == "Francisco Guterres Lú-Olo");
            Assert.Equal(2, await f.Db.Contestants.Where(c => c.CandidateId == luOlo.Id).Select(c => c.ElectionId).Distinct().CountAsync());

            var comparison = await f.Comparisons.GetAsync(Round(e, "tl-2023-parliamentary"));
            Assert.Equal(e["tl-2018-parliamentary-early"].Rounds.Single().Id, comparison.PreviousRoundId);
        }

        [Fact]
        public async Task Breakdown_and_open_data_are_by_municipality_and_abroad_as_published()
        {
            var (f, e) = await ImportedAsync();
            using var _ = f;
            var round = Round(e, "tl-2023-parliamentary");
            var breakdown = await f.Public.GetBreakdownAsync(round);
            Assert.Equal(19, breakdown.Municipalities.Count); // 14 municipalities (with Ataúro) and 5 countries abroad
            Assert.Equal(5, breakdown.Municipalities.Count(m => m.Published.Kind == ReportingUnitKind.Abroad));
            Assert.Equal("tl-dl", breakdown.Municipalities.Single(m => m.MunicipalityId == "TLS006").MapKey);
            Assert.Equal((await f.Results.GetSummaryAsync(round)).ValidVotes, breakdown.Municipalities.Sum(m => m.ValidVotes));

            var csv = Encoding.UTF8.GetString(await f.Public.ExportCountedSheetsFileAsync(round)).Split("\r\n".ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(1 + 1 + 19, csv.Length); // header, national, units
            Assert.StartsWith("unit_code,unit,level,registered_voters,votes_cast", csv[0].TrimStart('﻿'));
            Assert.StartsWith("TL,Timor-Leste,National,890145,705693,2698,10387,,61,26,", csv[1]);

            // Only national totals exist for 2017 presidential: no breakdown, never invented.
            Assert.Empty((await f.Public.GetBreakdownAsync(Round(e, "tl-2017-presidential"))).Municipalities);
        }

        [Fact]
        public async Task Import_is_repeatable_and_the_record_is_read_only()
        {
            var (f, e) = await ImportedAsync();
            using var _ = f;
            var counts = (await f.Db.Elections.CountAsync(), await f.Db.ImportedResults.CountAsync(), await f.Db.Parties.CountAsync());

            var again = await new HistoricalResultsImporter(f.Db, f.Cache).ImportAllAsync();
            Assert.All(again, o => Assert.False(o.Imported));
            Assert.Equal(counts, (await f.Db.Elections.CountAsync(), await f.Db.ImportedResults.CountAsync(), await f.Db.Parties.CountAsync()));

            var presidential = e["tl-2017-presidential"];
            Assert.False((await f.Admin.SetStatusAsync(presidential.Id, ElectionStatus.Certified)).Succeeded);
            Assert.False((await f.Admin.CreateRunoffAsync(presidential.Id, new DateTime(2017, 4, 20))).Succeeded);
            Assert.False((await f.Admin.AddContestantAsync(presidential.Id, new AddContestantInput(ContestantType.Candidate, "Someone", null, null))).Succeeded);
            Assert.Null(await new OfficialResultsService(f.Db, f.Results, f.Public, f.Lists).GetAsync(Round(e, "tl-2023-parliamentary")));
        }
    }
}
