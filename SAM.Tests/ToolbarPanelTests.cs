using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SAM.UI.Controls;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The toolbar layout: one line drawn the way a grid row with star columns draws it while
    /// everything fits, whole groups moved to further lines when it does not.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class ToolbarPanelTests
    {
        private readonly WpfTestFixture _Fixture;

        public ToolbarPanelTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        /// <summary>A search box of 100 to 300, a group of 100, and an end group of 100.</summary>
        private static (ToolbarPanel Panel, Border Search, Border Filters, Border Actions) Toolbar()
        {
            var search = new Border { MinWidth = 100, MaxWidth = 300, Height = 30 };
            ToolbarPanel.SetFills(search, true);
            var filters = new Border { Width = 100, Height = 20 };
            var actions = new Border { Width = 100, Height = 30 };
            ToolbarPanel.SetAlignsToEnd(actions, true);

            var panel = new ToolbarPanel { LineSpacing = 10 };
            panel.Children.Add(search);
            panel.Children.Add(filters);
            panel.Children.Add(actions);
            return (panel, search, filters, actions);
        }

        private static void Lay(ToolbarPanel panel, double width)
        {
            panel.Measure(new Size(width, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        }

        private static Rect Slot(FrameworkElement element) => LayoutInformation.GetLayoutSlot(element);

        [Fact]
        public void WhereEverythingFitsTheSpareWidthIsSharedLikeAGridsStarColumns()
        {
            this._Fixture.Invoke(() =>
            {
                var (panel, search, filters, actions) = Toolbar();

                Lay(panel, 600);

                // 400 to share: half to the search box, half to the gap before the end group.
                Assert.Equal(new Rect(0, 0, 200, 30), Slot(search));
                Assert.Equal(new Rect(200, 0, 100, 30), Slot(filters));
                Assert.Equal(new Rect(500, 0, 100, 30), Slot(actions));
                Assert.Equal(new Size(600, 30), panel.DesiredSize);
            });
        }

        [Fact]
        public void TheFillingChildStopsAtItsMaximumAndTheGapTakesTheRest()
        {
            this._Fixture.Invoke(() =>
            {
                var (panel, search, filters, actions) = Toolbar();

                Lay(panel, 1000);

                Assert.Equal(new Rect(0, 0, 300, 30), Slot(search));
                Assert.Equal(new Rect(300, 0, 100, 30), Slot(filters));
                Assert.Equal(new Rect(900, 0, 100, 30), Slot(actions));
            });
        }

        [Fact]
        public void AnEndGroupThatNoLongerFitsMovesToALineOfItsOwnAgainstTheEnd()
        {
            this._Fixture.Invoke(() =>
            {
                var (panel, search, filters, actions) = Toolbar();

                Lay(panel, 250);

                // With no end group left on the first line, the search box takes all its spare width.
                Assert.Equal(new Rect(0, 0, 150, 30), Slot(search));
                Assert.Equal(new Rect(150, 0, 100, 30), Slot(filters));
                Assert.Equal(new Rect(150, 40, 100, 30), Slot(actions));
                Assert.Equal(70, panel.DesiredSize.Height);
            });
        }

        [Fact]
        public void TheFillingChildIsNeverGivenLessThanItsMinimum()
        {
            this._Fixture.Invoke(() =>
            {
                var (panel, search, filters, actions) = Toolbar();

                Lay(panel, 150);

                Assert.Equal(new Rect(0, 0, 150, 30), Slot(search));
                Assert.Equal(new Rect(0, 40, 100, 20), Slot(filters));
                Assert.Equal(new Rect(50, 70, 100, 30), Slot(actions));
                Assert.Equal(100, panel.DesiredSize.Height);
                Assert.Null(LayoutInformation.GetLayoutClip(search));

                // Narrower than its minimum, it keeps the minimum: one control cut off by the
                // window's edge, rather than every control squeezed.
                Lay(panel, 80);
                Assert.Equal(100, Slot(search).Width);
            });
        }

        [Fact]
        public void ACollapsedChildTakesNoRoom()
        {
            this._Fixture.Invoke(() =>
            {
                var (panel, search, filters, actions) = Toolbar();
                filters.Visibility = Visibility.Collapsed;

                Lay(panel, 250);

                // One line: the search box at its minimum, as half of the 150 to share is less.
                Assert.Equal(new Rect(0, 0, 100, 30), Slot(search));
                Assert.Equal(new Rect(150, 0, 100, 30), Slot(actions));
                Assert.Equal(30, panel.DesiredSize.Height);
            });
        }

        [Fact]
        public void ASearchBoxHoldingALongTextIsMeasuredAtTheWidthItIsGiven()
        {
            this._Fixture.Invoke(() =>
            {
                var search = new TextBox { MinWidth = 100, MaxWidth = 300, Text = new string('x', 400) };
                ToolbarPanel.SetFills(search, true);
                var panel = new ToolbarPanel();
                panel.Children.Add(search);

                // Measured without a limit, the box asks for as much of the text as its
                // maximum allows. Arranged in less room than it asked for, it would be cut off at
                // the right instead of scrolling its text inside a whole box.
                search.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.Equal(300, search.DesiredSize.Width);

                Lay(panel, 250);

                Assert.Equal(250, Slot(search).Width);
                Assert.True(search.DesiredSize.Width <= 250, $"desired width {search.DesiredSize.Width}");
                Assert.Null(LayoutInformation.GetLayoutClip(search));
            });
        }

        /// <summary>
        /// The end group takes a share of the spare width, so which children belong to it decides
        /// the width a filling child is measured at. Marking one later has to measure again, not
        /// only arrange again: arranged narrower than it was measured, the box is cut off.
        /// </summary>
        [Fact]
        public void MarkingTheEndGroupLaterMeasuresTheFillingChildAgain()
        {
            this._Fixture.Invoke(() =>
            {
                var search = new TextBox { MinWidth = 100, MaxWidth = 1000, Text = new string('x', 400) };
                ToolbarPanel.SetFills(search, true);
                var actions = new Border { Width = 100, Height = 30 };
                var panel = new ToolbarPanel();
                panel.Children.Add(search);
                panel.Children.Add(actions);

                // No end group yet: the search box takes all 500 the other child leaves.
                Lay(panel, 600);
                Assert.Equal(500, Slot(search).Width);

                // Now the gap before the end group shares those 500 with it, as star columns would.
                ToolbarPanel.SetAlignsToEnd(actions, true);
                Lay(panel, 600);

                Assert.Equal(250, Slot(search).Width);
                Assert.True(search.DesiredSize.Width <= 250, $"desired width {search.DesiredSize.Width}");
                Assert.Null(LayoutInformation.GetLayoutClip(search));
            });
        }
    }
}
