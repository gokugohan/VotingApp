using System;
using System.IO;
using System.Text.RegularExpressions;
using VotingApp.Web;

namespace VotingApp.Tests
{
    public class AppVersionTests
    {
        [Fact]
        public void Version_and_commit_are_read_from_the_build()
        {
            var v = AppVersion.Parse("0.9.0+2b2ea03f0c1d2e3f");
            Assert.Equal("0.9.0", v.Version);
            Assert.Equal("2b2ea03", v.ShortCommit);
            Assert.Equal(("1.2.3", ""), (AppVersion.Parse("1.2.3").Version, AppVersion.Parse("1.2.3").Commit));
            Assert.Equal("0.0.0", AppVersion.Parse(null).Version);
        }

        [Fact]
        public void The_running_build_carries_the_version_from_Directory_Build_props()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "VotingApp.sln"))) dir = dir.Parent;
            var props = File.ReadAllText(Path.Combine(dir!.FullName, "Directory.Build.props"));
            var expected = Regex.Match(props, "<VersionPrefix>(.+?)</VersionPrefix>").Groups[1].Value;
            Assert.Matches(@"^\d+\.\d+\.\d+$", expected);
            Assert.Equal(expected, AppVersion.Current.Version);

            // A release is listed in the changelog.
            Assert.Contains($"## [{expected}]", File.ReadAllText(Path.Combine(dir.FullName, "CHANGELOG.md")));
        }
    }
}
