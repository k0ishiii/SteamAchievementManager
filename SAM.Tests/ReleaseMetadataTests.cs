using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Everything that names the version names the same one. <c>release.ps1</c> checks the props
    /// file and the changelog against itself when it runs; this runs on every build, and covers the
    /// readme too, so a mismatch is caught in CI rather than at release time or by a user.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Release)]
    public class ReleaseMetadataTests
    {
        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && File.Exists(Path.Combine(directory.FullName, "SAM.sln")) == false)
            {
                directory = directory.Parent;
            }
            Assert.True(directory != null, "SAM.sln was not found above " + AppContext.BaseDirectory);
            return directory.FullName;
        }

        private static string Read(string relativePath)
        {
            return File.ReadAllText(Path.Combine(RepositoryRoot(), relativePath));
        }

        private static Match Find(string text, string pattern, string what)
        {
            var match = Regex.Match(text, pattern, RegexOptions.Multiline);
            Assert.True(match.Success, what + " was not found.");
            return match;
        }

        private static string DeclaredVersion(out XDocument props)
        {
            props = XDocument.Parse(Read("Directory.Build.props"));
            var version = props.Descendants("Version").Single().Value.Trim();
            Assert.Matches(@"^\d+\.\d+\.\d+$", version);
            return version;
        }

        [Fact]
        public void EveryPlaceThatNamesTheVersionNamesTheOneTheBuildDeclares()
        {
            var version = DeclaredVersion(out var props);
            var readme = Read("README.md");

            var found = new Dictionary<string, string>
            {
                ["Directory.Build.props AssemblyVersion"] = props.Descendants("AssemblyVersion").Single().Value.Trim(),
                ["Directory.Build.props FileVersion"] = props.Descendants("FileVersion").Single().Value.Trim(),
                ["release.ps1 $Version"] = Find(Read("release.ps1"), @"^\$Version = '([^']+)'", "release.ps1's $Version").Groups[1].Value,
                ["CHANGELOG.md newest section"] = Find(Read("CHANGELOG.md"), @"^## \[(\d+\.\d+\.\d+)\]", "A versioned CHANGELOG section").Groups[1].Value,
                ["README.md version badge"] = Find(readme, @"badge/version-([0-9.]+)-", "The README's version badge").Groups[1].Value,
                ["README.md archive name"] = Find(readme, @"SteamAchievementManager-([0-9.]+)-win-x86\.zip", "The README's archive name").Groups[1].Value,
            };

            // The assembly and file versions carry a fourth part.
            var wrong = found
                .Select(place => (place.Key, place.Value, Expected: place.Key.StartsWith("Directory.Build.props", StringComparison.Ordinal) == true ? version + ".0" : version))
                .Where(place => place.Value != place.Expected)
                .Select(place => $"{place.Key} says {place.Value}, not {place.Expected}")
                .ToList();
            Assert.Empty(wrong);
        }

        [Fact]
        public void TheNewestChangelogSectionIsDatedAndLinkedToItsTag()
        {
            var version = DeclaredVersion(out _);
            var changelog = Read("CHANGELOG.md");
            var escaped = Regex.Escape(version);

            var date = Find(changelog, @"^## \[" + escaped + @"\] - (\d{4}-\d{2}-\d{2})\s*$", "A dated CHANGELOG section for " + version).Groups[1].Value;
            Assert.True(
                DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                date + " is not a date.");

            Find(changelog, @"^\[" + escaped + @"\]: https://github\.com/k0ishiii/SteamAchievementManager/compare/v\d+\.\d+\.\d+\.\.\.v" + escaped + @"\s*$", "The compare link for " + version);
            Find(changelog, @"^\[Unreleased\]: https://github\.com/k0ishiii/SteamAchievementManager/compare/v" + escaped + @"\.\.\.HEAD\s*$", "The Unreleased link starting at " + version);
        }
    }
}
