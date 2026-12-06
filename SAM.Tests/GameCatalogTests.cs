using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.XPath;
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

        private static readonly string Tab = ((char)9).ToString();
        private static readonly string LineFeed = ((char)10).ToString();
        private static readonly string NoBreakSpace = ((char)0x00A0).ToString();
        private static readonly string FullwidthFour = ((char)0xFF14).ToString();

        /// <summary>
        /// The list used to be read through an XPath document, <c>/games/game</c>, each node's
        /// <c>ValueAsLong</c>. This is that reader, unchanged, kept as the reference the
        /// forward-only reader that replaced it must agree with.
        /// </summary>
        private static List<GameListEntry> ReadWithXPath(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return null;
            }

            try
            {
                List<GameListEntry> entries = new();
                XmlReaderSettings settings = new()
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    CloseInput = false,
                };

                using (MemoryStream stream = new(data, false))
                using (var reader = XmlReader.Create(stream, settings))
                {
                    XPathDocument document = new(reader);
                    var nodes = document.CreateNavigator().Select("/games/game");
                    while (nodes.MoveNext() == true)
                    {
                        var id = nodes.Current.ValueAsLong;
                        if (id <= 0 || id > uint.MaxValue)
                        {
                            continue;
                        }

                        var type = nodes.Current.GetAttribute("type", "");
                        entries.Add(new((uint)id, string.IsNullOrEmpty(type) == true ? "normal" : type));
                    }
                }

                return entries.Count > 0 ? entries : null;
            }
            catch (XmlException)
            {
                return null;
            }
            catch (FormatException)
            {
                return null;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        private static string Describe(List<GameListEntry> entries)
        {
            return entries == null
                ? "nothing"
                : string.Join(",", entries.Select(entry => entry.Id + ":" + entry.Type));
        }

        private static void AssertReadAsXPathReadIt(string document)
        {
            var data = Xml(document);
            var expected = Describe(ReadWithXPath(data));
            var actual = Describe(GameCatalog.TryParse(data));
            Assert.True(
                expected == actual,
                "XPath read [" + expected + "] but the reader read [" + actual + "] from: " + document);
        }

        public static IEnumerable<object[]> TrickyDocuments()
        {
            string[] documents =
            {
                "<games><game>480</game></games>",
                "<?xml version='1.0' encoding='utf-8'?><games><game type='demo'>1</game><game type=''>2</game><game>3</game></games>",
                "<games><game> 480 </game><game>" + Tab + "730" + LineFeed + "</game></games>",
                "<games>" + LineFeed + Tab + "<game>480</game>" + LineFeed + "</games>",
                "<games><game>4<!-- note -->80</game></games>",
                "<games><game>4<?pi data?>80</game></games>",
                "<games><game><![CDATA[480]]></game></games>",
                "<games><game>4<![CDATA[8]]>0</game></games>",
                "<games><game><id>480</id></game></games>",
                "<games><game>4<a/> <b/>80</game></games>",
                "<games xml:space='preserve'><game>4<a/> <b/>80</game></games>",
                "<games><game xml:space='preserve'> 480 </game></games>",
                "<games><game>4<game>8</game>0</game></games>",
                "<games><game>&#52;80</game></games>",
                "<games><game>&#x34;&#x38;0</game></games>",
                "<games><game>&amp;</game></games>",
                "<games><game>+480</game></games>",
                "<games><game>000480</game></games>",
                "<games><game>-5</game><game>0</game><game>-0</game><game>480</game></games>",
                "<games><game>4294967295</game><game>4294967296</game></games>",
                "<games><game>99999999999999999999</game></games>",
                "<games><game>480.0</game></games>",
                "<games><game>4 80</game></games>",
                "<games><game/></games>",
                "<games><game type='demo'/></games>",
                "<games><game></game></games>",
                "<games><game> </game></games>",
                "<games><game>" + NoBreakSpace + "480</game></games>",
                "<games><game>" + FullwidthFour + "80</game></games>",
                "<games><other>5</other><game>480</game><x><game>7</game></x></games>",
                "<games version='2'><game type='mod' extra='1'>480</game></games>",
                "<games xmlns='urn:x'><game>480</game></games>",
                "<g:games xmlns:g='urn:x'><game>480</game></g:games>",
                "<games><g:game xmlns:g='urn:x'>480</g:game><game>730</game></games>",
                "<games><game x:type='demo' xmlns:x='urn:x'>480</game></games>",
                "<games><game type='demo' type='mod'>480</game></games>",
                "<games><game>480</game></games><!-- end -->",
                "<games><game>480</game></games><more/>",
                "<games><game>480</game></games>junk",
                "<!-- first --><?pi?><games><game>480</game></games>",
                "<games/>",
                "<games>stray<game>480</game>text</games>",
                "<games><game>480</game><game>abc</game></games>",
                "<games><game>480</game><game>730</games>",
                "<games><game>480</game>",
                "<games><game>48",
                "<GAMES><game>480</game></GAMES>",
                "<games><Game>480</Game><game>730</game></games>",
                "<games><game TYPE='demo'>480</game></games>",
            };

            return documents.Select(document => new object[] { document });
        }

        [Theory]
        [MemberData(nameof(TrickyDocuments))]
        public void ReadsATrickyDocumentExactlyAsTheXPathReaderDid(string document)
        {
            AssertReadAsXPathReadIt(document);
        }

        /// <summary>
        /// Documents put together at random from valid and damaged pieces, some cut short, read
        /// by both readers. The seed is fixed, so a failure repeats.
        /// </summary>
        [Fact]
        public void ReadsRandomDocumentsExactlyAsTheXPathReaderDid()
        {
            string[] pieces =
            {
                "<game>480</game>", "<game type='demo'>730</game>", "<game type=''>10</game>",
                "<game> 20 </game>", "<game>0</game>", "<game>-1</game>", "<game>4294967296</game>",
                "<game>x</game>", "<game/>", "<game><![CDATA[30]]></game>", "<game>4<!--c-->0</game>",
                "<game><i>50</i></game>", "<other>60</other>", "<other><game>70</game></other>", "stray",
                "<!-- c -->", "<?pi?>", " ", LineFeed, "<game>&#56;0</game>", "<game>+90</game>",
                "<game>1<a/> <b/>2</game>", "<game xml:space='preserve'>3<a/> <b/>4</game>",
            };

            Random random = new(9000);
            for (var round = 0; round < 3000; round++)
            {
                StringBuilder builder = new();
                if (random.Next(4) == 0)
                {
                    builder.Append("<?xml version='1.0'?>");
                }

                var root = random.Next(10) == 0 ? "list" : "games";
                builder.Append('<').Append(root).Append('>');
                for (int count = random.Next(8), i = 0; i < count; i++)
                {
                    builder.Append(pieces[random.Next(pieces.Length)]);
                }
                builder.Append("</").Append(root).Append('>');

                if (random.Next(10) == 0)
                {
                    builder.Append(random.Next(2) == 0 ? "<!-- after -->" : "<after/>");
                }

                var document = builder.ToString();
                if (random.Next(6) == 0)
                {
                    document = document.Substring(0, random.Next(document.Length));
                }

                AssertReadAsXPathReadIt(document);
            }
        }

        /// <summary>
        /// The picker reads the whole list, about 97,000 games, at every start. Through an XPath
        /// document that allocated several times the size of the list it returned, a tree thrown
        /// away at once; read forward-only, it is the list and little else.
        /// </summary>
        [Fact]
        public void ReadingAHundredThousandGamesAllocatesLittleMoreThanTheListItself()
        {
            StringBuilder builder = new("<?xml version='1.0'?><games>");
            for (var id = 1; id <= 100_000; id++)
            {
                builder.Append("<game>").Append(id).Append("</game>");
            }
            var data = Xml(builder.Append("</games>").ToString());

            // Once to settle the JIT and the reader's own statics.
            Assert.Equal(100_000, GameCatalog.TryParse(data).Count);

            var before = GC.GetAllocatedBytesForCurrentThread();
            var entries = GameCatalog.TryParse(data);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(100_000, entries.Count);
            Assert.True(allocated < 2L * 1024 * 1024, "Reading the list allocated " + allocated + " bytes.");
        }
    }
}
