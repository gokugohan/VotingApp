using System;
using VotingApp.Application.AuditLogs;
using VotingApp.Web.Ui;

namespace VotingApp.Models
{
    /// <summary>The audit log filter as the page sends it; dates are days in Dili time.</summary>
    public sealed class AuditFilter
    {
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string User { get; set; }
        public string Action { get; set; }
        public string Record { get; set; }
        public string Id { get; set; }

        public bool IsEmpty => From == null && To == null && string.IsNullOrEmpty(User) && string.IsNullOrEmpty(Action)
            && string.IsNullOrEmpty(Record) && string.IsNullOrWhiteSpace(Id);

        /// <summary>The query in UTC: from the start of the first day to the end of the last, in Dili time.</summary>
        public AuditQuery ToQuery() => new(
            From.HasValue ? From.Value.Date - AuditDisplay.Dili : null,
            To.HasValue ? To.Value.Date.AddDays(1) - AuditDisplay.Dili : null,
            User, Action, Record, Id);
    }
}
