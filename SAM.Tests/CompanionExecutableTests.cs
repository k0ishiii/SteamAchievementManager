using System;
using System.IO;
using System.Linq;
using SAM.Core.IO;
using SAM.Game;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// How each shell finds the other: always as an absolute path, beside itself or in a sibling
    /// folder, and never by handing a bare file name to Windows to search for.
    /// </summary>
    /// <remarks>
    /// The picker-to-manager direction was fixed in 8.1.0. The manager-to-picker direction --
    /// SAM.Game run on its own hands over to SAM.Picker -- still named its target bare, which in
    /// the per-shell-folder layout the 8.0.0 and 8.1.0 archives shipped let Windows fall through
    /// to the current working directory and PATH. Nothing here starts a process.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class CompanionExecutableTests : IDisposable
    {
        private readonly string _Root;

        public CompanionExecutableTests()
        {
            this._Root = Path.Combine(Path.GetTempPath(), "sam-companion-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(this._Root);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(this._Root, true);
            }
            catch (Exception)
            {
                // Best-effort cleanup; a locked handle must not fail the run.
            }
        }

        private string MakeDirectory(params string[] parts)
        {
            var path = Path.Combine(new[] { this._Root }.Concat(parts).ToArray());
            Directory.CreateDirectory(path);
            return path;
        }

        private static string Place(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, new byte[] { 0x4D, 0x5A });
            return path;
        }

        [Fact]
        public void ThePickerBesideTheManagerIsFound()
        {
            var shipped = this.MakeDirectory("flat");
            var expected = Place(shipped, "SAM.Picker.exe");
            Place(shipped, "SAM.Game.exe");

            Assert.Equal(expected, PickerProcessLauncher.ResolveExecutablePath(shipped));
        }

        [Fact]
        public void ThePickerInASiblingFolderIsFound()
        {
            // The layout the 8.0.0 and 8.1.0 archives shipped: SAM.Game\ and SAM.Picker\ side by
            // side. Run on its own from SAM.Game\, the manager used to have nothing it could find.
            var gameDirectory = this.MakeDirectory("split", "SAM.Game");
            var pickerDirectory = this.MakeDirectory("split", "SAM.Picker");
            var expected = Place(pickerDirectory, "SAM.Picker.exe");

            Assert.Equal(expected, PickerProcessLauncher.ResolveExecutablePath(gameDirectory));
            Assert.Equal(expected, PickerProcessLauncher.ResolveExecutablePath(gameDirectory + Path.DirectorySeparatorChar));
        }

        [Fact]
        public void APickerBesideTheManagerWinsOverOneInASiblingFolder()
        {
            var gameDirectory = this.MakeDirectory("both", "SAM.Game");
            var beside = Place(gameDirectory, "SAM.Picker.exe");
            Place(this.MakeDirectory("both", "SAM.Picker"), "SAM.Picker.exe");

            Assert.Equal(beside, PickerProcessLauncher.ResolveExecutablePath(gameDirectory));
        }

        [Fact]
        public void NoPickerAnywhereResolvesToNothing()
        {
            Assert.Null(PickerProcessLauncher.ResolveExecutablePath(this.MakeDirectory("empty", "SAM.Game")));
        }

        /// <summary>
        /// The substance of the fix: the only places looked in are derived from the manager's
        /// own folder. A SAM.Picker.exe anywhere else -- the working directory a shortcut left
        /// behind, a folder on PATH -- is never the one chosen, where Windows' search for a bare
        /// name would have found and run it. (The process's working directory is deliberately
        /// not changed here: it is shared by every test running in parallel.)
        /// </summary>
        [Fact]
        public void APickerAnywhereButBesideOrInTheSiblingFolderIsNeverChosen()
        {
            var gameDirectory = this.MakeDirectory("planted", "app", "SAM.Game");
            Place(this.MakeDirectory("planted", "somewhere-else"), "SAM.Picker.exe");
            Place(this.MakeDirectory("planted"), "SAM.Picker.exe");

            Assert.Null(PickerProcessLauncher.ResolveExecutablePath(gameDirectory));

            var cwd = Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory);
            Assert.DoesNotContain(
                CompanionExecutable.EnumerateCandidatePaths(gameDirectory, "SAM.Picker.exe", "SAM.Picker"),
                candidate => string.Equals(Path.GetDirectoryName(candidate), cwd, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void ThePickerIsStartedByAbsolutePathFromItsOwnFolderWithNoArguments()
        {
            var pickerDirectory = this.MakeDirectory("start", "with spaces");
            var executable = Place(pickerDirectory, "SAM.Picker.exe");

            var startInfo = PickerProcessLauncher.CreateStartInfo(executable);

            Assert.True(Path.IsPathFullyQualified(startInfo.FileName));
            Assert.Equal(executable, startInfo.FileName);
            Assert.Equal(pickerDirectory, startInfo.WorkingDirectory);
            Assert.False(startInfo.UseShellExecute);
            Assert.Empty(startInfo.ArgumentList);
        }

        [Fact]
        public void CandidatesAreBesideThenSiblingInThatOrder()
        {
            var baseDirectory = Path.Combine(this._Root, "a", "SAM.Game");

            var candidates = CompanionExecutable.EnumerateCandidatePaths(baseDirectory, "SAM.Picker.exe", "SAM.Picker").ToList();

            Assert.Equal(
                new[]
                {
                    Path.Combine(baseDirectory, "SAM.Picker.exe"),
                    Path.Combine(this._Root, "a", "SAM.Picker", "SAM.Picker.exe"),
                },
                candidates);
        }

        [Fact]
        public void WithoutAFolderNameOnlyTheExecutableBesideIsACandidate()
        {
            var candidates = CompanionExecutable.EnumerateCandidatePaths(this._Root, "SAM.Picker.exe", null).ToList();

            Assert.Equal(new[] { Path.Combine(this._Root, "SAM.Picker.exe") }, candidates);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void NoBaseDirectoryMeansNoCandidates(string baseDirectory)
        {
            Assert.Empty(CompanionExecutable.EnumerateCandidatePaths(baseDirectory, "SAM.Picker.exe", "SAM.Picker"));
            Assert.Null(CompanionExecutable.Resolve(baseDirectory, "SAM.Picker.exe", "SAM.Picker"));
        }

        [Fact]
        public void ADriveRootHasNoSiblingToLookIn()
        {
            var root = Path.GetPathRoot(this._Root);

            var candidates = CompanionExecutable.EnumerateCandidatePaths(root, "SAM.Picker.exe", "SAM.Picker").ToList();

            Assert.Equal(new[] { Path.Combine(root, "SAM.Picker.exe") }, candidates);
        }

        [Fact]
        public void StartInfoArgumentsTravelAsAListNotAsACommandLine()
        {
            var executable = Place(this.MakeDirectory("args"), "SAM.Game.exe");

            var startInfo = CompanionExecutable.CreateStartInfo(executable, "480", "with \"quotes\" and spaces");

            Assert.Equal(new[] { "480", "with \"quotes\" and spaces" }, startInfo.ArgumentList);
            Assert.Equal("", startInfo.Arguments);
        }

        [Fact]
        public void StartInfoRefusesAMissingPath()
        {
            Assert.Throws<ArgumentNullException>(() => CompanionExecutable.CreateStartInfo(null));
            Assert.Throws<ArgumentNullException>(() => CompanionExecutable.CreateStartInfo(""));
        }
    }
}
