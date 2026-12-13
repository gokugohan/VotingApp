using System.Reflection;

namespace VotingApp.Web
{
    /// <summary>
    /// The running release: the version set in Directory.Build.props and the git commit it was built from,
    /// read from the assembly's informational version ("0.9.0+2b2ea03…").
    /// </summary>
    public sealed record AppVersion(string Version, string Commit)
    {
        public static AppVersion Current { get; } = Parse(
            typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

        /// <summary>The first 7 characters of the commit, as git shows it; empty when unknown.</summary>
        public string ShortCommit => Commit.Length > 7 ? Commit[..7] : Commit;

        public static AppVersion Parse(string informational)
        {
            if (string.IsNullOrEmpty(informational)) return new AppVersion("0.0.0", "");
            var plus = informational.IndexOf('+');
            return plus < 0 ? new AppVersion(informational, "") : new AppVersion(informational[..plus], informational[(plus + 1)..]);
        }
    }
}
