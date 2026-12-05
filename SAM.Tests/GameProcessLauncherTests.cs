using System;
using System.IO;
using System.Linq;
using SAM.Picker;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Covers how the picker composes a launch of the game shell.
    /// </summary>
    /// <remarks>
    /// These exist because of a real release failure: the picker named the executable
    /// <c>SAM.Game.exe</c> and left the operating system to find it. A bare file name is resolved
    /// against the calling process's image directory, the current working directory and PATH --
    /// never against <c>ProcessStartInfo.WorkingDirectory</c> -- so it only ever worked because
    /// development builds happen to put both shells in one folder. The published archive gave
    /// each shell its own directory and the lookup had nothing to find.
    ///
    /// Nothing here starts a process. The launch is asserted on as data: which absolute path was
    /// resolved, and exactly what the game shell would receive.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class GameProcessLauncherTests : IDisposable
    {
        private readonly string _Root;

        public GameProcessLauncherTests()
        {
            this._Root = Path.Combine(Path.GetTempPath(), "sam-launch-" + Guid.NewGuid().ToString("N"));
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

        private static string PlaceGameExecutable(string directory)
        {
            var path = Path.Combine(directory, "SAM.Game.exe");
            File.WriteAllBytes(path, new byte[] { 0x4D, 0x5A });
            return path;
        }

        [Fact]
        public void ResolvesTheGameShellSittingBesideThePicker()
        {
            var shipped = this.MakeDirectory("flat");
            var expected = PlaceGameExecutable(shipped);

            Assert.Equal(expected, GameProcessLauncher.ResolveExecutablePath(shipped));
        }

        [Fact]
        public void ResolvesTheGameShellWhenEachShellHasItsOwnFolder()
        {
            // The layout the 8.0.0 archive actually shipped: SAM.Picker\ and SAM.Game\ side by
            // side. Nothing named relative to the picker could reach across it, which is exactly
            // what users hit.
            var pickerDirectory = this.MakeDirectory("nested", "SAM.Picker");
            var gameDirectory = this.MakeDirectory("nested", "SAM.Game");
            var expected = PlaceGameExecutable(gameDirectory);

            Assert.Equal(expected, GameProcessLauncher.ResolveExecutablePath(pickerDirectory));
        }

        [Fact]
        public void ResolvesNothingWhenTheGameShellIsAbsent()
        {
            var alone = this.MakeDirectory("empty");

            Assert.Null(GameProcessLauncher.ResolveExecutablePath(alone));
        }

        [Fact]
        public void ATrailingSeparatorOnTheBaseDirectoryDoesNotBreakTheSiblingLookup()
        {
            // AppContext.BaseDirectory ends in a separator, so the sibling probe has to survive
            // one before it can walk up a level.
            var pickerDirectory = this.MakeDirectory("trailing", "SAM.Picker") + Path.DirectorySeparatorChar;
            var gameDirectory = this.MakeDirectory("trailing", "SAM.Game");
            var expected = PlaceGameExecutable(gameDirectory);

            Assert.Equal(expected, GameProcessLauncher.ResolveExecutablePath(pickerDirectory));
        }

        /// <summary>
        /// The heart of the fix: what gets started is a rooted path, not a name for the operating
        /// system to look up. The old implementation put the literal "SAM.Game.exe" here and
        /// would fail this outright.
        /// </summary>
        [Fact]
        public void TheLaunchNamesAnAbsolutePathRatherThanAFileNameToBeSearchedFor()
        {
            var shipped = this.MakeDirectory("absolute");
            var executable = PlaceGameExecutable(shipped);

            var startInfo = GameProcessLauncher.CreateStartInfo(executable, 480);

            Assert.True(Path.IsPathRooted(startInfo.FileName), $"'{startInfo.FileName}' is not a rooted path.");
            Assert.Equal(executable, startInfo.FileName);
        }

        [Fact]
        public void TheWorkingDirectoryIsTheGameShellsOwnFolder()
        {
            var shipped = this.MakeDirectory("workdir");
            var executable = PlaceGameExecutable(shipped);

            var startInfo = GameProcessLauncher.CreateStartInfo(executable, 480);

            Assert.Equal(shipped, startInfo.WorkingDirectory);
            Assert.False(startInfo.UseShellExecute);
        }

        [Theory]
        [InlineData(480u, "480")]
        [InlineData(1u, "1")]
        [InlineData(uint.MaxValue, "4294967295")]
        public void TheAppIdIsPassedAsExactlyOneInvariantlyFormattedArgument(uint appId, string expected)
        {
            var shipped = this.MakeDirectory("args-" + appId);
            var executable = PlaceGameExecutable(shipped);

            var startInfo = GameProcessLauncher.CreateStartInfo(executable, appId);

            // One argument, carried as a list rather than a command-line string, so nothing is
            // parsed or quoted on the way to the game shell.
            Assert.Single(startInfo.ArgumentList);
            Assert.Equal(expected, startInfo.ArgumentList[0]);
            Assert.Empty(startInfo.Arguments);
        }

        [Fact]
        public void TheResolvedPathDoesNotDependOnTheCurrentWorkingDirectory()
        {
            // The base directory is the only input. The process's own current directory -- which
            // differs from it here, and is whatever a shortcut or a shell happened to leave it
            // as in the field -- has no bearing on the answer.
            var shipped = this.MakeDirectory("independent");
            var expected = PlaceGameExecutable(shipped);

            Assert.NotEqual(
                Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory),
                Path.TrimEndingDirectorySeparator(shipped));

            var resolved = GameProcessLauncher.ResolveExecutablePath(shipped);
            var startInfo = GameProcessLauncher.CreateStartInfo(resolved, 480);

            Assert.Equal(expected, resolved);
            Assert.Equal(expected, startInfo.FileName);
            Assert.True(Path.IsPathRooted(startInfo.WorkingDirectory));
        }

        [Fact]
        public void APathContainingSpacesSurvivesUntouched()
        {
            var shipped = this.MakeDirectory("with spaces", "Steam Achievement Manager");
            var executable = PlaceGameExecutable(shipped);

            var startInfo = GameProcessLauncher.CreateStartInfo(executable, 480);

            // No quoting was applied and none is needed: the path is carried as a value, not
            // spliced into a command line.
            Assert.Equal(executable, startInfo.FileName);
            Assert.DoesNotContain("\"", startInfo.FileName);
            Assert.Equal(shipped, startInfo.WorkingDirectory);
        }

        [Fact]
        public void AMissingGameShellIsReportedAsNotFoundRatherThanAsAFailedStart()
        {
            // Distinguishing the two is what lets the picker tell the user to extract the whole
            // download, instead of sending them to look for a runtime that is already installed.
            var empty = this.MakeDirectory("reported");

            Assert.Null(GameProcessLauncher.ResolveExecutablePath(empty));
            Assert.DoesNotContain(GameProcessLauncher.EnumerateCandidatePaths(empty), File.Exists);
        }
    }
}
