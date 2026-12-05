using System.Collections.Generic;
using System.Globalization;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class StatViewModelTests
    {
        [Fact]
        public void IntegerStatStartsUnmodifiedWithFormattedText()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
            };
            IntegerStatViewModel kills = new(definition, 42);

            Assert.False(kills.IsModified);
            Assert.False(kills.HasError);
            Assert.Equal("42", kills.ValueText);
            Assert.Equal("Integer", kills.TypeName);
        }

        [Fact]
        public void IntegerStatValidatesRangeAndNumericFormat()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
            };
            IntegerStatViewModel kills = new(definition, 42);

            kills.ValueText = "99";
            Assert.True(kills.IsModified);
            Assert.False(kills.HasError);
            Assert.Equal(99, kills.Value);

            kills.ValueText = "not a number";
            Assert.True(kills.HasError);

            kills.ValueText = "5000";
            Assert.True(kills.HasError);

            kills.ValueText = "42";
            Assert.False(kills.IsModified);
            Assert.False(kills.HasError);
        }

        [Fact]
        public void IncrementOnlyIntegerStatRejectsADecrease()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "distance",
                DisplayName = "Distance",
                MinValue = 0,
                MaxValue = int.MaxValue,
                IncrementOnly = true,
            };
            IntegerStatViewModel distance = new(definition, 100);

            distance.ValueText = "50";
            Assert.True(distance.HasError);

            distance.ValueText = "150";
            Assert.False(distance.HasError);
            Assert.True(distance.IsModified);
            Assert.Equal("increment only", distance.Extra);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        public void IsProtectedChecksOnlyTheSecondPermissionBit(int permission, bool expected)
        {
            IntegerStatDefinition definition = new()
            {
                Id = "score",
                DisplayName = "Score",
                MinValue = 0,
                MaxValue = 100,
                Permission = permission,
            };
            IntegerStatViewModel score = new(definition, 10);
            Assert.Equal(expected, score.IsProtected);
        }

        [Fact]
        public void ProtectedIntegerStatRefusesToBeModified()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "score",
                DisplayName = "Score",
                MinValue = 0,
                MaxValue = 100,
                Permission = 2,
            };
            IntegerStatViewModel score = new(definition, 10);

            score.ValueText = "50";

            Assert.False(score.IsModified);
            Assert.True(score.HasError);
            Assert.Equal("protected", score.Extra);
        }

        [Fact]
        public void FloatStatValidatesRangeAndType()
        {
            FloatStatDefinition definition = new()
            {
                Id = "accuracy",
                DisplayName = "Accuracy",
                MinValue = 0f,
                MaxValue = 1f,
            };
            FloatStatViewModel accuracy = new(definition, 0.25f);

            Assert.Equal("Float", accuracy.TypeName);

            accuracy.ValueText = (0.75f).ToString(CultureInfo.CurrentCulture);
            Assert.True(accuracy.IsModified);
            Assert.False(accuracy.HasError);
            Assert.Equal(0.75f, accuracy.Value, 4);

            accuracy.ValueText = (2.5f).ToString(CultureInfo.CurrentCulture);
            Assert.True(accuracy.HasError);
        }

        [Fact]
        public void MatchesSearchesDisplayNameAndId()
        {
            IntegerStatDefinition definition = new() { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 1000 };
            IntegerStatViewModel kills = new(definition, 42);

            Assert.True(kills.Matches("kill"));
            Assert.True(kills.Matches("kills"));
            Assert.False(kills.Matches("elephant"));
        }

        [Fact]
        public void StoreWritesThePendingValueThroughTheService()
        {
            IntegerStatDefinition definition = new() { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 1000 };
            IntegerStatViewModel kills = new(definition, 42) { ValueText = "99" };

            FakeStats stats = new();
            Assert.True(kills.Store(stats));
            Assert.Contains("kills", stats.StoredStats);

            kills.AcceptStored();
            Assert.False(kills.IsModified);
        }

        // ==================== max change (F-07) ====================
        //
        // Steam's schema documents Max Change as "a limit on the amount that the stat's value
        // can change from one SetStat call to the next", and a store whose values break a
        // constraint comes back rejected. These fix the boundary in both directions, and fix
        // that an unset limit is not a limit of zero.

        private static IntegerStatViewModel BuildCappedInteger(int value, int maxChange, bool incrementOnly = false)
        {
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
                MaxChange = maxChange,
                IncrementOnly = incrementOnly,
            };
            return new IntegerStatViewModel(definition, value);
        }

        [Theory]
        [InlineData("110", false)] // exactly the limit
        [InlineData("111", true)]  // one past it
        [InlineData("105", false)] // comfortably inside
        [InlineData("100", false)] // no change at all
        [InlineData("90", false)]  // the limit, downwards
        [InlineData("89", true)]   // one past it, downwards
        public void IntegerMaxChangeIsAnAbsoluteLimitOnTheDistanceFromTheStoredValue(string typed, bool expectedError)
        {
            var kills = BuildCappedInteger(value: 100, maxChange: 10);

            kills.ValueText = typed;

            Assert.Equal(expectedError, kills.HasError);
        }

        [Fact]
        public void AnUnsetMaxChangeImposesNoLimitAtAll()
        {
            // The schema parser defaults maxchange to 0. Reading that as "may not change" would
            // freeze every stat in every game that does not declare one.
            var kills = BuildCappedInteger(value: 100, maxChange: 0);

            kills.ValueText = "999";

            Assert.False(kills.HasError);
            Assert.True(kills.IsModified);
            Assert.Equal(999, kills.Value);
        }

        [Fact]
        public void MaxChangeIsMeasuredAgainstTheStoredValueNotThePreviousEdit()
        {
            // Two edits in a row, each within the limit of the last, but the second is beyond
            // the limit from what Steam actually holds -- which is the baseline Steam compares
            // against, since nothing has been stored in between.
            var kills = BuildCappedInteger(value: 100, maxChange: 10);

            kills.ValueText = "109";
            Assert.False(kills.HasError);

            kills.ValueText = "118";
            Assert.True(kills.HasError);
        }

        [Fact]
        public void IncrementOnlyAndMaxChangeAreBothEnforced()
        {
            var distance = BuildCappedInteger(value: 100, maxChange: 10, incrementOnly: true);

            // Refused by increment-only, even though it is within the change limit.
            distance.ValueText = "95";
            Assert.True(distance.HasError);

            // Refused by the change limit, even though it is an increase.
            distance.ValueText = "150";
            Assert.True(distance.HasError);

            // Satisfies both.
            distance.ValueText = "108";
            Assert.False(distance.HasError);
            Assert.True(distance.IsModified);
        }

        [Fact]
        public void RangeStillAppliesWhenAChangeIsWithinTheMaxChange()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "score",
                DisplayName = "Score",
                MinValue = 0,
                MaxValue = 100,
                MaxChange = 50,
            };
            IntegerStatViewModel score = new(definition, 95);

            // Ten past the maximum, but only ten away from the stored value: the range is what
            // rejects it, and the two rules do not shadow one another.
            score.ValueText = "110";

            Assert.True(score.HasError);
        }

        [Theory]
        [InlineData(0.75f, false)] // exactly the limit: 0.25 -> 0.75 is a change of 0.50
        [InlineData(0.80f, true)]  // past it
        [InlineData(0.50f, false)] // inside
        public void FloatMaxChangeUsesTheSameAbsoluteLimit(float typed, bool expectedError)
        {
            FloatStatDefinition definition = new()
            {
                Id = "accuracy",
                DisplayName = "Accuracy",
                MinValue = 0f,
                MaxValue = 1f,
                MaxChange = 0.5f,
            };
            FloatStatViewModel accuracy = new(definition, 0.25f);

            accuracy.ValueText = typed.ToString(CultureInfo.CurrentCulture);

            Assert.Equal(expectedError, accuracy.HasError);
        }

        [Fact]
        public void AnUnsetFloatMaxChangeImposesNoLimit()
        {
            FloatStatDefinition definition = new()
            {
                Id = "accuracy",
                DisplayName = "Accuracy",
                MinValue = 0f,
                MaxValue = 1f,
            };
            FloatStatViewModel accuracy = new(definition, 0.25f);

            accuracy.ValueText = (0.99f).ToString(CultureInfo.CurrentCulture);

            Assert.False(accuracy.HasError);
            Assert.True(accuracy.IsModified);
        }

        // ==================== set by trusted game server (F-07) ====================
        //
        // Steam is explicit that stats settable by game servers cannot be set by clients, so
        // offering an edit only produces a write Steam is certain to refuse.

        [Fact]
        public void AnIntegerStatSetByATrustedGameServerIsReadOnly()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "server_kills",
                DisplayName = "Server Kills",
                MinValue = 0,
                MaxValue = 1000,
                Permission = 0,
                SetByTrustedGameServer = true,
            };
            IntegerStatViewModel kills = new(definition, 10);

            Assert.True(kills.IsSetByTrustedGameServer);
            Assert.True(kills.IsProtected);
            Assert.Equal("set by game server", kills.Extra);

            kills.ValueText = "50";

            Assert.False(kills.IsModified);
            Assert.True(kills.HasError);
            Assert.Contains("servers", kills.ValidationError);
            Assert.Equal(10, kills.Value);
        }

        [Fact]
        public void AFloatStatSetByATrustedGameServerIsReadOnly()
        {
            FloatStatDefinition definition = new()
            {
                Id = "server_ratio",
                DisplayName = "Server Ratio",
                MinValue = 0f,
                MaxValue = 10f,
                Permission = 0,
                SetByTrustedGameServer = true,
            };
            FloatStatViewModel ratio = new(definition, 1.5f);

            Assert.True(ratio.IsProtected);

            ratio.ValueText = (5.0f).ToString(CultureInfo.CurrentCulture);

            Assert.False(ratio.IsModified);
            Assert.True(ratio.HasError);
        }

        [Fact]
        public void AnOrdinaryStatIsUnaffectedByTheTrustedServerRule()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
                SetByTrustedGameServer = false,
            };
            IntegerStatViewModel kills = new(definition, 10);

            Assert.False(kills.IsSetByTrustedGameServer);
            Assert.False(kills.IsProtected);
            Assert.Equal("", kills.Extra);

            kills.ValueText = "50";

            Assert.True(kills.IsModified);
            Assert.False(kills.HasError);
        }

        [Fact]
        public void APermissionProtectedStatKeepsItsOwnWording()
        {
            // The trusted-server rule reuses the read-only concept; it must not relabel the
            // stats that were already protected by their permission bits.
            IntegerStatDefinition definition = new()
            {
                Id = "score",
                DisplayName = "Score",
                MinValue = 0,
                MaxValue = 100,
                Permission = 2,
            };
            IntegerStatViewModel score = new(definition, 10);

            score.ValueText = "50";

            Assert.Equal("protected", score.Extra);
            Assert.Contains("protected", score.ValidationError);
        }

        [Fact]
        public void TheStoredValueTextTracksWhatSteamConfirmedRatherThanWhatWasTyped()
        {
            // The row shows this beside the editor while an edit is staged, so it has to keep
            // reading as the value being changed *from* no matter what has been typed since.
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
            };
            IntegerStatViewModel kills = new(definition, 42);

            Assert.Equal("42", kills.StoredValueText);

            kills.ValueText = "99";
            Assert.Equal("42", kills.StoredValueText);

            Assert.True(kills.Store(new FakeStats()));
            Assert.Equal("42", kills.StoredValueText);

            kills.AcceptStored();
            Assert.Equal("99", kills.StoredValueText);
        }

        [Fact]
        public void AcceptingAnEditRaisesTheStoredValueSoTheRowStopsShowingAStaleOne()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
            };
            IntegerStatViewModel kills = new(definition, 42);

            List<string> raised = new();
            kills.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            kills.ValueText = "99";
            kills.Store(new FakeStats());
            kills.AcceptStored();

            Assert.Contains(nameof(kills.StoredValueText), raised);
        }

        [Fact]
        public void AStatWithNoDeclaredRulesHasNoConstraintSummaryAtAll()
        {
            // Null, not an empty string: the editor binds its tooltip straight to this, and WPF
            // shows an empty tooltip for "" while showing none at all for null. A stat the game
            // placed no limits on should describe itself in terms of the game's rules, not the
            // bounds of the underlying numeric type.
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = int.MinValue,
                MaxValue = int.MaxValue,
            };
            IntegerStatViewModel kills = new(definition, 42);

            Assert.Null(kills.ConstraintSummary);
        }

        [Fact]
        public void AFloatStatWithNoDeclaredRulesHasNoConstraintSummaryEither()
        {
            FloatStatDefinition definition = new()
            {
                Id = "accuracy",
                DisplayName = "Accuracy",
                MinValue = float.MinValue,
                MaxValue = float.MaxValue,
            };
            FloatStatViewModel accuracy = new(definition, 0.5f);

            Assert.Null(accuracy.ConstraintSummary);
        }

        [Fact]
        public void TheConstraintSummaryNamesEveryRuleTheGameActuallyDeclared()
        {
            IntegerStatDefinition definition = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = 1000,
                MaxChange = 50,
                IncrementOnly = true,
            };
            IntegerStatViewModel kills = new(definition, 42);

            var summary = kills.ConstraintSummary;

            Assert.Contains("Between 0 and 1000", summary);
            Assert.Contains("Can only increase", summary);
            Assert.Contains("50", summary);
        }

        [Fact]
        public void AHalfBoundedStatIsDescribedByTheBoundItActuallyHas()
        {
            IntegerStatDefinition lowerOnly = new()
            {
                Id = "kills",
                DisplayName = "Kills",
                MinValue = 0,
                MaxValue = int.MaxValue,
            };
            IntegerStatDefinition upperOnly = new()
            {
                Id = "deaths",
                DisplayName = "Deaths",
                MinValue = int.MinValue,
                MaxValue = 99,
            };

            var lower = new IntegerStatViewModel(lowerOnly, 5).ConstraintSummary;
            var upper = new IntegerStatViewModel(upperOnly, 5).ConstraintSummary;

            Assert.Equal("At least 0", lower);
            Assert.Equal("At most 99", upper);
        }

        [Fact]
        public void ATrustedServerStatLeadsItsSummaryWithWhyItCannotBeEdited()
        {
            // The reason the editor is dead has to come first: a user who cannot type into the
            // box needs that explained before the rules the box would have been checked against.
            IntegerStatDefinition definition = new()
            {
                Id = "rank",
                DisplayName = "Rank",
                MinValue = 0,
                MaxValue = 100,
                SetByTrustedGameServer = true,
            };
            IntegerStatViewModel rank = new(definition, 10);

            Assert.StartsWith("Only the game's own servers can set this statistic", rank.ConstraintSummary);
        }

        private static FloatStatViewModel Distance(float value = 1f, float min = float.MinValue, float max = float.MaxValue)
        {
            return new FloatStatViewModel(
                new FloatStatDefinition { Id = "distance", DisplayName = "Distance", MinValue = min, MaxValue = max },
                value);
        }

        /// <summary>
        /// NaN compares false against every bound, so "NaN" -- which float.TryParse accepts --
        /// passed the range, increment-only and max-change checks alike and was staged as a
        /// value to send to Steam.
        /// </summary>
        [Theory]
        [InlineData("NaN")]
        [InlineData("nan")]
        public void AFloatEditorRejectsNaNEvenWithNoDeclaredLimits(string typed)
        {
            var distance = Distance();

            distance.ValueText = typed;

            Assert.True(distance.HasError);
            Assert.Equal("Not a number.", distance.ValidationError);
            Assert.False(distance.IsModified);
            Assert.Equal(1f, distance.Value);
        }

        [Fact]
        public void AFloatEditorRejectsAnInfinityEvenWhenTheSchemaBoundIsItselfInfinite()
        {
            // An infinite bound is what a Float32 schema node holding infinity produces; only
            // the explicit check stands between it and an infinite value. The culture's own
            // symbols are used because that is what the editor parses -- "∞" under ICU's en-US,
            // not "Infinity" -- and 1e39 because it overflows a float to infinity on parse.
            var typedValues = new[]
            {
                float.PositiveInfinity.ToString(CultureInfo.CurrentCulture),
                float.NegativeInfinity.ToString(CultureInfo.CurrentCulture),
                1e39.ToString("E0", CultureInfo.CurrentCulture),
            };

            foreach (var typed in typedValues)
            {
                var distance = Distance(min: float.NegativeInfinity, max: float.PositiveInfinity);

                distance.ValueText = typed;

                Assert.True(distance.HasError, $"\"{typed}\" was accepted.");
                Assert.Equal("Must be a finite number.", distance.ValidationError);
            }
        }

        [Fact]
        public void RejectingANonFiniteValueKeepsAnEarlierValidEditStaged()
        {
            var distance = Distance(1f);

            distance.ValueText = "2.5";
            Assert.True(distance.IsModified);

            distance.ValueText = "NaN";

            Assert.True(distance.HasError);
            Assert.True(distance.IsModified);
            Assert.Equal(2.5f, distance.Value);
        }

        /// <summary>
        /// The editor parses in the current culture, so an imported value has to be written in
        /// it too. Formatted invariantly, "1.5" failed to parse on an Italian system and every
        /// fractional value in an imported snapshot came up as an error.
        /// </summary>
        [Theory]
        [InlineData("it-IT")]
        [InlineData("de-DE")]
        [InlineData("fr-FR")]
        [InlineData("en-US")]
        public void AnImportedFloatIsStagedInTheEditorsOwnCulture(string culture)
        {
            using (new CultureScope(culture))
            {
                var distance = Distance(1f);

                distance.StageImportedValue(1234.5);

                Assert.False(distance.HasError, distance.ValidationError);
                Assert.True(distance.IsModified);
                Assert.Equal(1234.5f, distance.Value);
                Assert.Equal(1234.5f.ToString(CultureInfo.CurrentCulture), distance.ValueText);
            }
        }

        [Fact]
        public void AnImportedFloatIsShownAsTheFloatItBecomesNotAsTheLongerDouble()
        {
            using (new CultureScope("en-US"))
            {
                var distance = Distance(1f);

                // 0.1f widened to double is 0.100000001490116...; the editor holds a float, so
                // it should show the float's own shortest text.
                distance.StageImportedValue(0.1f);

                Assert.Equal("0.1", distance.ValueText);
                Assert.Equal(0.1f, distance.Value);
            }
        }

        [Theory]
        [InlineData(42.4, "42")]
        [InlineData(42.6, "43")]
        [InlineData(-7.0, "-7")]
        public void AnImportedIntegerIsRoundedToTheNearestWholeNumber(double imported, string expected)
        {
            using (new CultureScope("it-IT"))
            {
                IntegerStatViewModel kills = new(new IntegerStatDefinition { Id = "kills", MinValue = int.MinValue, MaxValue = int.MaxValue }, 0);

                kills.StageImportedValue(imported);

                Assert.Equal(expected, kills.ValueText);
                Assert.False(kills.HasError);
            }
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(1e30)]
        [InlineData(3e9)]
        public void AnImportedIntegerNoIntCanHoldIsAValidationErrorNotAWrappedNumber(double imported)
        {
            IntegerStatViewModel kills = new(new IntegerStatDefinition { Id = "kills", MinValue = int.MinValue, MaxValue = int.MaxValue }, 5);

            kills.StageImportedValue(imported);

            Assert.True(kills.HasError);
            Assert.Equal(5, kills.Value);
        }

        [Fact]
        public void RestoreStoredWritesTheLastConfirmedValueNotThePendingOne()
        {
            FakeStats steam = new();
            steam.SeedInt("kills", 7);
            steam.SeedFloat("distance", 1.5f);

            IntegerStatViewModel kills = new(new IntegerStatDefinition { Id = "kills", MinValue = 0, MaxValue = 100 }, 7);
            var distance = Distance(1.5f);

            kills.ValueText = "50";
            distance.ValueText = (9.25f).ToString(CultureInfo.CurrentCulture);
            Assert.True(kills.Store(steam));
            Assert.True(distance.Store(steam));
            Assert.Equal(50, steam.IntegerStat("kills"));
            Assert.Equal(9.25f, steam.FloatStat("distance"));

            Assert.True(kills.RestoreStored(steam));
            Assert.True(distance.RestoreStored(steam));

            Assert.Equal(7, steam.IntegerStat("kills"));
            Assert.Equal(1.5f, steam.FloatStat("distance"));

            // Restoring Steam's copy does not discard the edit on screen.
            Assert.True(kills.IsModified);
            Assert.Equal(50, kills.Value);
        }
    }
}
