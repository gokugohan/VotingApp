using System;
using System.Linq;
using System.Threading.Tasks;
using VotingApp.Application.AuditLogs;
using VotingApp.Domain.Entities;
using VotingApp.Web.Ui;

namespace VotingApp.Tests
{
    /// <summary>Searching the audit log, and reading its entries.</summary>
    public class AuditLogTests
    {
        private static Audit Entry(DateTime utc, string table, string type, string user, string key = "{\"Id\":\"abc\"}") =>
            new() { DateTime = utc, TableName = table, Type = type, UserId = user, PrimaryKey = key };

        [Fact]
        public async Task Search_filters_by_date_user_action_record_and_pages_newest_first()
        {
            using var f = new Fixture();
            var day = new DateTime(2027, 3, 20, 0, 0, 0, DateTimeKind.Utc);
            f.Db.AuditLogs.RemoveRange(f.Db.AuditLogs);
            for (var i = 0; i < 120; i++) f.Db.AuditLogs.Add(Entry(day.AddMinutes(i), "ResultSheet", "Update", "clerk"));
            f.Db.AuditLogs.Add(Entry(day.AddDays(1), "Party", "Create", null, "{\"Id\":\"party-1\"}"));
            await f.Db.SaveChangesAsync();
            var log = new AuditLogService(f.Db);

            var first = await log.SearchAsync(new AuditQuery(), 1);
            Assert.Equal(121, first.Total);
            Assert.Equal(50, first.Items.Count);
            Assert.Equal(3, first.Pages);
            Assert.Equal("Party", first.Items[0].TableName); // newest first

            var last = await log.SearchAsync(new AuditQuery(), 99);
            Assert.Equal(3, last.Page);
            Assert.Equal(21, last.Items.Count);

            Assert.Equal(120, (await log.SearchAsync(new AuditQuery(UserId: "clerk"))).Total);
            Assert.Equal(1, (await log.SearchAsync(new AuditQuery(UserId: AuditLogService.SystemUser))).Total);
            Assert.Equal(1, (await log.SearchAsync(new AuditQuery(Action: "Create"))).Total);
            Assert.Equal(1, (await log.SearchAsync(new AuditQuery(RecordType: "Party"))).Total);
            Assert.Equal(1, (await log.SearchAsync(new AuditQuery(RecordId: "party-1"))).Total);
            Assert.Equal(60, (await log.SearchAsync(new AuditQuery(FromUtc: day, ToUtc: day.AddHours(1)))).Total);
        }

        [Fact]
        public void Entries_show_only_the_fields_that_changed_and_name_sign_ins()
        {
            var update = new Audit
            {
                TableName = "ResultSheet", Type = "Update",
                OldValues = "{\"Status\":\"Verified\",\"Notes\":\"x\"}", NewValues = "{\"Status\":\"Approved\",\"Notes\":\"x\"}",
            };
            var change = Assert.Single(AuditDisplay.Changes(update));
            Assert.Equal(("Status", "Verified", "Approved"), (change.Field, change.Before, change.After));
            Assert.Equal("Result sheet", AuditDisplay.RecordName("ResultSheet"));

            var signIn = new Audit
            {
                TableName = "AppUser", Type = "Update",
                OldValues = "{\"LastLoginDateUtc\":\"2027-03-20T01:00:00Z\",\"Email\":\"a@b.c\"}",
                NewValues = "{\"LastLoginDateUtc\":\"2027-03-20T02:00:00Z\",\"Email\":\"a@b.c\"}",
            };
            Assert.Equal("Signed in", AuditDisplay.SignIn(signIn, AuditDisplay.Changes(signIn)));
            Assert.Null(AuditDisplay.SignIn(update, AuditDisplay.Changes(update)));

            var (shortId, full) = AuditDisplay.RecordId("{\"Id\":\"2a048229-eb32-4b7a-bf77-e7051156fae8\"}");
            Assert.Equal("2a048229…", shortId);
            Assert.Equal("2a048229-eb32-4b7a-bf77-e7051156fae8", full);
        }
    }
}
