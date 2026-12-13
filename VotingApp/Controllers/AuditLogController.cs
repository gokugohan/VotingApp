using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.AuditLogs;
using VotingApp.Application.Security;
using VotingApp.Infrastructure.Identity;
using VotingApp.Models;
using VotingApp.Web.Ui;

namespace VotingApp.Controllers
{
    /// <summary>Every change saved through the application: searchable by date, user, action and record, 50 a page, and downloadable.</summary>
    [Authorize(Policy = Permissions.ViewAuditLog)]
    public class AuditLogController : BaseController
    {
        private readonly AuditLogService auditLogs;
        private readonly UserManager<AppUser> users;

        public AuditLogController(AuditLogService auditLogs, UserManager<AppUser> users)
        {
            this.auditLogs = auditLogs;
            this.users = users;
        }

        public async Task<IActionResult> Index([FromQuery] AuditFilter filter, int page = 1)
        {
            var ct = HttpContext.RequestAborted;
            ViewData["Filter"] = filter;
            ViewData["Users"] = await UserNamesAsync();
            ViewData["RecordTypes"] = await auditLogs.RecordTypesAsync(ct);
            return View(await auditLogs.SearchAsync(filter.ToQuery(), page, ct));
        }

        /// <summary>The entries that match the filter as CSV (UTF-8), newest first, up to 100,000.</summary>
        public async Task<IActionResult> Csv([FromQuery] AuditFilter filter)
        {
            var names = await UserNamesAsync();
            var entries = await auditLogs.ExportAsync(filter.ToQuery(), HttpContext.RequestAborted);
            var csv = new StringBuilder();
            csv.AppendLine("time_dili,time_utc,action,record_type,record_id,user,user_id,field,before,after");
            foreach (var a in entries)
            {
                var changes = AuditDisplay.Changes(a);
                var head = string.Join(",", Cell(AuditDisplay.ToDili(a.DateTime).ToString("yyyy-MM-dd HH:mm:ss")), Cell(a.DateTime.ToString("yyyy-MM-dd HH:mm:ss")),
                    Cell(AuditDisplay.SignIn(a, changes) ?? AuditDisplay.Action(a.Type)), Cell(AuditDisplay.RecordName(a.TableName)), Cell(AuditDisplay.RecordId(a.PrimaryKey).Full),
                    Cell(a.UserId == null ? "system" : names.GetValueOrDefault(a.UserId, a.UserId)), Cell(a.UserId));
                // One line per changed field, so the file can be filtered in a spreadsheet.
                if (changes.Count == 0) csv.AppendLine(head + ",,,");
                foreach (var c in changes) csv.AppendLine(string.Join(",", head, Cell(c.Field), Cell(c.Before), Cell(c.After)));
            }
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
            return File(bytes, "text/csv; charset=utf-8", $"audit-log-{DateTime.UtcNow + AuditDisplay.Dili:yyyyMMdd-HHmm}.csv");
        }

        private async Task<Dictionary<string, string>> UserNamesAsync() =>
            await users.Users.AsNoTracking().OrderBy(u => u.Email).ToDictionaryAsync(u => u.Id, u => u.Email ?? u.UserName, HttpContext.RequestAborted);

        /// <summary>A CSV cell, quoted when needed; a leading =, +, - or @ is neutralised so spreadsheets do not run it as a formula.</summary>
        private static string Cell(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if ("=+-@\t\r".IndexOf(value[0]) >= 0) value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
