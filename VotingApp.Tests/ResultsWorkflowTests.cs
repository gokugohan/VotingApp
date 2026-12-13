using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VotingApp.Application.Abstractions;
using VotingApp.Application.Common;
using VotingApp.Application.Elections;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Elections.Rules;
using VotingApp.Domain.Entities;
using VotingApp.Infrastructure.Persistence;

namespace VotingApp.Tests
{
    internal sealed class FakeUser : ICurrentUser
    {
        public string UserId { get; set; } = "admin";
        public bool IsAuthenticated => UserId != null;
        public bool IsAdmin { get; set; }
    }

    /// <summary>Real services and AppDbContext over EF in-memory, with two municipalities and one station each.</summary>
    internal sealed class Fixture : IDisposable
    {
        public static readonly Guid StationAileu = Guid.Parse("10000000-0000-0000-0000-000000000001");
        public static readonly Guid StationAinaro = Guid.Parse("10000000-0000-0000-0000-000000000002");

        public FakeUser User { get; } = new();
        public RoundResultsCache Cache { get; } = new();
        public AppDbContext Db { get; }
        public ElectionResultsService Results { get; }
        public PartyListService Lists { get; private set; }
        public ElectionAdminService Admin { get; }
        public ResultSheetService Sheets { get; }
        public UserScopeService Scopes { get; }
        public StationRosterService Rosters { get; }
        public PartyService Parties { get; }
        public ResultsComparisonService Comparisons { get; }
        public PublicResultsService Public { get; }

        public Fixture()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            Db = new AppDbContext(options, User);
            Rosters = new StationRosterService(Db, Cache);
            Results = new ElectionResultsService(Db, Cache,
                new PresidentialResultCalculator(), new ParliamentarySeatAllocator(), Rosters);
            Lists = new PartyListService(Db, new PartyListValidator(), Cache);
            Parties = new PartyService(Db, Results);
            Comparisons = new ResultsComparisonService(Db, Results, Cache);
            Admin = new ElectionAdminService(Db, Results, Lists, Rosters, Parties);
            Scopes = new UserScopeService(Db, User);
            // Most tests are about figures, not scans; ScanRuleTests covers the rule that is on in production.
            Sheets = new ResultSheetService(Db, User, Scopes, new ResultSheetValidator(), Results, Rosters,
                new ResultSheetRules { RequireScanForApproval = false });
            Public = new PublicResultsService(Db, Cache, Rosters);

            Db.Areas.AddRange(
                new Area { Id = "TLS001", Name = "Aileu", Level = AreaHierarchy.Municipality },
                new Area { Id = "TLS00101", Name = "Aileu Vila", ParentId = "TLS001", Level = AreaHierarchy.AdministrativePost },
                new Area { Id = "TLS0010101", Name = "Seloi Malere", ParentId = "TLS00101", Level = AreaHierarchy.Village },
                new Area { Id = "TLS002", Name = "Ainaro", Level = AreaHierarchy.Municipality },
                new Area { Id = "TLS00201", Name = "Maubisse", ParentId = "TLS002", Level = AreaHierarchy.AdministrativePost },
                new Area { Id = "TLS0020101", Name = "Horai-Quic", ParentId = "TLS00201", Level = AreaHierarchy.Village });
            Db.PollingStationAreas.AddRange(
                new PollingStationArea { Id = StationAileu, AreaId = "TLS0010101", PollingStation = new PollingStation { Id = Guid.NewGuid(), Name = "EB Seloi" } },
                new PollingStationArea { Id = StationAinaro, AreaId = "TLS0020101", PollingStation = new PollingStation { Id = Guid.NewGuid(), Name = "EB Horai" } });
            Db.SaveChanges();
        }

        /// <summary>Presidential election with candidates A, B, C, opened for counting. Returns (roundId, contestant ids).</summary>
        public async Task<(Guid RoundId, Guid[] Ids)> PresidentialInCountingAsync()
        {
            var election = (await Admin.CreateAsync(new CreateElectionInput("Presidential 2027", ElectionType.Presidential, new DateTime(2027, 3, 20), null, null))).Value;
            var ids = new List<Guid>();
            foreach (var name in new[] { "A", "B", "C" })
            {
                ids.Add((await Admin.AddContestantAsync(election, new AddContestantInput(ContestantType.Candidate, name, null, null))).Value);
            }
            Assert.True((await Admin.SetStatusAsync(election, ElectionStatus.Counting)).Succeeded);
            var round = await Db.ElectionRounds.SingleAsync(r => r.ElectionId == election);
            return (round.Id, ids.ToArray());
        }

