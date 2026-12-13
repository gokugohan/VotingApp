using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VotingApp.Domain.Entities;

namespace VotingApp.Web.Ui
{
    /// <summary>One changed field of an audit entry.</summary>
    public sealed record AuditChange(string Field, string Before, string After);

    /// <summary>Turns raw audit entries into what a reviewer reads: record names, changed fields, sign-ins, Dili time.</summary>
    public static class AuditDisplay
    {
        /// <summary>Timor-Leste time, UTC+9 all year.</summary>
        public static readonly TimeSpan Dili = TimeSpan.FromHours(9);

        public static DateTime ToDili(DateTime utc) => utc + Dili;

        // English names of the recorded classes; translated through the language files.
        private static readonly Dictionary<string, string> Records = new()
        {
            ["ResultSheet"] = "Result sheet",
            ["ResultSheetEntry"] = "Votes on a result sheet",
            ["ResultSheetCorrection"] = "Formal correction",
            ["Election"] = "Election",
            ["ElectionRound"] = "Election round",
            ["RoundContestant"] = "Contestant on a ballot",
            ["Contestant"] = "Contestant",
            ["CoalitionMember"] = "Coalition member",
            ["Party"] = "Party",
            ["PartyListCandidate"] = "Candidate on a party list",
            ["Candidate"] = "Candidate",
            ["Area"] = "Administrative area",
            ["PollingStation"] = "Polling station",
            ["PollingStationArea"] = "Polling station location",
            ["ElectionStation"] = "Polling station of an election",
            ["ImportedResult"] = "Published result (past election)",
            ["ImportedResultEntry"] = "Published votes (past election)",
            ["AppUser"] = "User account",
            ["IdentityRole"] = "Role",
            ["IdentityRoleClaim`1"] = "Role permission",
            ["IdentityUserRole`1"] = "Role of a user",
            ["IdentityUserClaim`1"] = "User setting",
            ["UserAreaAssignment"] = "Municipality of a user",
            ["Vote"] = "Vote (legacy quick entry)",
            ["SheetSubmission"] = "Offline sheet submission",
        };

        /// <summary>The English name of a kind of record (to translate), or the class name when unknown.</summary>
        public static string RecordName(string table) => table != null && Records.TryGetValue(table, out var name) ? name : table ?? "";

        /// <summary>The record's key as stored ({"Id":"…"}), reduced to its value; a long id is shortened.</summary>
        public static (string Short, string Full) RecordId(string primaryKey)
        {
            if (string.IsNullOrEmpty(primaryKey)) return ("", "");
            try
            {
                using var doc = JsonDocument.Parse(primaryKey);
                var values = doc.RootElement.ValueKind == JsonValueKind.Object
                    ? doc.RootElement.EnumerateObject().Select(p => Text(p.Value)).ToList()
                    : new List<string> { Text(doc.RootElement) };
                var full = string.Join(" / ", values);
                return (full.Length > 13 ? full[..8] + "…" : full, full);
            }
            catch (JsonException)
            {
                return (primaryKey.Length > 13 ? primaryKey[..8] + "…" : primaryKey, primaryKey);
            }
        }

        /// <summary>
        /// The fields that changed, with their values before and after. For a new record, its values; for a
        /// deleted one, what it held. Fields saved with the same value are left out.
        /// </summary>
        public static IReadOnlyList<AuditChange> Changes(Audit a)
        {
            var before = Values(a.OldValues);
            var after = Values(a.NewValues);
            var fields = before.Keys.Union(after.Keys).ToList();
            return fields
                .Select(f => new AuditChange(f, before.GetValueOrDefault(f), after.GetValueOrDefault(f)))
                .Where(c => a.Type is "Create" or "Delete" ? (c.Before ?? c.After) != null : c.Before != c.After)
                .ToList();
        }

        private static readonly HashSet<string> SignInFields = new() { "LastLoginDateUtc", "LastLoginIPAddress", "AccessFailedCount", "LockoutEnd", "LockoutEnabled" };

        /// <summary>For a user account changed only by signing in: "Signed in", "Failed sign-in", "Locked out", "Disabled" or "Enabled"; otherwise null.</summary>
        public static string SignIn(Audit a, IReadOnlyList<AuditChange> changes)
        {
            if (a.TableName != "AppUser" || a.Type != "Update" || changes.Count == 0 || !changes.All(c => SignInFields.Contains(c.Field))) return null;
            if (changes.Any(c => c.Field == "LastLoginDateUtc")) return "Signed in";
            var lockout = changes.FirstOrDefault(c => c.Field == "LockoutEnd");
            if (lockout?.After != null) return lockout.After.StartsWith("9999") ? "Disabled" : "Locked out";
            if (lockout != null) return "Enabled";
            return "Failed sign-in";
        }

        /// <summary>The English name of the action (to translate).</summary>
        public static string Action(string type) => type switch
        {
            "Create" => "Created",
            "Delete" => "Deleted",
            _ => "Changed",
        };

        private static Dictionary<string, string> Values(string json)
        {
            var values = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(json)) return values;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return values;
                foreach (var p in doc.RootElement.EnumerateObject()) values[p.Name] = Text(p.Value);
            }
            catch (JsonException) { values["(value)"] = json; }
            return values;
        }

        private static string Text(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => e.GetString(),
            _ => e.GetRawText(),
        };
    }
}
