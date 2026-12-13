using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Abstractions;
using VotingApp.Domain.Entities;

namespace VotingApp.Application.AuditLogs
{
    /// <summary>What to look for in the audit log. Times are UTC; the end is exclusive.</summary>
    public sealed record AuditQuery(
        DateTime? FromUtc = null,
        DateTime? ToUtc = null,
        string UserId = null,
        string Action = null,
        string RecordType = null,
        string RecordId = null);

    public sealed record AuditPage(IReadOnlyList<Audit> Items, int Total, int Page, int PageSize)
    {
        public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
        public int First => Total == 0 ? 0 : (Page - 1) * PageSize + 1;
        public int Last => (Page - 1) * PageSize + Items.Count;
    }

    public class AuditLogService
    {
        public const int PageSize = 50;
        public const int ExportLimit = 100_000;
        private readonly IAppDbContext db;

        public AuditLogService(IAppDbContext db) => this.db = db;

        /// <summary>One page of the entries that match, newest first, with the number that match in all.</summary>
        public async Task<AuditPage> SearchAsync(AuditQuery query, int page = 1, CancellationToken ct = default)
        {
            var matching = Filter(query);
            var total = await matching.CountAsync(ct);
            var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
            page = Math.Clamp(page, 1, pages);
            var items = await Newest(matching).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            return new AuditPage(items, total, page, PageSize);
        }

        /// <summary>The entries that match, newest first, up to <see cref="ExportLimit"/>, for download.</summary>
        public Task<List<Audit>> ExportAsync(AuditQuery query, CancellationToken ct = default) =>
            Newest(Filter(query)).Take(ExportLimit).ToListAsync(ct);

        /// <summary>The kinds of record that appear in the log, for the filter.</summary>
        public Task<List<string>> RecordTypesAsync(CancellationToken ct = default) =>
            db.AuditLogs.AsNoTracking().Select(a => a.TableName).Distinct().OrderBy(t => t).ToListAsync(ct);

        private IQueryable<Audit> Filter(AuditQuery q)
        {
            var log = db.AuditLogs.AsNoTracking();
            if (q.FromUtc.HasValue) log = log.Where(a => a.DateTime >= q.FromUtc.Value);
            if (q.ToUtc.HasValue) log = log.Where(a => a.DateTime < q.ToUtc.Value);
            if (!string.IsNullOrEmpty(q.UserId)) log = q.UserId == SystemUser ? log.Where(a => a.UserId == null) : log.Where(a => a.UserId == q.UserId);
            if (!string.IsNullOrEmpty(q.Action)) log = log.Where(a => a.Type == q.Action);
            if (!string.IsNullOrEmpty(q.RecordType)) log = log.Where(a => a.TableName == q.RecordType);
            if (!string.IsNullOrWhiteSpace(q.RecordId)) { var id = q.RecordId.Trim(); log = log.Where(a => a.PrimaryKey.Contains(id)); }
            return log;
        }

        private static IQueryable<Audit> Newest(IQueryable<Audit> log) => log.OrderByDescending(a => a.DateTime).ThenByDescending(a => a.Id);

        /// <summary>Filter value for changes made by the application itself (seeding, imports at start-up).</summary>
        public const string SystemUser = "system";
    }
}
