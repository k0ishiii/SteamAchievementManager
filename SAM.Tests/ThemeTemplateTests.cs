using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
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
    }
}