        /// <summary>A consistent sheet: votes add up to ballots used; received = used + spoiled + unused.</summary>
        public static SheetFiguresInput Sheet(Guid[] ids, int a, int b, int c) => new(
            RegisteredVoters: 1000, BallotsReceived: 1000, BallotsUsed: a + b + c + 10, BallotsSpoiled: 5,
            BallotsUnused: 1000 - (a + b + c + 10) - 5, BlankVotes: 6, InvalidVotes: 4,
            ContestantVotes: new Dictionary<Guid, int> { [ids[0]] = a, [ids[1]] = b, [ids[2]] = c });

        public void Dispose() => Db.Dispose();
    }

    public class ResultsWorkflowTests
    {
        [Fact]
        public async Task Sheet_goes_entered_verified_approved_and_is_counted()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();

            f.User.UserId = "clerk-1";
            var entry = await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            Assert.True(entry.Succeeded, entry.Error);
            Assert.False(entry.Value.HasErrors);

            var sheetId = (await f.Db.ResultSheets.SingleAsync()).Id;
            var sameUser = await f.Sheets.SubmitVerificationAsync(sheetId, Fixture.Sheet(ids, 300, 200, 100));
            Assert.Equal(FailureKind.Forbidden, sameUser.Failure);

            f.User.UserId = "clerk-2";
            var verify = await f.Sheets.SubmitVerificationAsync(sheetId, Fixture.Sheet(ids, 300, 200, 100));
            Assert.True(verify.Succeeded, verify.Error);
            Assert.True(verify.Value.Matched);

            Assert.Equal(0, (await f.Results.GetSummaryAsync(round)).SheetsCounted); // not approved yet

            f.User.UserId = "supervisor";
            Assert.True((await f.Sheets.ApproveAsync(sheetId)).Succeeded);

            var summary = await f.Results.GetSummaryAsync(round);
            Assert.Equal(1, summary.SheetsCounted);
            Assert.Equal(600, summary.ValidVotes);
            Assert.Equal(PresidentialOutcome.Runoff, summary.Presidential.Outcome); // A has exactly 50%: not a majority
        }

        [Fact]
        public async Task Mismatched_second_entry_keeps_sheet_entered_and_names_fields()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();

            f.User.UserId = "clerk-1";
            await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            var sheetId = (await f.Db.ResultSheets.SingleAsync()).Id;

            f.User.UserId = "clerk-2";
            var typo = Fixture.Sheet(ids, 300, 200, 100) with
            {
                ContestantVotes = new Dictionary<Guid, int> { [ids[0]] = 300, [ids[1]] = 290, [ids[2]] = 100 },
            };
            var verify = await f.Sheets.SubmitVerificationAsync(sheetId, typo);

            Assert.True(verify.Succeeded);
            Assert.False(verify.Value.Matched);
            Assert.Equal(new[] { "B" }, verify.Value.MismatchedFields);
            var sheet = await f.Db.ResultSheets.SingleAsync();
            Assert.Equal(ResultSheetStatus.Entered, sheet.Status);
            Assert.Equal(1, sheet.VerificationMismatches);
            Assert.Equal("B", sheet.LastMismatchFields);
        }

        [Fact]
        public async Task Sheet_with_arithmetic_errors_cannot_be_approved()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var bad = Fixture.Sheet(ids, 300, 200, 100) with { BallotsUsed = 999 }; // doesn't match the votes

            f.User.UserId = "clerk-1";
            var entry = await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, bad);
            Assert.True(entry.Succeeded);         // saved as typed from paper...
            Assert.True(entry.Value.HasErrors);   // ...but flagged

            var sheetId = (await f.Db.ResultSheets.SingleAsync()).Id;
            f.User.UserId = "clerk-2";
            Assert.True((await f.Sheets.SubmitVerificationAsync(sheetId, bad)).Value.Matched);

            f.User.UserId = "supervisor";
            var approve = await f.Sheets.ApproveAsync(sheetId);
            Assert.Equal(FailureKind.Validation, approve.Failure);
        }

        [Fact]
        public async Task Clerk_cannot_touch_stations_outside_assigned_municipality()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            await f.Scopes.SetAssignmentsAsync("aileu-clerk", new[] { "TLS001" });

            f.User.IsAdmin = false;
            f.User.UserId = "aileu-clerk";
            Assert.True((await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, Fixture.Sheet(ids, 1, 2, 3))).Succeeded);
            var outside = await f.Sheets.SubmitEntryAsync(round, Fixture.StationAinaro, Fixture.Sheet(ids, 1, 2, 3));
            Assert.Equal(FailureKind.Forbidden, outside.Failure);

            var visible = await f.Sheets.ListStationsAsync(round);
            Assert.Equal(new[] { Fixture.StationAileu }, visible.Select(s => s.PollingStationAreaId));
        }

        [Fact]
        public async Task Entry_is_refused_while_election_is_not_counting()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var election = (await f.Admin.CreateAsync(new CreateElectionInput("P", ElectionType.Presidential, DateTime.Today, null, null))).Value;
            var a = (await f.Admin.AddContestantAsync(election, new AddContestantInput(ContestantType.Candidate, "A", null, null))).Value;
            var round = (await f.Db.ElectionRounds.SingleAsync()).Id;

            var result = await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, new SheetFiguresInput(1, 1, 1, 0, 0, 0, 0, new Dictionary<Guid, int> { [a] = 1 }));
            Assert.Equal(FailureKind.Conflict, result.Failure);
        }

        [Fact]
        public async Task Reopen_sends_approved_sheet_back_and_uncounts_it()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            f.User.UserId = "clerk-1";
            await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, Fixture.Sheet(ids, 3, 2, 1));
            var sheetId = (await f.Db.ResultSheets.SingleAsync()).Id;
            f.User.UserId = "clerk-2";
            await f.Sheets.SubmitVerificationAsync(sheetId, Fixture.Sheet(ids, 3, 2, 1));
            await f.Sheets.ApproveAsync(sheetId);
            Assert.Equal(1, (await f.Results.GetSummaryAsync(round)).SheetsCounted);

            Assert.Equal(FailureKind.Validation, (await f.Sheets.ReopenAsync(sheetId, " ")).Failure);
            Assert.True((await f.Sheets.ReopenAsync(sheetId, "Wrong station number on paper")).Succeeded);

            var sheet = await f.Db.ResultSheets.SingleAsync();
            Assert.Equal(ResultSheetStatus.Entered, sheet.Status);
            Assert.Contains("Wrong station number", sheet.Notes);
            Assert.Equal(0, (await f.Results.GetSummaryAsync(round)).SheetsCounted); // cache was invalidated
        }

        [Fact]
        public async Task Lock_then_runoff_between_top_two()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();

            foreach (var (station, votes) in new[] { (Fixture.StationAileu, (a: 300, b: 250, c: 150)), (Fixture.StationAinaro, (a: 100, b: 200, c: 50)) })
            {
                f.User.UserId = "clerk-1";
                await f.Sheets.SubmitEntryAsync(round, station, Fixture.Sheet(ids, votes.a, votes.b, votes.c));
                var id = (await f.Db.ResultSheets.SingleAsync(s => s.PollingStationAreaId == station)).Id;
                f.User.UserId = "clerk-2";
                await f.Sheets.SubmitVerificationAsync(id, Fixture.Sheet(ids, votes.a, votes.b, votes.c));
                f.User.UserId = "supervisor";
                Assert.True((await f.Sheets.ApproveAsync(id)).Succeeded);
            }

            f.User.UserId = "national";
            var locked = await f.Sheets.LockApprovedAsync(round);
            Assert.Equal(2, locked.Value);

            // A 400, B 450, C 200 of 1050 valid: nobody > 50% -> runoff B vs A.
            var summary = await f.Results.GetSummaryAsync(round);
            Assert.Equal(PresidentialOutcome.Runoff, summary.Presidential.Outcome);

            var election = (await f.Db.ElectionRounds.SingleAsync(r => r.Id == round)).ElectionId;
            var runoff = await f.Admin.CreateRunoffAsync(election, new DateTime(2027, 4, 20));
            Assert.True(runoff.Succeeded, runoff.Error);
            var ballot = await f.Db.RoundContestants.Where(rc => rc.ElectionRoundId == runoff.Value).OrderBy(rc => rc.BallotPosition).Select(rc => rc.ContestantId).ToListAsync();
            Assert.Equal(new[] { ids[1], ids[0] }, ballot);

            Assert.Equal(FailureKind.Conflict, (await f.Admin.CreateRunoffAsync(election, DateTime.Today)).Failure);
        }

        [Fact]
        public async Task Changes_are_audited_with_the_current_user()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            f.User.UserId = "manager-7";
            await f.PresidentialInCountingAsync();
            Assert.Contains(await f.Db.AuditLogs.ToListAsync(), a => a.TableName == nameof(Election) && a.UserId == "manager-7");
        }
    }

    public class PublicResultsServiceTests
    {
        /// <summary>Aileu sheet approved (A=300,B=200,C=100); Ainaro sheet only entered (A=1,B=2,C=3).</summary>
        private static async Task<(Fixture F, Guid Round, Guid[] Ids, PublicResultsService Svc)> ArrangeAsync(Action<Fixture> beforeOpening = null)
        {
            var f = new Fixture();
            f.User.IsAdmin = true;
            beforeOpening?.Invoke(f);
            var (round, ids) = await f.PresidentialInCountingAsync();
            f.User.UserId = "clerk-1";
            await f.Sheets.SubmitEntryAsync(round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            await f.Sheets.SubmitEntryAsync(round, Fixture.StationAinaro, Fixture.Sheet(ids, 1, 2, 3));
            var aileu = (await f.Db.ResultSheets.SingleAsync(s => s.PollingStationAreaId == Fixture.StationAileu)).Id;
            f.User.UserId = "clerk-2";
            await f.Sheets.SubmitVerificationAsync(aileu, Fixture.Sheet(ids, 300, 200, 100));
            f.User.UserId = "supervisor";
            Assert.True((await f.Sheets.ApproveAsync(aileu)).Succeeded);
            return (f, round, ids, f.Public);
        }

        [Fact]
        public async Task Dashboard_lists_only_rounds_in_counting_or_later_newest_first()
        {
            var (f, round, _, svc) = await ArrangeAsync();
            using var __ = f;
            f.User.UserId = "manager";
            // A newer election still in set-up must not become the featured round.
            await f.Admin.CreateAsync(new CreateElectionInput("Parliamentary 2028", ElectionType.Parliamentary, new DateTime(2028, 5, 1), null, null));

            var rounds = await svc.ListPublishedRoundsAsync();
            var featured = Assert.Single(rounds);
            Assert.Equal(round, featured.RoundId);
            Assert.Equal("Presidential 2027", featured.Label);
        }

        [Fact]
        public async Task Breakdown_counts_only_approved_sheets_per_municipality()
        {
            var (f, round, ids, svc) = await ArrangeAsync();
            using var _ = f;
            var b = await svc.GetBreakdownAsync(round);

            var aileu = b.Municipalities.Single(m => m.Name == "Aileu");
            var ainaro = b.Municipalities.Single(m => m.Name == "Ainaro");
            Assert.Equal((1, 1, 600L), (aileu.PollingStations, aileu.SheetsCounted, aileu.ValidVotes));
            Assert.Equal(ids[0], aileu.LeaderId);
            Assert.Equal("tl-an", aileu.MapKey);
            Assert.Equal((1, 0, 0L), (ainaro.PollingStations, ainaro.SheetsCounted, ainaro.ValidVotes));
            Assert.Null(ainaro.LeaderId);
        }

        [Fact]
        public async Task Station_list_never_reveals_unapproved_figures()
        {
            var (f, round, ids, svc) = await ArrangeAsync();
            using var _ = f;
            var ainaro = Assert.Single(await svc.GetStationsAsync(round, "TLS002"));
            Assert.Equal(ResultSheetStatus.Entered, ainaro.Status);
            Assert.False(ainaro.IsCounted);
            Assert.Empty(ainaro.Votes);
            Assert.Null(ainaro.BallotsUsed);

            var aileu = Assert.Single(await svc.GetStationsAsync(round, "TLS001"));
            Assert.Equal(300, aileu.Votes[ids[0]]);
            Assert.Equal("Aileu Vila", aileu.AdministrativePost);
        }

        [Fact]
        public async Task Csv_has_one_row_per_counted_sheet_and_neutralises_formulas()
        {
            var (f, round, ids, svc) = await ArrangeAsync(fx =>
            {
                fx.Db.PollingStations.Local.Single(p => p.Name == "EB Seloi").Name = "=HYPERLINK(\"x\"), Seloi";
                fx.Db.SaveChanges();
            });
            using var _ = f;

            var lines = (await svc.ExportCountedSheetsCsvAsync(round)).TrimEnd().Split(Environment.NewLine);
            Assert.Equal(2, lines.Length); // header + Aileu only
            Assert.EndsWith(",A,B,C", lines[0]);
            Assert.StartsWith("TLS001,Aileu,Aileu Vila,Seloi Malere,", lines[1]);
            Assert.Contains("\"'=HYPERLINK(\"\"x\"\"), Seloi\"", lines[1]);
            Assert.EndsWith(",300,200,100", lines[1]);
        }
    }

    public class ElectionStationTests
    {
        [Fact]
        public async Task Opening_an_election_freezes_its_polling_stations()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var electionId = (await f.Db.ElectionRounds.SingleAsync(r => r.Id == round)).ElectionId;

            Assert.Equal(2, await f.Db.ElectionStations.CountAsync(s => s.ElectionId == electionId));
            var roster = await f.Rosters.GetForElectionAsync(electionId);
            Assert.True(roster.IsFrozen);
        }

        [Fact]
        public async Task Later_station_changes_do_not_alter_a_running_election()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();

            // After opening: rename and move one station, add a new one.
            var location = await f.Db.PollingStationAreas.Include(p => p.PollingStation).SingleAsync(p => p.Id == Fixture.StationAileu);
            location.PollingStation.Name = "Renamed later";
            location.AreaId = "TLS0020101"; // moved to Ainaro
            var added = new Domain.Entities.PollingStationArea
            {
                Id = Guid.NewGuid(), AreaId = "TLS0010101",
                PollingStation = new Domain.Entities.PollingStation { Id = Guid.NewGuid(), Name = "Opened later" },
            };
            f.Db.PollingStationAreas.Add(added);
            await f.Db.SaveChangesAsync();
            f.Cache.Invalidate(round);

            var aileu = Assert.Single(await f.Public.GetStationsAsync(round, "TLS001"));
            Assert.Equal("EB Seloi", aileu.Station);                       // frozen name and municipality
            Assert.Equal(2, (await f.Results.GetSummaryAsync(round)).PollingStations); // new station not counted

            var entry = await f.Sheets.SubmitEntryAsync(round, added.Id, Fixture.Sheet(ids, 1, 1, 1));
            Assert.Equal(FailureKind.NotFound, entry.Failure);              // not part of this election
        }

        [Fact]
        public async Task A_station_used_by_an_uncertified_election_cannot_be_deleted()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            await f.PresidentialInCountingAsync();
            var stations = new Application.PollingStations.PollingStationService(f.Db,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Application.PollingStations.PollingStationService>.Instance);

            var result = await stations.DeleteLocationAsync(Fixture.StationAinaro);

            Assert.Equal(FailureKind.Conflict, result.Failure);
            Assert.Contains("Presidential 2027", result.Error);
        }

        [Fact]
        public async Task An_election_in_setup_uses_the_live_station_list()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var electionId = (await f.Admin.CreateAsync(new CreateElectionInput("Draft", ElectionType.Presidential, DateTime.Today, null, null))).Value;

            var roster = await f.Rosters.GetForElectionAsync(electionId);

            Assert.False(roster.IsFrozen);
            Assert.Equal(2, roster.Stations.Count);
            Assert.Equal(0, await f.Db.ElectionStations.CountAsync());
        }
    }
}
