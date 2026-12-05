using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// A toolbar shows every control whole at any width its window allows. The toolbars were
    /// single grid rows: below about 1000 pixels the picker's search box shrank and then
    /// vanished while its Refresh button slid off the right edge, and at the manager's minimum
    /// width its search box was left with room for the magnifier icon only.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class ToolbarLayoutTests
    {
        private readonly WpfTestFixture _Fixture;

        public ToolbarLayoutTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        /// <summary>Each place under the toolbar where something is cut off.</summary>
        private static List<string> CutOff(FrameworkElement toolbar)
        {
            var problems = new List<string>();
            Visit(toolbar, toolbar, problems);
            return problems;
        }

        private static void Visit(DependencyObject node, FrameworkElement toolbar, List<string> problems)
        {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                if (VisualTreeHelper.GetChild(node, i) is not FrameworkElement child || child.IsVisible == false)
                {
                    continue;
                }

                // Set when the element was arranged in less room than it needs, so part of it
                // is not drawn: a search box squeezed below its minimum width, or a row of
                // groups wider than the toolbar holding it.
                if (LayoutInformation.GetLayoutClip(child) != null)
                {
                    problems.Add(Describe(child) + " is cut off by the room it was given");
                }

                var box = child.TransformToAncestor(toolbar).TransformBounds(new Rect(child.RenderSize));
                if (box.Left < -0.5 || box.Right > toolbar.ActualWidth + 0.5)
                {
                    problems.Add($"{Describe(child)} spans {box.Left:0} to {box.Right:0}, past the toolbar's {toolbar.ActualWidth:0}");
                }

                // A control's template is the theme's business, and checked by its own tests.
                if (child is Control)
                {
                    continue;
                }
                Visit(child, toolbar, problems);
            }
        }

        private static string Describe(FrameworkElement element)
        {
            var name = AutomationProperties.GetName(element);
            if (string.IsNullOrEmpty(name) == true && element is ContentControl { Content: string text })
            {
                name = text;
            }
            return element.GetType().Name + (string.IsNullOrEmpty(name) == true ? "" : " \"" + name + "\"");
        }

        /// <summary>The toolbar a search box sits in: the nearest border around it.</summary>
        private static Border ToolbarAround(FrameworkElement searchBox)
        {
            DependencyObject node = searchBox;
            do
            {
                node = VisualTreeHelper.GetParent(node);
            }
            while (node is not null and not Border);
            return Assert.IsType<Border>(node);
        }

        [Theory]
        [InlineData(640)] // the picker's minimum width
        [InlineData(820)]
        [InlineData(1080)] // its default width
        [InlineData(1600)]
        public void ThePickerToolbarShowsEveryControlWhole(double width)
        {
            this._Fixture.Invoke(() =>
            {
                FakeLibrary steam = new();
                steam.Add(10, "Alpha");
                Task<List<GameListEntry>> Loader(CancellationToken token) =>
                    Task.FromResult(new List<GameListEntry> { new(10, "normal") });

                var window = new SAM.Picker.MainWindow(new GameLibraryViewModel(steam, Loader))
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Width = width,
                };
                window.Show();
                try
                {
                    WpfTestFixture.Pump();
                    window.UpdateLayout();

                    var toolbar = ToolbarAround((FrameworkElement)window.FindName("_SearchBox"));
                    Assert.Empty(CutOff(toolbar));
                }
                finally
                {
                    window.Close();
                    WpfTestFixture.Pump();
                }
            });
        }

        [Theory]
        [InlineData(720)] // the manager's minimum width
        [InlineData(880)]
        [InlineData(1120)] // its default width
        [InlineData(1600)]
        public void TheManagerToolbarsShowEveryControlWhole(double width)
        {
            this._Fixture.Invoke(() =>
            {
                FakeStats steam = new() { InstallPath = null };
                steam.SeedAchievement("ACH_PLAIN", false);
                steam.SeedInt("kills", 3);
                AchievementManagerViewModel manager = new(steam, new FakeDialogService());

                var window = new SAM.Game.MainWindow(manager)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Width = width,
                };
                window.Show();
                try
                {
                    manager.Load(new UserGameStatsSchema(
                        new List<AchievementDefinition>
                        {
                            new() { Id = "ACH_PLAIN", Name = "Plain", Description = "An ordinary one" },
                        },
                        new List<StatDefinition>
                        {
                            new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 100 },
                        }));
                    WpfTestFixture.Pump();
                    window.UpdateLayout();

                    var problems = CutOff(ToolbarAround((FrameworkElement)window.FindName("_SearchBox")));

                    // The statistics toolbar only exists while its tab is the one shown.
                    manager.IsStatisticsTabSelected = true;
                    WpfTestFixture.Pump();
                    window.UpdateLayout();
                    problems.AddRange(CutOff(ToolbarAround((FrameworkElement)window.FindName("_StatisticsSearchBox"))));

                    Assert.Empty(problems);
                }
                finally
                {
                    window.Close();
                    WpfTestFixture.Pump();
                }
            });
        }
    }
}
