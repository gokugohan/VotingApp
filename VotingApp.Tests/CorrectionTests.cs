using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Common;
using VotingApp.Application.Elections;
using VotingApp.Domain.Elections;

namespace VotingApp.Tests
{
    /// <summary>Formal corrections of locked sheets: recounts, annulments and reinstatements.</summary>
    public class CorrectionTests
    {
        private static readonly CorrectionInput Recount = new(CorrectionBasis.Recount, "Recount minutes, 28 March 2027", "Recount ordered by the municipal tabulation.");

        /// <summary>Enters, verifies, approves and locks a sheet for the station; returns its id.</summary>
        private static async Task<Guid> LockedSheetAsync(Fixture f, Guid round, Guid station, SheetFiguresInput figures)
        {
            f.User.UserId = "clerk-1";
            Assert.True((await f.Sheets.SubmitEntryAsync(round, station, figures)).Succeeded);
            var sheetId = (await f.Db.ResultSheets.SingleAsync(s => s.PollingStationAreaId == station)).Id;
            f.User.UserId = "clerk-2";
            Assert.True((await f.Sheets.SubmitVerificationAsync(sheetId, figures)).Value.Matched);
            f.User.UserId = "supervisor";
            Assert.True((await f.Sheets.ApproveAsync(sheetId)).Succeeded);
            f.User.UserId = "national";
            Assert.True((await f.Sheets.LockApprovedAsync(round)).Succeeded);
            return sheetId;
        }

        private static async Task<string> CsvAsync(Fixture f, Guid round) =>
            Encoding.UTF8.GetString(await f.Public.ExportCountedSheetsFileAsync(round));

        [Fact]
        public async Task Corrected_figures_replace_the_locked_ones_and_keep_the_history()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var sheetId = await LockedSheetAsync(f, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            Assert.Equal(600, (await f.Results.GetSummaryAsync(round)).ValidVotes);
            var signature = await f.Public.GetSignatureAsync(round);

            f.User.UserId = "national";
            var result = await f.Sheets.CorrectFiguresAsync(sheetId, Recount, Fixture.Sheet(ids, 350, 200, 100));
            Assert.True(result.Succeeded, result.Error);

            var summary = await f.Results.GetSummaryAsync(round);
            Assert.Equal(650, summary.ValidVotes);
            Assert.NotEqual(signature, await f.Public.GetSignatureAsync(round)); // live pages refresh

            var sheet = await f.Db.ResultSheets.SingleAsync();
            Assert.Equal(ResultSheetStatus.Locked, sheet.Status);
            Assert.NotNull(sheet.LastCorrectedAt);

            var page = (await f.Sheets.GetCorrectionPageAsync(sheetId)).Value;
            var record = Assert.Single(page.History);
            Assert.Equal(CorrectionKind.Figures, record.Correction.Kind);
            Assert.Equal("Recount minutes, 28 March 2027", record.Correction.Reference);
            Assert.Equal("national", record.Correction.CorrectedByUserId);
            // A: 300 -> 350, and ballots used/unused follow from the sheet helper.
            Assert.Contains(record.Changes, c => c.Field == "A" && c.Before == 300 && c.After == 350);
            Assert.Contains(record.Changes, c => c.Field == "Ballots used" && c.Before == 610 && c.After == 660);
            Assert.DoesNotContain(record.Changes, c => c.Field == "B");

            Assert.Contains(",Corrected,", await CsvAsync(f, round));
            var station = Assert.Single(await f.Public.GetStationsAsync(round, "TLS001"));
            Assert.True(station.IsCorrected);
            Assert.True(station.IsCounted);
        }

        [Fact]
        public async Task A_correction_needs_its_basis_reference_and_reason()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var sheetId = await LockedSheetAsync(f, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            var figures = Fixture.Sheet(ids, 350, 200, 100);

            Assert.Equal(FailureKind.Validation, (await f.Sheets.CorrectFiguresAsync(sheetId, Recount with { Basis = 0 }, figures)).Failure);
            Assert.Equal(FailureKind.Validation, (await f.Sheets.CorrectFiguresAsync(sheetId, Recount with { Reference = " " }, figures)).Failure);
            Assert.Equal(FailureKind.Validation, (await f.Sheets.CorrectFiguresAsync(sheetId, Recount with { Reason = "" }, figures)).Failure);
            Assert.Empty(await f.Db.ResultSheetCorrections.ToListAsync());
        }

        [Fact]
        public async Task Corrected_figures_must_add_up_and_change_something()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var sheetId = await LockedSheetAsync(f, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));

            var same = await f.Sheets.CorrectFiguresAsync(sheetId, Recount, Fixture.Sheet(ids, 300, 200, 100));
            Assert.Equal(FailureKind.Validation, same.Failure);

