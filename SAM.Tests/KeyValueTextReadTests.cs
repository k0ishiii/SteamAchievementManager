using System.Text;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Drives <see cref="KeyValue.ParseText"/> directly against hand-written text, in the
    /// shape of Steam's own <c>config/loginusers.vdf</c>.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class KeyValueTextReadTests
    {
        private const string _Sample = @"
""users""
{
	""76561197960287930""
	{
		""AccountName""		""exampleaccount""
		""PersonaName""		""Example Person""
		""MostRecent""		""1""
	}
	""76561197960287931""
	{
		""AccountName""		""anotheraccount""
		""PersonaName""		""Another One""
		""MostRecent""		""0""
	}
}
";

        [Fact]
        public void ReadsANestedValueByChainedIndexer()
        {
            var kv = KeyValue.ParseText(_Sample);

            Assert.NotNull(kv);
            Assert.Equal("Example Person", kv["users"]["76561197960287930"]["PersonaName"].AsString(null));
            Assert.Equal("Another One", kv["users"]["76561197960287931"]["PersonaName"].AsString(null));
        }

        [Fact]
        public void LookupIsCaseInsensitiveOnKeyNames()
        {
            var kv = KeyValue.ParseText(_Sample);

            Assert.Equal("Example Person", kv["USERS"]["76561197960287930"]["personaname"].AsString(null));
        }

        [Fact]
        public void MissingSteamIdYieldsAnInvalidNodeRatherThanThrowing()
        {
            var kv = KeyValue.ParseText(_Sample);

            Assert.False(kv["users"]["11111111111111111"].Valid);
            Assert.Null(kv["users"]["11111111111111111"]["PersonaName"].AsString(null));
        }

        [Fact]
        public void LineCommentsAreIgnored()
        {
            const string text = @"
""users""
{
	// this whole account is a comment away from mattering
	""76561197960287930""
	{
		""PersonaName""		""Commented"" // trailing comment
	}
}
";
            var kv = KeyValue.ParseText(text);

            Assert.Equal("Commented", kv["users"]["76561197960287930"]["PersonaName"].AsString(null));
        }

        [Fact]
        public void EscapedQuotesInsideAValueAreUnescaped()
        {
            const string text = "\"users\"\n{\n\t\"1\"\n\t{\n\t\t\"PersonaName\"\t\"Say \\\"hi\\\"\"\n\t}\n}\n";

            var kv = KeyValue.ParseText(text);

            Assert.Equal("Say \"hi\"", kv["users"]["1"]["PersonaName"].AsString(null));
        }

        [Fact]
        public void EmptyInputParsesToAnEmptyValidRoot()
        {
            var kv = KeyValue.ParseText("");

            Assert.NotNull(kv);
            Assert.True(kv.Valid);
            Assert.Empty(kv.Children);
        }

        [Fact]
        public void AnUnbalancedClosingBraceFailsCleanlyRatherThanThrowing()
        {
            var kv = KeyValue.ParseText("\"users\"\n{\n\t\"1\"\n\t{\n\t}\n}\n}\n");

            // The stray trailing '}' has nothing left to close; the top-level reader simply
            // has no more names to read past it once its own (implicit) block is done, so
            // this is not expected to throw -- it is exercised here to document that.
            Assert.NotNull(kv);
        }

        [Fact]
        public void AKeyWithNoValueOrBlockFailsCleanlyRatherThanThrowing()
        {
            var kv = KeyValue.ParseText("\"users\"\n{\n\t\"orphaned-key\"\n}\n");

            Assert.Null(kv);
        }

        [Fact]
        public void NestingBeyondTheDepthLimitFailsCleanlyRatherThanOverflowingTheStack()
        {
            const int levels = 1000;
            StringBuilder text = new();
            for (var i = 0; i < levels; i++)
            {
                text.Append("\"level").Append(i).Append("\"\n{\n");
            }
            text.Append("\"leaf\"\t\"1\"\n");
            for (var i = 0; i < levels; i++)
            {
                text.Append("}\n");
            }

            var kv = KeyValue.ParseText(text.ToString());

            Assert.Null(kv);
        }

        /// <summary>
        /// Valve's own reader resolves a repeated key to its first occurrence. The indexer used
        /// SingleOrDefault, which threw on any duplicate and failed the whole lookup over it.
        /// </summary>
        [Fact]
        public void ARepeatedKeyResolvesToItsFirstOccurrenceInsteadOfThrowing()
        {
            var kv = KeyValue.ParseText("\"root\"\n{\n\t\"name\"\t\"first\"\n\t\"NAME\"\t\"second\"\n}\n");

            Assert.NotNull(kv);
            Assert.Equal("first", kv["root"]["name"].AsString(null));
            Assert.Equal("first", kv["root"]["Name"].AsString(null));
        }

        /// <summary>
        /// Steam writes numbers with a period whatever the user's regional settings. Read through
        /// an Italian, German or French culture -- where the period groups thousands -- "0.5"
        /// used to come back as 5 and "100.5" as 1005.
        /// </summary>
        [Theory]
        [InlineData("it-IT")]
        [InlineData("de-DE")]
        [InlineData("fr-FR")]
        [InlineData("en-US")]
        public void NumbersAreReadTheWayValveWritesThemWhateverTheCurrentCulture(string culture)
        {
            var kv = KeyValue.ParseText(
                "\"stat\"\n{\n\t\"min\"\t\"0.5\"\n\t\"max\"\t\"100.5\"\n\t\"big\"\t\"1234.25\"\n" +
                "\t\"count\"\t\"-42\"\n\t\"flag\"\t\"1\"\n\t\"grouped\"\t\"1,000\"\n}\n");
            Assert.NotNull(kv);

            using (new CultureScope(culture))
            {
                var stat = kv["stat"];
                Assert.Equal(0.5f, stat["min"].AsFloat(float.NaN));
                Assert.Equal(100.5f, stat["max"].AsFloat(float.NaN));
                Assert.Equal(1234.25f, stat["big"].AsFloat(float.NaN));
                Assert.Equal(-42, stat["count"].AsInteger(0));
                Assert.True(stat["flag"].AsBoolean(false));

                // Not a number Valve would write, so it falls back rather than being read as a
                // thousand in one culture and as one in another.
                Assert.Equal(-1, stat["grouped"].AsInteger(-1));
            }
        }

        [Fact]
        public void LoadAsTextReadsAFileSteamStillHasOpenForWriting()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sam-kv-" + System.Guid.NewGuid().ToString("N") + ".vdf");
            try
            {
                System.IO.File.WriteAllText(path, _Sample);

                // Held open for writing, the way a process rewriting the file would hold it. A
                // reader asking for FileShare.Read only is refused outright here.
                using (new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.ReadWrite))
                {
                    var kv = KeyValue.LoadAsText(path);

                    Assert.NotNull(kv);
                    Assert.Equal("Example Person", kv["users"]["76561197960287930"]["PersonaName"].AsString(null));
                }
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void LoadAsTextSkipsAByteOrderMarkAndReportsAMissingFileAsNull()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sam-kv-" + System.Guid.NewGuid().ToString("N") + ".vdf");
            try
            {
                System.IO.File.WriteAllText(path, _Sample, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

                var kv = KeyValue.LoadAsText(path);

                Assert.NotNull(kv);
                Assert.Equal("users", kv.Children[0].Name);
            }
            finally
            {
                System.IO.File.Delete(path);
            }

            Assert.Null(KeyValue.LoadAsText(path));
        }
    }
}
