using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Domain.Elections;

namespace VotingApp.Tests
{
    public class LiveDashboardTests
    {
        [Fact]
        public async Task Latest_results_list_only_approved_stations_newest_first()
        {
            using var f = new Fixture();
            var (round, _) = await PartyRegistryTests.ParliamentaryResultAsync(f, "Parliament 2028", new DateTime(2028, 5, 21), ("A", 300), ("B", 200));

            var latest = Assert.Single(await f.Public.GetLatestReportsAsync(round));
            Assert.Equal(Fixture.StationAileu, latest.StationId);
            Assert.Equal("EB Seloi", latest.StationName);
            Assert.Equal("TLS001", latest.MunicipalityId);

            // An annulled sheet leaves the list.
            var sheet = await f.Db.ResultSheets.SingleAsync(s => s.ElectionRoundId == round);
            sheet.AnnulledAt = DateTime.UtcNow;
            await f.Db.SaveChangesAsync();
            f.Cache.Invalidate(round);
            Assert.Empty(await f.Public.GetLatestReportsAsync(round));
        }

        [Fact]
        public void Reporting_timeline_counts_stations_up_to_each_moment()
        {
            var t0 = new DateTime(2027, 3, 20, 9, 0, 0, DateTimeKind.Utc);
            var times = new[] { t0, t0.AddMinutes(10), t0.AddMinutes(10), t0.AddMinutes(60) };
            var line = Application.Elections.PublicResultsService.Timeline(times, 7);

            Assert.Equal(7, line.Count);
            Assert.Equal((t0, 1), (line[0].AtUtc, line[0].Stations));
            Assert.Equal(3, line[1].Stations); // 10 minutes in: three stations
            Assert.Equal((t0.AddMinutes(60), 4), (line[^1].AtUtc, line[^1].Stations));
            Assert.True(line.Zip(line.Skip(1)).All(p => p.First.Stations <= p.Second.Stations));
            Assert.Empty(Application.Elections.PublicResultsService.Timeline(Array.Empty<DateTime>(), 7));
        }
    }
}