            var wrongSum = Fixture.Sheet(ids, 350, 200, 100) with { BallotsUsed = 610 };
            Assert.Equal(FailureKind.Validation, (await f.Sheets.CorrectFiguresAsync(sheetId, Recount, wrongSum)).Failure);
            Assert.Equal(600, (await f.Results.GetSummaryAsync(round)).ValidVotes);
        }

        [Fact]
        public async Task Only_locked_sheets_of_an_uncertified_round_can_be_corrected()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();

            // Approved but not locked: the supervisor reopens it instead.
            f.User.UserId = "clerk-1";
            await f.Sheets.SubmitEntryAsync(round, Fixture.StationAinaro, Fixture.Sheet(ids, 10, 20, 30));
            var approved = (await f.Db.ResultSheets.SingleAsync()).Id;
            f.User.UserId = "clerk-2";
            await f.Sheets.SubmitVerificationAsync(approved, Fixture.Sheet(ids, 10, 20, 30));
            f.User.UserId = "supervisor";
            await f.Sheets.ApproveAsync(approved);
            f.User.UserId = "national";
            Assert.Equal(FailureKind.Conflict, (await f.Sheets.CorrectFiguresAsync(approved, Recount, Fixture.Sheet(ids, 11, 20, 30))).Failure);
            Assert.Equal(FailureKind.Conflict, (await f.Sheets.AnnulAsync(approved, Recount)).Failure);

            Assert.True((await f.Sheets.LockApprovedAsync(round)).Succeeded);
            var election = (await f.Db.ElectionRounds.SingleAsync(r => r.Id == round)).ElectionId;
            Assert.True((await f.Admin.SetStatusAsync(election, ElectionStatus.Certified)).Succeeded);

            var afterCertification = await f.Sheets.CorrectFiguresAsync(approved, Recount, Fixture.Sheet(ids, 11, 20, 30));
            Assert.Equal(FailureKind.Conflict, afterCertification.Failure);
        }

        [Fact]
        public async Task Municipal_staff_cannot_correct_locked_sheets()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var sheetId = await LockedSheetAsync(f, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            await f.Scopes.SetAssignmentsAsync("aileu-supervisor", new[] { "TLS001" });

            f.User.IsAdmin = false;
            f.User.UserId = "aileu-supervisor";
            var result = await f.Sheets.CorrectFiguresAsync(sheetId, Recount, Fixture.Sheet(ids, 350, 200, 100));
            Assert.Equal(FailureKind.Forbidden, result.Failure);
        }

        [Fact]
        public async Task An_annulled_station_is_not_counted_until_reinstated()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var aileu = await LockedSheetAsync(f, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            await LockedSheetAsync(f, round, Fixture.StationAinaro, Fixture.Sheet(ids, 10, 20, 30));
            Assert.Equal(660, (await f.Results.GetSummaryAsync(round)).ValidVotes);

            f.User.UserId = "national";
            var ruling = new CorrectionInput(CorrectionBasis.CourtRuling, "Court of Appeal ruling 3/2027", "Irregularities at the station.");
            Assert.True((await f.Sheets.AnnulAsync(aileu, ruling)).Succeeded);
            Assert.Equal(FailureKind.Conflict, (await f.Sheets.AnnulAsync(aileu, ruling)).Failure);
            Assert.Equal(FailureKind.Conflict, (await f.Sheets.CorrectFiguresAsync(aileu, Recount, Fixture.Sheet(ids, 350, 200, 100))).Failure);

            var summary = await f.Results.GetSummaryAsync(round);
            Assert.Equal(60, summary.ValidVotes);
            Assert.Equal(1, summary.SheetsCounted);

            var station = Assert.Single(await f.Public.GetStationsAsync(round, "TLS001"));
            Assert.True(station.IsAnnulled);
            Assert.False(station.IsCounted);
            Assert.Null(station.BallotsUsed); // figures are not published for an annulled station

            var csv = await CsvAsync(f, round);
            var annulledRow = csv.Split('\n').Single(l => l.Contains("EB Seloi"));
            Assert.Contains(",Annulled,", annulledRow);
            Assert.DoesNotContain("300", annulledRow);

            var official = await new OfficialResultsService(f.Db, f.Results, f.Public, f.Lists).GetAsync(round);
            Assert.Equal(1, official.Totals.StationsAnnulled);
            Assert.Equal(0, official.Totals.StationsMissing);

            var overturned = new CorrectionInput(CorrectionBasis.CourtRuling, "Constitutional ruling 1/2027", "Annulment overturned on appeal.");
            Assert.True((await f.Sheets.ReinstateAsync(aileu, overturned)).Succeeded);
            Assert.Equal(660, (await f.Results.GetSummaryAsync(round)).ValidVotes);

            var history = (await f.Sheets.GetCorrectionPageAsync(aileu)).Value.History;
            Assert.Equal(new[] { CorrectionKind.Annulment, CorrectionKind.Reinstatement }, history.Select(h => h.Correction.Kind));
            Assert.All(history, h => Assert.Empty(h.Changes)); // annulment keeps the figures
        }
    }
}
