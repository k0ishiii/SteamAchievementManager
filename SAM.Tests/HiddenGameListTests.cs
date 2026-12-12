using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Settings;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The games a user hid from the picker, kept on disk between starts. A choice the user made must
    /// survive a restart, and a damaged or unreadable file must never cost them the choices in it.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class HiddenGameListTests
    {
        private static string ListPath(TemporaryFolder folder) => Path.Combine(folder.Path, HiddenGameList.FileName);

        private static HiddenGameList LoadFrom(TemporaryFolder folder) => HiddenGameList.LoadFrom(new[] { folder.Path });

        [Fact]
        public void HidingAndRestoringGamesChangesOnlyThoseGames()
        {
            HiddenGameList hidden = new();

            Assert.True(hidden.Hide(480));
            Assert.True(hidden.Hide(220));
            Assert.True(hidden.Hide(70));
            Assert.Equal(new[] { 70u, 220u, 480u }, hidden.AppIds);

            Assert.True(hidden.Restore(220));
            Assert.False(hidden.Contains(220));
            Assert.True(hidden.Contains(480));
            Assert.Equal(2, hidden.Count);

            Assert.Equal(2, hidden.RestoreAll());
            Assert.Equal(0, hidden.Count);
        }

        [Fact]
        public void HidingAGameTwiceOrHidingNoGameChangesNothing()
        {
            HiddenGameList hidden = new();
            Assert.True(hidden.Hide(480));

            Assert.False(hidden.Hide(480));
            Assert.False(hidden.Hide(0));
            Assert.False(hidden.Restore(220));
            Assert.Equal(0, new HiddenGameList().RestoreAll());
            Assert.Equal(new[] { 480u }, hidden.AppIds);
        }

        [Fact]
        public async Task HiddenGamesAreStillHiddenAfterARestart()
        {
            using TemporaryFolder folder = new();
            var hidden = LoadFrom(folder);
            hidden.Hide(480);
            hidden.Hide(220);
            Assert.True(await hidden.SaveAsync(CancellationToken.None));

            var reloaded = LoadFrom(folder);

            Assert.Null(reloaded.LoadProblem);
            Assert.Equal(new[] { 220u, 480u }, reloaded.AppIds);
        }

        [Fact]
        public async Task RestoringEveryGameIsAlsoKeptAcrossARestart()
        {
            using TemporaryFolder folder = new();
            var hidden = LoadFrom(folder);
            hidden.Hide(480);
            await hidden.SaveAsync(CancellationToken.None);

            var reloaded = LoadFrom(folder);
            reloaded.RestoreAll();
            Assert.True(await reloaded.SaveAsync(CancellationToken.None));

            Assert.Empty(LoadFrom(folder).AppIds);
        }

        [Fact]
        public void NoFileMeansNothingIsHiddenAndNothingIsWrong()
        {
            using TemporaryFolder folder = new();

            var hidden = LoadFrom(folder);

            Assert.Equal(0, hidden.Count);
            Assert.Null(hidden.LoadProblem);
            Assert.False(File.Exists(ListPath(folder)));
        }

        [Fact]
        public async Task AListKeptInMemoryWritesNothing()
        {
            HiddenGameList hidden = new();
            hidden.Hide(480);

            Assert.True(await hidden.SaveAsync(CancellationToken.None));
            Assert.Null(hidden.LoadProblem);
        }

        /// <summary>
        /// The file is written whole and renamed into place: nothing half written is left beside it,
        /// and what is read back is exactly the format this version reads.
        /// </summary>
        [Fact]
        public async Task ASaveLeavesOnlyTheListItself()
        {
            using TemporaryFolder folder = new();
            var hidden = LoadFrom(folder);
            hidden.Hide(480);

            await hidden.SaveAsync(CancellationToken.None);

            Assert.Equal(new[] { HiddenGameList.FileName }, Directory.GetFiles(folder.Path).Select(Path.GetFileName));
            Assert.Equal(new[] { 480u }, HiddenGameList.TryParse(File.ReadAllBytes(ListPath(folder)), out _).ToArray());
        }

        /// <summary>
        /// Saves run in the background, one after another; whichever runs last must write the list
        /// as it finally is, not as it was when some earlier save began.
        /// </summary>
        [Fact]
        public async Task ManySavesInARowEndWithTheLastState()
        {
            using TemporaryFolder folder = new();
            var hidden = LoadFrom(folder);
            var saves = Enumerable.Range(1, 40).Select(i =>
            {
                hidden.Hide((uint)i);
                return hidden.SaveAsync(CancellationToken.None);
            }).ToList();
            hidden.Restore(7);
            saves.Add(hidden.SaveAsync(CancellationToken.None));

            Assert.All(await Task.WhenAll(saves), Assert.True);
            var stored = LoadFrom(folder).AppIds;
            Assert.Equal(39, stored.Count);
            Assert.DoesNotContain(7u, stored);
        }

        [Theory]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[480,480,220]}", new uint[] { 220, 480 })]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[]}", new uint[0])]
        [InlineData("{\"hiddenAppIds\":[480],\"version\":1,\"other\":\"ignored\"}", new uint[] { 480 })]
        public void ListsThisVersionWroteAreRead(string json, uint[] expected)
        {
            var parsed = HiddenGameList.TryParse(Encoding.UTF8.GetBytes(json), out var problem);

            Assert.Null(problem);
            Assert.Equal(expected, parsed.OrderBy(id => id).ToArray());
        }

        /// <summary>
        /// Anything that is not a list of real app ids is refused whole: an id of 0, a negative or
        /// fractional number, text, or a number past the largest app id would otherwise be taken
        /// for a game.
        /// </summary>
        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[480]")]
        [InlineData("{\"version\":2,\"hiddenAppIds\":[480]}")]
        [InlineData("{\"version\":\"1\",\"hiddenAppIds\":[480]}")]
        [InlineData("{\"hiddenAppIds\":[480]}")]
        [InlineData("{\"version\":1}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":{\"480\":true}}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[0]}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[-480]}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[480.5]}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[\"480\"]}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[4294967296]}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[null]}")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[480]")]
        [InlineData("{\"version\":1,\"hiddenAppIds\":[[[[[[[[[[480]]]]]]]]]]}")]
        public void AnythingElseIsRefusedWithAReason(string json)
        {
            Assert.Null(HiddenGameList.TryParse(Encoding.UTF8.GetBytes(json), out var problem));
            Assert.False(string.IsNullOrEmpty(problem));
        }

        /// <summary>
        /// A damaged list starts the picker with every game shown and says why; it is kept as it is
        /// until the user hides something, and then moved aside rather than written over.
        /// </summary>
        [Fact]
        public async Task ADamagedListIsMovedAsideRatherThanWrittenOver()
        {
            using TemporaryFolder folder = new();
            var damaged = Encoding.UTF8.GetBytes("{\"version\":1,\"hiddenAppIds\":[480,");
            File.WriteAllBytes(ListPath(folder), damaged);

            var hidden = LoadFrom(folder);

            Assert.Equal(0, hidden.Count);
            Assert.Contains("could not be read", hidden.LoadProblem, StringComparison.Ordinal);
            Assert.Equal(damaged, File.ReadAllBytes(ListPath(folder)));

            hidden.Hide(220);
            Assert.True(await hidden.SaveAsync(CancellationToken.None));

            Assert.Equal(damaged, File.ReadAllBytes(ListPath(folder) + HiddenGameList.UnreadableSuffix));
            Assert.Equal(new[] { 220u }, LoadFrom(folder).AppIds);
        }

        [Fact]
        public async Task ASecondDamagedListDoesNotReplaceTheFirstOneKeptAside()
        {
            using TemporaryFolder folder = new();
            var first = Encoding.UTF8.GetBytes("first damaged list");
            File.WriteAllBytes(ListPath(folder) + HiddenGameList.UnreadableSuffix, first);
            File.WriteAllBytes(ListPath(folder), Encoding.UTF8.GetBytes("second damaged list"));

            var hidden = LoadFrom(folder);
            hidden.Hide(220);
            await hidden.SaveAsync(CancellationToken.None);

            Assert.Equal(first, File.ReadAllBytes(ListPath(folder) + HiddenGameList.UnreadableSuffix));
            Assert.Equal(
                "second damaged list",
                File.ReadAllText(ListPath(folder) + HiddenGameList.UnreadableSuffix + "-2"));
        }

        [Fact]
        public void AFileFarTooLargeIsNotRead()
        {
            using TemporaryFolder folder = new();
            using (var stream = File.Create(ListPath(folder)))
            {
                stream.SetLength(HiddenGameList.MaximumFileLength + 1);
            }

            var hidden = LoadFrom(folder);

            Assert.Equal(0, hidden.Count);
            Assert.Contains("too large", hidden.LoadProblem, StringComparison.Ordinal);
        }

        /// <summary>
        /// A list another program holds open at start-up (a virus scanner, say) is not damaged. It must
        /// not be written over while it cannot be read, and what it held is kept once it can be.
        /// </summary>
        [Fact]
        public async Task AListThatCouldNotBeOpenedIsNeverWrittenOverAndIsKeptOnceItCanBeRead()
        {
            using TemporaryFolder folder = new();
            File.WriteAllBytes(ListPath(folder), HiddenGameList.Serialize(new uint[] { 480, 70 }));

            HiddenGameList hidden;
            using (new FileStream(ListPath(folder), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                hidden = LoadFrom(folder);
                Assert.Equal(0, hidden.Count);
                Assert.Contains("could not be opened", hidden.LoadProblem, StringComparison.Ordinal);

                hidden.Hide(220);
                Assert.False(await hidden.SaveAsync(CancellationToken.None));
            }

            Assert.True(await hidden.SaveAsync(CancellationToken.None));

            Assert.Equal(new[] { 70u, 220u, 480u }, hidden.AppIds);
            Assert.Equal(new[] { 70u, 220u, 480u }, LoadFrom(folder).AppIds);
            Assert.False(File.Exists(ListPath(folder) + HiddenGameList.UnreadableSuffix));
        }

        [Fact]
        public async Task TheListIsReadFromTheFirstFolderThatHasOneAndSavedToTheFirstThatCanBeWritten()
        {
            using TemporaryFolder first = new();
            using TemporaryFolder second = new();
            File.WriteAllBytes(Path.Combine(second.Path, HiddenGameList.FileName), HiddenGameList.Serialize(new uint[] { 480 }));

            var hidden = HiddenGameList.LoadFrom(new[] { first.Path, second.Path });
            Assert.Equal(new[] { 480u }, hidden.AppIds);

            hidden.Hide(220);
            Assert.True(await hidden.SaveAsync(CancellationToken.None));

            Assert.Equal(new[] { 220u, 480u }, HiddenGameList.LoadFrom(new[] { first.Path }).AppIds);
        }

        [Fact]
        public async Task ASaveWithNowhereToWriteReportsFailure()
        {
            using TemporaryFolder folder = new();
            var notAFolder = Path.Combine(folder.Path, "file");
            File.WriteAllText(notAFolder, "in the way");

            var hidden = HiddenGameList.LoadFrom(new[] { notAFolder });
            hidden.Hide(480);

            Assert.False(await hidden.SaveAsync(CancellationToken.None));
        }
    }
}
