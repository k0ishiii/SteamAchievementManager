using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace SAM.Tests
{
    /// <summary>
    /// The picker filters and re-sorts its whole library each time the search changes (at most
    /// once per pause in typing: the box waits 150 ms before passing its text on). Measured on a
    /// library far larger than real ones, so a change that made this slow shows up here first.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Performance)]
    public class PickerSearchPerformanceTests
    {
        private static readonly string[] _Words = { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf" };

        private readonly ITestOutputHelper _Output;

        public PickerSearchPerformanceTests(ITestOutputHelper output)
        {
            this._Output = output;
        }

        [Fact]
        public async Task FilteringATwentyThousandGameLibraryOnEachSearchChangeStaysFast()
        {
            const int count = 20_000;
            FakeLibrary steam = new();
            var entries = new List<GameListEntry>(count);
            for (var i = 1; i <= count; i++)
            {
                steam.Add((uint)i, string.Create(CultureInfo.InvariantCulture, $"{_Words[i % _Words.Length]} Game {i:D5}"));
                entries.Add(new GameListEntry((uint)i, "normal"));
            }
            var library = new GameLibraryViewModel(steam, _ => Task.FromResult(entries));
            await library.LoadAsync();
            Assert.Equal(count, library.TotalCount);

            // Typing "echo game 1", one character at a time, then clearing the box.
            var searches = new[] { "e", "ec", "ech", "echo", "echo ", "echo g", "echo ga", "echo gam", "echo game", "echo game 1", "" };
            library.SearchText = "warm up";
            library.SearchText = "";

            var watch = Stopwatch.StartNew();
            foreach (var search in searches)
            {
                library.SearchText = search;
            }
            watch.Stop();

            var perChange = watch.Elapsed.TotalMilliseconds / searches.Length;
            this._Output.WriteLine($"{count:N0} games: {perChange:0.0} ms per search change ({watch.Elapsed.TotalMilliseconds:0} ms for {searches.Length})");
            Assert.Equal(count, library.DisplayedCount);
            Assert.True(perChange < 500, $"{perChange:0} ms per search change");

            library.Shutdown();
        }
    }
}
