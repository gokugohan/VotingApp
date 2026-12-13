using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Common;
using VotingApp.Application.Elections;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Elections.Rules;

namespace VotingApp.Tests
{
    /// <summary>The scan of the signed sheet before approval, and the public protocol of a polling station.</summary>
    public class ScanRuleTests
    {
        private static ResultSheetService WithScanRule(Fixture f) =>
            new(f.Db, f.User, f.Scopes, new ResultSheetValidator(), f.Results, f.Rosters, new ResultSheetRules());

        /// <summary>Enters and verifies a sheet for the station; returns its id.</summary>
        private static async Task<Guid> VerifiedSheetAsync(Fixture f, ResultSheetService sheets, Guid round, Guid station, SheetFiguresInput figures)
        {
            f.User.UserId = "clerk-1";
            Assert.True((await sheets.SubmitEntryAsync(round, station, figures)).Succeeded);
            var sheetId = (await f.Db.ResultSheets.SingleAsync(s => s.PollingStationAreaId == station)).Id;
            f.User.UserId = "clerk-2";
            Assert.True((await sheets.SubmitVerificationAsync(sheetId, figures)).Value.Matched);
            return sheetId;
        }

        [Fact]
        public async Task A_sheet_without_its_scan_cannot_be_approved_until_one_is_attached()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var sheets = WithScanRule(f);
            var sheetId = await VerifiedSheetAsync(f, sheets, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));

            f.User.UserId = "supervisor";
            var refused = await sheets.ApproveAsync(sheetId);
            Assert.False(refused.Succeeded);
            Assert.Equal(FailureKind.Validation, refused.Failure);
            Assert.Equal(0, (await f.Results.GetSummaryAsync(round)).SheetsCounted);

            Assert.True((await sheets.AttachScanAsync(sheetId, "/uploads/sheets/aileu.jpg")).Succeeded);
            Assert.True((await sheets.ApproveAsync(sheetId)).Succeeded);
            Assert.Equal(1, (await f.Results.GetSummaryAsync(round)).SheetsCounted);
            Assert.True((await sheets.ListStationsAsync(round)).Single(s => s.PollingStationAreaId == Fixture.StationAileu).HasScan);
        }

        [Fact]
        public async Task The_public_protocol_shows_figures_and_scan_only_once_approved()
        {
            using var f = new Fixture();
            f.User.IsAdmin = true;
            var (round, ids) = await f.PresidentialInCountingAsync();
            var sheets = WithScanRule(f);
            var sheetId = await VerifiedSheetAsync(f, sheets, round, Fixture.StationAileu, Fixture.Sheet(ids, 300, 200, 100));
            Assert.True((await sheets.AttachScanAsync(sheetId, "/uploads/sheets/aileu.jpg")).Succeeded);

            var before = await f.Public.GetStationProtocolAsync(round, Fixture.StationAileu);
            Assert.False(before.IsPublished);
            Assert.Null(before.ScanPath);
            Assert.Null(before.BlankVotes);
            Assert.Empty(before.Votes);

            f.User.UserId = "supervisor";
            Assert.True((await sheets.ApproveAsync(sheetId)).Succeeded);
            var after = await f.Public.GetStationProtocolAsync(round, Fixture.StationAileu);
            Assert.True(after.IsPublished);
            Assert.Equal("/uploads/sheets/aileu.jpg", after.ScanPath);
            Assert.Equal(new[] { 300, 200, 100 }, after.Votes.Select(v => v.Votes));
            Assert.Equal(600, after.ValidVotes);
            Assert.Equal("Aileu", after.Municipality);
            Assert.NotNull(after.ApprovedAtUtc);

            Assert.Null(await f.Public.GetStationProtocolAsync(round, Guid.NewGuid())); // not a station of this election
        }
    }
}
