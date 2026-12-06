using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SAM.Core.Steam;
using SAM.UI.Controls;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The account chip as the user sees it, hosted in a real off-screen window so its template is
    /// applied: Steam's avatar pixels reach the screen unchanged, an avatar never outlives the account
    /// it belongs to, and the chip shows a name only, leaving the SteamID64 to the tooltip.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class ActiveAccountBadgeTests
    {
        private const ulong Account = FakeSteamAccount.DefaultSteamId;

        private readonly WpfTestFixture _Fixture;

        public ActiveAccountBadgeTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T found)
            {
                yield return found;
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                foreach (var child in FindAll<T>(VisualTreeHelper.GetChild(root, i)))
                {
                    yield return child;
                }
            }
        }

        /// <summary>
        /// Shows the badge inside a real, off-screen window, so its ControlTemplate is applied and the
        /// template's own bindings and triggers are what the assertions see.
        /// </summary>
        private static (Window Host, ActiveAccountBadge Badge) BuildHostedBadge()
        {
            ActiveAccountBadge badge = new() { HorizontalAlignment = HorizontalAlignment.Left };
            Window host = new()
            {
                Content = badge,
                Width = 600,
                Height = 80,
                ShowInTaskbar = false,
                Left = -32000,
                Top = -32000,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            host.Show();
            WpfTestFixture.Pump();
            return (host, badge);
        }

        private static T Part<T>(ActiveAccountBadge badge, string name) where T : DependencyObject
        {
            var part = badge.Template.FindName(name, badge) as T;
            Assert.NotNull(part);
            return part;
        }

        private static byte[] PixelsOf(ImageSource source)
        {
            var bitmap = Assert.IsAssignableFrom<BitmapSource>(source);
            var stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            return pixels;
        }

        /// <summary>
        /// Steam hands over RGBA, the screen wants BGRA. One red and one blue pixel tell a swapped image
        /// from a faithful one, which a grey test image never could.
        /// </summary>
        [Fact]
        public void SteamsPixelsReachTheImageInTheColoursSteamGaveThem()
        {
            this._Fixture.Invoke(() =>
            {
                byte[] redThenBlue = { 255, 0, 0, 255, 0, 0, 255, 128 };
                ActiveAccountBadge badge = new() { Avatar = AccountAvatar.FromRgba(Account, 2, 1, redThenBlue) };

                var image = Assert.IsAssignableFrom<BitmapSource>(badge.AvatarImageSource);
                Assert.Equal(PixelFormats.Bgra32, image.Format);
                Assert.Equal(2, image.PixelWidth);
                Assert.Equal(1, image.PixelHeight);
                Assert.True(image.IsFrozen);
                Assert.Equal(new byte[] { 0, 0, 255, 255, 255, 0, 0, 128 }, PixelsOf(image));
            });
        }

        [Fact]
        public void TheTemplateShowsTheAvatarImage()
        {
            this._Fixture.Invoke(() =>
            {
                var (host, badge) = BuildHostedBadge();
                try
                {
                    badge.Avatar = FakeSteamAccount.TestAvatar(Account);
                    WpfTestFixture.Pump();

                    var image = Assert.Single(FindAll<Image>(badge));
                    Assert.NotNull(image.Source);
                    Assert.Same(badge.AvatarImageSource, image.Source);
                }
                finally
                {
                    host.Close();
                }
            });
        }

        /// <summary>No avatar is never dressed up as one: the image is empty and the plain glyph shows.</summary>
        [Fact]
        public void WithoutAnAvatarTheChipShowsThePlainGlyphAndNoPicture()
        {
            this._Fixture.Invoke(() =>
            {
                var (host, badge) = BuildHostedBadge();
                try
                {
                    Assert.Null(badge.AvatarImageSource);
                    Assert.Null(Assert.Single(FindAll<Image>(badge)).Source);
                    Assert.Equal(Visibility.Visible, Part<Path>(badge, "GlyphPath").Visibility);
                }
                finally
                {
                    host.Close();
                }
            });
        }

        /// <summary>
        /// The old badge decoded a cached file in the background, so a cleared or replaced account could
        /// keep its picture until the load finished. Now the image changes in the same call.
        /// </summary>
        [Fact]
        public void ClearingTheAvatarRemovesThePictureInTheSameCall()
        {
            this._Fixture.Invoke(() =>
            {
                ActiveAccountBadge badge = new() { Avatar = FakeSteamAccount.TestAvatar(Account) };
                Assert.NotNull(badge.AvatarImageSource);

                badge.Avatar = null;

                Assert.Null(badge.AvatarImageSource);
            });
        }

        [Fact]
        public void ANewAvatarReplacesTheOldPictureInTheSameCall()
        {
            this._Fixture.Invoke(() =>
            {
                var first = FakeSteamAccount.TestAvatar(Account, shade: 10);
                var second = FakeSteamAccount.TestAvatar(Account, shade: 90);
                ActiveAccountBadge badge = new() { Avatar = first };
                var before = badge.AvatarImageSource;

                badge.Avatar = second;

                Assert.NotSame(before, badge.AvatarImageSource);
                Assert.Equal(second.CopyPixels(), PixelsOf(badge.AvatarImageSource));
            });
        }

        /// <summary>
        /// The chip shows the persona name and nothing else; the SteamID64 that used to sit under it is
        /// only in the tooltip and the screen-reader help text, which both carry the full description.
        /// </summary>
        [Fact]
        public void TheChipShowsOnlyTheNameAndTheTooltipCarriesTheDescription()
        {
            this._Fixture.Invoke(() =>
            {
                var (host, badge) = BuildHostedBadge();
                try
                {
                    const string description = "Steam account Alice (SteamID64 76561197960287930).";
                    badge.DisplayName = "Alice";
                    badge.Description = description;
                    WpfTestFixture.Pump();

                    Assert.Equal(new[] { "Alice" }, FindAll<TextBlock>(badge).Select(text => text.Text).ToArray());

                    var chip = FindAll<Border>(badge).First();
                    Assert.Equal(description, chip.ToolTip);
                    Assert.Equal(description, AutomationProperties.GetHelpText(chip));
                }
                finally
                {
                    host.Close();
                }
            });
        }

        [Fact]
        public void NeedingAttentionTurnsTheNameAndGlyphToTheWarningColour()
        {
            this._Fixture.Invoke(() =>
            {
                var (host, badge) = BuildHostedBadge();
                try
                {
                    var warning = (Brush)badge.FindResource("Brush.Warning");
                    var name = Part<TextBlock>(badge, "NameText");
                    var glyph = Part<Path>(badge, "GlyphPath");
                    Assert.NotSame(warning, name.Foreground);
                    Assert.NotSame(warning, glyph.Stroke);

                    badge.NeedsAttention = true;
                    WpfTestFixture.Pump();
                    Assert.Same(warning, name.Foreground);
                    Assert.Same(warning, glyph.Stroke);

                    badge.NeedsAttention = false;
                    WpfTestFixture.Pump();
                    Assert.NotSame(warning, name.Foreground);
                    Assert.NotSame(warning, glyph.Stroke);
                }
                finally
                {
                    host.Close();
                }
            });
        }

        /// <summary>A persona name of the longest length the view model allows still fits the toolbar.</summary>
        [Fact]
        public void ALongNameIsTrimmedInsteadOfWideningTheChip()
        {
            this._Fixture.Invoke(() =>
            {
                var (host, badge) = BuildHostedBadge();
                try
                {
                    badge.DisplayName = new string('W', 64);
                    WpfTestFixture.Pump();

                    Assert.True(Part<TextBlock>(badge, "NameText").ActualWidth <= 180, "The name grew past its cap.");
                    Assert.True(badge.ActualWidth <= 230, $"The chip is {badge.ActualWidth} wide.");
                }
                finally
                {
                    host.Close();
                }
            });
        }
    }
}
