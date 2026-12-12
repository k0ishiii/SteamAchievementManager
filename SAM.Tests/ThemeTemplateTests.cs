using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The theme's own control templates, against what WPF expects of a replacement template.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class ThemeTemplateTests
    {
        private readonly WpfTestFixture _Fixture;

        public ThemeTemplateTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static Window Host(UIElement content)
        {
            Window host = new()
            {
                Content = content,
                Width = 320,
                Height = 200,
                ShowInTaskbar = false,
                Left = -32000,
                Top = -32000,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            host.Show();
            WpfTestFixture.Pump();
            return host;
        }

        private static IEnumerable<AutomationPeer> Descendants(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren() ?? new List<AutomationPeer>())
            {
                yield return child;
                foreach (var grandchild in Descendants(child))
                {
                    yield return grandchild;
                }
            }
        }

        /// <summary>
        /// WPF's TextBoxBase hands a box's Padding to the ScrollViewer in its template by itself.
        /// The template also bound that same Padding to the ScrollViewer's margin, so every box
        /// was inset twice: the search boxes' placeholder sits where the padding says, and typed
        /// text started 28 pixels further right.
        /// </summary>
        [Fact]
        public void TypedTextStartsWhereThePaddingSaysAndNoFurther()
        {
            this._Fixture.Invoke(() =>
            {
                TextBox box = new()
                {
                    Padding = new Thickness(28, 0, 8, 0),
                    Text = "space",
                };
                var host = Host(box);
                try
                {
                    var first = box.GetRectFromCharacterIndex(0);

                    // One pixel of border, the 28 of padding, and the little WPF's text view
                    // keeps to itself: not another 28 on top.
                    Assert.False(first.IsEmpty);
                    Assert.InRange(first.Left, 28.0, 36.0);
                }
                finally
                {
                    host.Close();
                }
            });
        }

        /// <summary>
        /// TabControl finds the presenter of the selected tab's content by the name
        /// PART_SelectedContentHost, and the selected tab's automation peer reaches that content
        /// through it. The theme's template left the name off, so UI Automation (and with it a
        /// screen reader) saw both tab headers and nothing under either of them.
        /// </summary>
        [Fact]
        public void TheSelectedTabsContentIsReachableThroughUiAutomation()
        {
            this._Fixture.Invoke(() =>
            {
                TabControl tabs = new();
                tabs.Items.Add(new TabItem { Header = "First", Content = new Button { Content = "Inside the first tab" } });
                tabs.Items.Add(new TabItem { Header = "Second", Content = new Button { Content = "Inside the second tab" } });
                var host = Host(tabs);
                try
                {
                    var peer = UIElementAutomationPeer.CreatePeerForElement(tabs);
                    var names = Descendants(peer).Select(p => p.GetName()).ToList();

                    Assert.Contains("Inside the first tab", names);
                    Assert.DoesNotContain("Inside the second tab", names);
                }
                finally
                {
                    host.Close();
                }
            });
        }

        private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var nested in VisualDescendants(child))
                {
                    yield return nested;
                }
            }
        }

        /// <summary>
        /// The tooltip's border stops at 420 units, and a plain string inside it was drawn on one
        /// line, so a longer explanation was cut off mid-word: the badge of a change not yet stored
        /// showed "Until then nothing has c" (seen on screen before 9.1.0 shipped).
        /// </summary>
        [Fact]
        public void ALongTooltipWrapsInsideItsBorderInsteadOfBeingCutOff()
        {
            this._Fixture.Invoke(() =>
            {
                ToolTip tip = new()
                {
                    Content = "Will be unlocked in Steam when you press Store changes. Until then nothing has changed in Steam.",
                    Style = (Style)Application.Current.FindResource(typeof(ToolTip)),
                };
                tip.ApplyTemplate();
                tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                tip.Arrange(new Rect(tip.DesiredSize));

                var border = VisualDescendants(tip).OfType<Border>().First();
                var text = VisualDescendants(tip).OfType<TextBlock>().Single();
                var room = border.MaxWidth - border.Padding.Left - border.Padding.Right - border.BorderThickness.Left - border.BorderThickness.Right;

                Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
                Assert.True(text.DesiredSize.Width <= room, $"The text needs {text.DesiredSize.Width} units; the border has {room}.");
                Assert.True(text.DesiredSize.Height > text.FontSize * 2, $"The text is {text.DesiredSize.Height} units high: one line.");
            });
        }
    }
}
