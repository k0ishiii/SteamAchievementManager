using System;
using System.Collections.Generic;
using System.Linq;
using SAM.Core.Snapshots;
using Xunit;

namespace SAM.Tests
{
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class GameSnapshotSerializerTests
    {
        private static GameSnapshot Sample() => new()
        {
            AppId = 480,
            Timestamp = new DateTime(2026, 8, 28, 12, 30, 0, DateTimeKind.Utc),
            Achievements = new List<AchievementSnapshotEntry>
            {
                new() { Id = "ACH_WIN", IsAchieved = true, UnlockTime = new DateTime(2026, 8, 1, 9, 15, 0, DateTimeKind.Utc) },
                new() { Id = "ACH_SECRET", IsAchieved = false, UnlockTime = null },
            },
            Statistics = new List<StatisticSnapshotEntry>
            {
                new() { Id = "kills", Value = 42 },
                new() { Id = "distance", Value = 1234.5 },
            },
        };

        [Fact]
        public void JsonRoundTripsAllFields()
        {
            var original = Sample();

            var json = GameSnapshotSerializer.ToJson(original);
            var restored = GameSnapshotSerializer.FromJson(json);

            Assert.Equal(original.AppId, restored.AppId);
            Assert.Equal(original.Timestamp, restored.Timestamp);

            Assert.Equal(2, restored.Achievements.Count);
            Assert.Equal("ACH_WIN", restored.Achievements[0].Id);
            Assert.True(restored.Achievements[0].IsAchieved);
            Assert.Equal(original.Achievements[0].UnlockTime, restored.Achievements[0].UnlockTime);
            Assert.Equal("ACH_SECRET", restored.Achievements[1].Id);
            Assert.False(restored.Achievements[1].IsAchieved);
            Assert.Null(restored.Achievements[1].UnlockTime);

            Assert.Equal(2, restored.Statistics.Count);
            Assert.Equal("kills", restored.Statistics[0].Id);
            Assert.Equal(42, restored.Statistics[0].Value);
            Assert.Equal("distance", restored.Statistics[1].Id);
            Assert.Equal(1234.5, restored.Statistics[1].Value);
        }

        [Fact]
        public void CsvRoundTripsAllFields()
        {
            var original = Sample();

            var csv = GameSnapshotSerializer.ToCsv(original);
            var restored = GameSnapshotSerializer.FromCsv(csv);

            Assert.Equal(original.AppId, restored.AppId);
            Assert.Equal(original.Timestamp, restored.Timestamp);

            Assert.Equal(2, restored.Achievements.Count);
            Assert.Equal("ACH_WIN", restored.Achievements[0].Id);
            Assert.True(restored.Achievements[0].IsAchieved);
            Assert.Equal(original.Achievements[0].UnlockTime, restored.Achievements[0].UnlockTime);
            Assert.Equal("ACH_SECRET", restored.Achievements[1].Id);
            Assert.False(restored.Achievements[1].IsAchieved);
            Assert.Null(restored.Achievements[1].UnlockTime);

            Assert.Equal(2, restored.Statistics.Count);
            Assert.Equal("kills", restored.Statistics[0].Id);
            Assert.Equal(42, restored.Statistics[0].Value);
            Assert.Equal("distance", restored.Statistics[1].Id);
            Assert.Equal(1234.5, restored.Statistics[1].Value);
        }

        [Fact]
        public void CsvRoundTripsAnIdThatNeedsQuotingAndEscaping()
        {
            var original = new GameSnapshot
            {
                AppId = 480,
                Timestamp = DateTime.UtcNow,
                Achievements = new List<AchievementSnapshotEntry>
                {
                    new() { Id = "ACH_\"WEIRD\", ID", IsAchieved = true },
                },
                Statistics = new List<StatisticSnapshotEntry>(),
            };

            var csv = GameSnapshotSerializer.ToCsv(original);
            var restored = GameSnapshotSerializer.FromCsv(csv);

            Assert.Single(restored.Achievements);
            Assert.Equal("ACH_\"WEIRD\", ID", restored.Achievements[0].Id);
        }

        [Fact]
        public void CsvIgnoresATrailingBlankLine()
        {
            var csv = GameSnapshotSerializer.ToCsv(Sample()) + "\r\n\r\n";

            var restored = GameSnapshotSerializer.FromCsv(csv);

            Assert.Equal(2, restored.Achievements.Count);
            Assert.Equal(2, restored.Statistics.Count);
        }

        [Fact]
        public void EmptySnapshotRoundTripsAsEmptyListsRatherThanNull()
        {
            var empty = new GameSnapshot { AppId = 10, Timestamp = DateTime.UtcNow };

            var fromJson = GameSnapshotSerializer.FromJson(GameSnapshotSerializer.ToJson(empty));
            var fromCsv = GameSnapshotSerializer.FromCsv(GameSnapshotSerializer.ToCsv(empty));

            Assert.NotNull(fromJson.Achievements);
            Assert.Empty(fromJson.Achievements);
            Assert.NotNull(fromJson.Statistics);
            Assert.Empty(fromJson.Statistics);

            Assert.NotNull(fromCsv.Achievements);
            Assert.Empty(fromCsv.Achievements);
            Assert.NotNull(fromCsv.Statistics);
            Assert.Empty(fromCsv.Statistics);
        }

        [Fact]
        public void FromJsonRejectsContentThatIsNotASnapshot()
        {
            Assert.ThrowsAny<Exception>(() => GameSnapshotSerializer.FromJson("null"));
            Assert.ThrowsAny<Exception>(() => GameSnapshotSerializer.FromJson("not json at all"));
        }

        [Theory]
        [InlineData("backup.json", SnapshotFileFormat.Json)]
        [InlineData("backup.csv", SnapshotFileFormat.Csv)]
        [InlineData("backup.CSV", SnapshotFileFormat.Csv)]
        [InlineData("backup.txt", SnapshotFileFormat.Json)]
        [InlineData("backup", SnapshotFileFormat.Json)]
        public void DetectFormatGoesByFileExtension(string path, SnapshotFileFormat expected)
        {
            Assert.Equal(expected, GameSnapshotSerializer.DetectFormat(path));
        }

        private static GameSnapshot WithIds(params string[] ids) => new()
        {
            AppId = 480,
            Timestamp = new DateTime(2026, 9, 25, 10, 0, 0, DateTimeKind.Utc),
            Achievements = ids.Select(id => new AchievementSnapshotEntry { Id = id, IsAchieved = true }).ToList(),
            Statistics = ids.Select(id => new StatisticSnapshotEntry { Id = id, Value = -3 }).ToList(),
        };

        /// <summary>
        /// Ids come from the game's schema, which is untrusted input. Written into a CSV as they
        /// are, one shaped like a formula runs the moment the file is opened in a spreadsheet
        /// (CWE-1236). A leading apostrophe makes a spreadsheet treat the cell as text.
        /// </summary>
        [Theory]
        [InlineData("=HYPERLINK(\"http://example.invalid\",\"x\")")]
        [InlineData("+1+1")]
        [InlineData("-2+3")]
        [InlineData("@SUM(A1)")]
        [InlineData("\tTAB")]
        public void AnIdShapedLikeAFormulaIsNeutralisedInTheCsv(string id)
        {
            var csv = GameSnapshotSerializer.ToCsv(WithIds(id));

            foreach (var line in csv.Split("\r\n").Where(l => l.StartsWith("Achievement,") || l.StartsWith("Statistic,")))
            {
                var idField = line.Split(',')[1].TrimStart('"');
                Assert.StartsWith("'", idField);
            }
        }

        [Theory]
        [InlineData("=cmd|' /C calc'!A0")]
        [InlineData("'already quoted")]
        [InlineData("''")]
        [InlineData("'")]
        [InlineData("-")]
        [InlineData("ACH_ORDINARY")]
        [InlineData("has, comma and \"quotes\"")]
        public void EveryIdRoundTripsThroughTheCsvExactly(string id)
        {
            var restored = GameSnapshotSerializer.FromCsv(GameSnapshotSerializer.ToCsv(WithIds(id)));

            Assert.Equal(id, Assert.Single(restored.Achievements).Id);
            Assert.Equal(id, Assert.Single(restored.Statistics).Id);
            Assert.Equal(-3, restored.Statistics[0].Value);
        }

        [Fact]
        public void AnOrdinaryIdIsWrittenUnchanged()
        {
            var csv = GameSnapshotSerializer.ToCsv(WithIds("ACH_WIN_ONE_GAME"));

            Assert.Contains("\r\nAchievement,ACH_WIN_ONE_GAME,True,", csv);
        }

        /// <summary>
        /// A damaged state used to read as false -- which stages a lock -- and a damaged value
        /// as 0, which stages a reset, both from a file the user believed was their backup.
        /// </summary>
        [Theory]
        [InlineData("Achievement,ACH_WIN,maybe,,,,")]
        [InlineData("Achievement,ACH_WIN,,,,,")]
        [InlineData("Statistic,kills,,,lots,,")]
        [InlineData("Statistic,kills,,,,,")]
        [InlineData("Statistic,kills,,,1;5,,")]
        public void AnUnreadableRowRefusesTheWholeFileRatherThanStagingADefault(string row)
        {
            var csv = "RecordType,Id,IsAchieved,UnlockTime,Value,AppId,Timestamp\r\n" +
                      "Meta,,,,,480,2026-09-25T10:00:00.0000000Z\r\n" +
                      row + "\r\n";

            var error = Assert.Throws<FormatException>(() => GameSnapshotSerializer.FromCsv(csv));
            Assert.Contains("Row 3", error.Message);
        }

        [Fact]
        public void ACsvWithoutTheHeaderRowIsRefused()
        {
            var csv = "Meta,,,,,480,2026-09-25T10:00:00.0000000Z\r\nAchievement,ACH_WIN,True,,,,\r\n";

            Assert.Throws<FormatException>(() => GameSnapshotSerializer.FromCsv(csv));
        }

        [Fact]
        public void ACsvThatNeverSaysWhichGameItIsForIsRefused()
        {
            var csv = "RecordType,Id,IsAchieved,UnlockTime,Value,AppId,Timestamp\r\nAchievement,ACH_WIN,True,,,,\r\n";

            Assert.Throws<FormatException>(() => GameSnapshotSerializer.FromCsv(csv));
        }

        [Theory]
        [InlineData("")]
        [InlineData("-1")]
        [InlineData("four-eighty")]
        [InlineData("99999999999")]
        public void AMetaRowWithAnUnreadableAppIdIsRefused(string appId)
        {
            var csv = "RecordType,Id,IsAchieved,UnlockTime,Value,AppId,Timestamp\r\n" +
                      $"Meta,,,,,{appId},2026-09-25T10:00:00.0000000Z\r\n";

            Assert.Throws<FormatException>(() => GameSnapshotSerializer.FromCsv(csv));
        }

        /// <summary>
        /// What a spreadsheet does to a file it re-saves: upper-cases the booleans and rewrites
        /// the timestamps in its own format. Nothing is staged from a timestamp, so those stay
        /// lenient; the booleans still read exactly.
        /// </summary>
        [Fact]
        public void AFileReSavedByASpreadsheetStillImports()
        {
            var csv = "RecordType,Id,IsAchieved,UnlockTime,Value,AppId,Timestamp\r\n" +
                      "Meta,,,,,480,25/09/2026 10:00\r\n" +
                      "Achievement,ACH_WIN,TRUE,01/08/2026 09:15,,,\r\n" +
                      "Achievement,ACH_LOSE,FALSE,,,,\r\n" +
                      "Statistic,kills,,,42,,\r\n";

            var snapshot = GameSnapshotSerializer.FromCsv(csv);

            Assert.Equal(480u, snapshot.AppId);
            Assert.True(snapshot.Achievements[0].IsAchieved);
            Assert.False(snapshot.Achievements[1].IsAchieved);
            Assert.Equal(42, snapshot.Statistics[0].Value);
        }

        [Fact]
        public void AnUnrecognisedRecordTypeIsStillSkipped()
        {
            var csv = "RecordType,Id,IsAchieved,UnlockTime,Value,AppId,Timestamp\r\n" +
                      "Meta,,,,,480,2026-09-25T10:00:00.0000000Z\r\n" +
                      "Leaderboard,top,,,,,\r\n" +
                      "Achievement,ACH_WIN,True,,,,\r\n";

            var snapshot = GameSnapshotSerializer.FromCsv(csv);

            Assert.Single(snapshot.Achievements);
        }

        /// <summary>
        /// JSON has no literal for NaN or an infinity, so a game holding one in a float statistic
        /// made every JSON export of it fail outright.
        /// </summary>
        [Fact]
        public void NonFiniteStatisticValuesRoundTripThroughBothFormats()
        {
            var snapshot = new GameSnapshot
            {
                AppId = 480,
                Timestamp = DateTime.UtcNow,
                Statistics = new List<StatisticSnapshotEntry>
                {
                    new() { Id = "nan", Value = double.NaN },
                    new() { Id = "up", Value = double.PositiveInfinity },
                    new() { Id = "down", Value = double.NegativeInfinity },
                },
            };

            var fromJson = GameSnapshotSerializer.FromJson(GameSnapshotSerializer.ToJson(snapshot));
            var fromCsv = GameSnapshotSerializer.FromCsv(GameSnapshotSerializer.ToCsv(snapshot));

            foreach (var restored in new[] { fromJson, fromCsv })
            {
                Assert.True(double.IsNaN(restored.Statistics[0].Value));
                Assert.Equal(double.PositiveInfinity, restored.Statistics[1].Value);
                Assert.Equal(double.NegativeInfinity, restored.Statistics[2].Value);
            }
        }

        /// <summary>
        /// The JSON equivalent of the CSV rows above: a property that decides what gets staged
        /// must be present, not silently read as its default.
        /// </summary>
        [Theory]
        [InlineData("{\"AppId\":480,\"Achievements\":[{\"Id\":\"ACH_WIN\"}],\"Statistics\":[]}")]
        [InlineData("{\"AppId\":480,\"Achievements\":[{\"IsAchieved\":true}],\"Statistics\":[]}")]
        [InlineData("{\"AppId\":480,\"Achievements\":[],\"Statistics\":[{\"Id\":\"kills\"}]}")]
        [InlineData("{\"Achievements\":[],\"Statistics\":[]}")]
        public void AJsonSnapshotMissingAStagingPropertyIsRefused(string json)
        {
            Assert.ThrowsAny<System.Text.Json.JsonException>(() => GameSnapshotSerializer.FromJson(json));
        }

        [Fact]
        public void AJsonSnapshotWithOnlyTheOptionalPropertiesMissingStillImports()
        {
            var snapshot = GameSnapshotSerializer.FromJson(
                "{\"AppId\":480,\"Achievements\":[{\"Id\":\"ACH_WIN\",\"IsAchieved\":true}]}");

            Assert.Equal(480u, snapshot.AppId);
            Assert.Null(snapshot.Achievements[0].UnlockTime);
            Assert.NotNull(snapshot.Statistics);
            Assert.Empty(snapshot.Statistics);
        }
    }
}
