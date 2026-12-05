using System.Text;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The master game list parser, driven directly with bytes -- no network, no cache. The list
    /// is downloaded over the internet, so what it must refuse matters as much as what it reads.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class GameCatalogTests
    {
        private static byte[] Xml(string text) => Encoding.UTF8.GetBytes(text);

        [Fact]
        public void ReadsEveryGameWithItsType()
        {
            var entries = GameCatalog.TryParse(Xml(
                "<?xml version=\"1.0\"?><games>" +
                "<game type=\"normal\">480</game>" +
                "<game type=\"demo\">1234</game>" +
                "<game type=\"mod\">4000</game>" +
                "<game type=\"junk\">99</game>" +
                "</games>"));

            Assert.NotNull(entries);
            Assert.Equal(4, entries.Count);
            Assert.Equal(480u, entries[0].Id);
            Assert.Equal("normal", entries[0].Type);
            Assert.Equal("demo", entries[1].Type);
            Assert.Equal("mod", entries[2].Type);
            Assert.Equal("junk", entries[3].Type);
        }

        /// <summary>
        /// An id outside what an app id can be was cast straight to uint, which wraps: one past
        /// uint.MaxValue plus 480 came out as 480, and -1 as 4294967295. The list is downloaded,
        /// so a damaged or tampered entry is skipped instead of being turned into another app.
        /// </summary>
        [Fact]
        public void AnIdThatIsNotAValidAppIdIsSkippedRatherThanWrappedIntoAnother()
        {
            var entries = GameCatalog.TryParse(Xml(
                "<games><game>4294967776</game><game>-1</game><game>0</game><game>730</game></games>"));

            Assert.Equal(730u, Assert.Single(entries).Id);
        }

        [Fact]
        public void AGameWithNoTypeIsTreatedAsANormalGame()
        {
            var entries = GameCatalog.TryParse(Xml("<games><game>480</game><game type=\"\">730</game></games>"));

            Assert.All(entries, entry => Assert.Equal("normal", entry.Type));
        }

        /// <summary>
        /// A DOCTYPE is refused outright, which is what keeps an external entity (XXE) or an
        /// entity-expansion bomb in a tampered download from ever being resolved.
        /// </summary>
        [Fact]
        public void ADocumentTypeDeclarationIsRefusedRatherThanProcessed()
        {
            var entries = GameCatalog.TryParse(Xml(
                "<?xml version=\"1.0\"?>" +
                "<!DOCTYPE games [<!ENTITY id \"480\">]>" +
                "<games><game>&id;</game></games>"));

            Assert.Null(entries);
        }

        [Fact]
        public void AnExternalEntityIsNeverFetched()
        {
            var entries = GameCatalog.TryParse(Xml(
                "<?xml version=\"1.0\"?>" +
                "<!DOCTYPE games [<!ENTITY secret SYSTEM \"file:///C:/Windows/win.ini\">]>" +
                "<games><game>&secret;</game></games>"));

            Assert.Null(entries);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not xml at all")]
        [InlineData("<games><game>480</game>")]
        [InlineData("<games><game>four-eighty</game></games>")]
        [InlineData("<games></games>")]
        [InlineData("<other><game>480</game></other>")]
        public void AnythingThatIsNotAUsableListParsesToNothing(string text)
        {
            Assert.Null(GameCatalog.TryParse(Xml(text)));
        }

        [Fact]
        public void NoDataParsesToNothing()
        {
            Assert.Null(GameCatalog.TryParse(null));
            Assert.Null(GameCatalog.TryParse(new byte[0]));
        }
    }
}
