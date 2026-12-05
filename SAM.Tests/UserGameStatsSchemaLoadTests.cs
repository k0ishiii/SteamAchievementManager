using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Loads a schema end to end -- a binary key-values file on disk, where Steam would keep it,
    /// through the reader and the parser -- rather than handing the parser a prebuilt tree.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class UserGameStatsSchemaLoadTests : IDisposable
    {
        private readonly string _InstallPath;

        public UserGameStatsSchemaLoadTests()
        {
            this._InstallPath = Path.Combine(Path.GetTempPath(), "sam-schema-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(this._InstallPath, "appcache", "stats"));
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(this._InstallPath, true);
            }
            catch (Exception)
            {
                // Best-effort cleanup; a locked handle must not fail the run.
            }
        }

        /// <summary>Just enough of a binary key-values writer to lay out a schema by hand.</summary>
        private sealed class Writer
        {
            private readonly MemoryStream _Stream = new();

            public Writer Begin(string name)
            {
                this._Stream.WriteByte((byte)KeyValueType.None);
                this.Name(name);
                return this;
            }

            public Writer String(string name, string value)
            {
                this._Stream.WriteByte((byte)KeyValueType.String);
                this.Name(name);
                this.Name(value);
                return this;
            }

            public Writer End()
            {
                this._Stream.WriteByte((byte)KeyValueType.End);
                return this;
            }

            public byte[] ToArray() => this._Stream.ToArray();

            private void Name(string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                this._Stream.Write(bytes, 0, bytes.Length);
                this._Stream.WriteByte(0);
            }
        }

        private void WriteSchema(uint appId, byte[] data)
        {
            File.WriteAllBytes(UserGameStatsSchema.GetSchemaPath(this._InstallPath, appId), data);
        }

        private static byte[] BuildFloatStatSchema(uint appId)
        {
            return new Writer()
                .Begin(appId.ToString())
                    .Begin("stats")
                        .Begin("1")
                            .String("type", "2")
                            .String("name", "distance")
                            .String("min", "0.5")
                            .String("max", "100.5")
                            .String("maxchange", "2.5")
                            .String("default", "1.5")
                            .Begin("display").Begin("name").String("english", "Distance").End().End()
                        .End()
                        .Begin("2")
                            .String("type", "4")
                            .Begin("bits")
                                .Begin("0")
                                    .String("name", "ACH_WIN")
                                    .Begin("display")
                                        .Begin("name").String("english", "Winner").End()
                                        .Begin("desc").String("english", "Win once").End()
                                        .String("hidden", "1")
                                    .End()
                                .End()
                            .End()
                        .End()
                    .End()
                .End()
                .End()
                .ToArray();
        }

        /// <summary>
        /// The limits every edit is validated against come out of the schema as text. Read
        /// through an Italian culture, where the period groups thousands, they came back as
        /// 5, 1005, 25 and 15 -- so a valid edit was refused and an invalid one allowed.
        /// </summary>
        [Theory]
        [InlineData("it-IT")]
        [InlineData("de-DE")]
        [InlineData("en-US")]
        public async Task FloatStatLimitsAreReadExactlyWhateverTheCurrentCulture(string culture)
        {
            this.WriteSchema(480, BuildFloatStatSchema(480));

            using (new CultureScope(culture))
            {
                var schema = await UserGameStatsSchema.LoadAsync(this._InstallPath, 480, "english", CancellationToken.None);

                Assert.NotNull(schema);
                var stat = Assert.IsType<FloatStatDefinition>(Assert.Single(schema.Stats));
                Assert.Equal("distance", stat.Id);
                Assert.Equal("Distance", stat.DisplayName);
                Assert.Equal(0.5f, stat.MinValue);
                Assert.Equal(100.5f, stat.MaxValue);
                Assert.Equal(2.5f, stat.MaxChange);
                Assert.Equal(1.5f, stat.DefaultValue);

                var achievement = Assert.Single(schema.Achievements);
                Assert.Equal("ACH_WIN", achievement.Id);
                Assert.Equal("Winner", achievement.Name);
                Assert.Equal("Win once", achievement.Description);
                Assert.True(achievement.IsHidden);
            }
        }

        [Fact]
        public async Task ATruncatedSchemaFileLoadsAsNothingRatherThanThrowing()
        {
            var data = BuildFloatStatSchema(480);
            this.WriteSchema(480, data[..(data.Length / 2)]);

            var schema = await UserGameStatsSchema.LoadAsync(this._InstallPath, 480, "english", CancellationToken.None);

            Assert.Null(schema);
        }

        [Fact]
        public async Task AMissingSchemaFileLoadsAsNothing()
        {
            var schema = await UserGameStatsSchema.LoadAsync(this._InstallPath, 12345, "english", CancellationToken.None);

            Assert.Null(schema);
        }

        [Fact]
        public async Task AnEmptySchemaFileLoadsAsNothing()
        {
            this.WriteSchema(480, Array.Empty<byte>());

            var schema = await UserGameStatsSchema.LoadAsync(this._InstallPath, 480, "english", CancellationToken.None);

            Assert.Null(schema);
        }

        [Fact]
        public async Task ASchemaForAnotherAppIsNotReadAsThisOne()
        {
            // The file is named for 480 but its root describes 730, the shape of a stale or
            // hand-copied cache file.
            this.WriteSchema(480, BuildFloatStatSchema(730));

            var schema = await UserGameStatsSchema.LoadAsync(this._InstallPath, 480, "english", CancellationToken.None);

            Assert.Null(schema);
        }

        [Fact]
        public async Task LocalisedTextFallsBackToEnglishWhenTheRequestedLanguageIsMissing()
        {
            this.WriteSchema(480, BuildFloatStatSchema(480));

            var schema = await UserGameStatsSchema.LoadAsync(this._InstallPath, 480, "italian", CancellationToken.None);

            Assert.NotNull(schema);
            Assert.Equal("Winner", schema.Achievements.Single().Name);
            Assert.Equal("Distance", schema.Stats.Single().DisplayName);
        }
    }
}
