using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using SAM.API;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace SAM.Tests
{
    /// <summary>
    /// SAM's own Steam stack against the real Steam client, on Spacewar (480), Valve's public test app.
    /// </summary>
    /// <remarks>
    /// Opt-in (<see cref="SteamRealFactAttribute"/>): these read and write the account signed in to
    /// Steam. Every write is undone, and the write and its undo are each checked through a fresh
    /// session -- a new pipe and a new stats request -- rather than the session that made them. Each
    /// test prints the values it saw, for the ledger in docs/engineering/STEAM_INTEGRATION.md.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.SteamReal)]
    public class SteamRealTests
    {
        private const uint _Spacewar = 480;
        private const int _ResultOk = 1;

        private readonly ITestOutputHelper _Output;

        public SteamRealTests(ITestOutputHelper output)
        {
            this._Output = output;
        }

        [SteamRealFact]
        public void ConnectsAndReadsTheAccountAndEverySpacewarValue()
        {
            using var session = new Session();

            Assert.True(session.Stats.IsConnected);
            Assert.NotEqual(0UL, session.Stats.ActiveSteamId);
            Assert.Equal(session.Stats.ActiveSteamId, session.Stats.CurrentSteamId);

            var schema = session.LoadSchema();
            Assert.NotEmpty(schema.Achievements);

            foreach (var achievement in schema.Achievements)
            {
                Assert.True(session.Stats.TryGetAchievement(achievement.Id, out var achieved, out var unlockTime), achievement.Id);
                this._Output.WriteLine($"achievement {achievement.Id}: {(achieved ? "unlocked" : "locked")} {unlockTime?.ToString("u", CultureInfo.InvariantCulture)} permission={achievement.Permission}");
            }

            foreach (var stat in schema.Stats)
            {
                this._Output.WriteLine($"stat {stat.Id} ({stat.GetType().Name}): {session.Describe(stat)}");
            }
        }

        /// <summary>
        /// The account id inside <c>UserStatsReceived_t</c>, read where SAM reads it (offset 12, since
        /// Steam packs <c>CSteamID</c> to 1), is the account Steam is signed in to.
        /// </summary>
        [SteamRealFact]
        public void UserStatsReceivedCarriesTheSignedInAccountWhereSamReadsIt()
        {
            using var session = new Session();
            var raw = session.Client.CreateAndRegisterCallback<SAM.API.Callbacks.UserStatsReceived>();
            SAM.API.Types.UserStatsReceived? seen = null;
            raw.OnRun += received =>
            {
                if (received.GameId == _Spacewar)
                {
                    seen = received;
                }
            };

            session.Load();

            Assert.NotNull(seen);
            Assert.Equal(_ResultOk, seen.Value.Result);
            Assert.Equal(session.Stats.ActiveSteamId, seen.Value.SteamIdUser);
        }

        /// <summary>
        /// The badge's account as the badge reads it, from Steam's own SteamFriends017 and SteamUtils005: a
        /// persona name, and a 64 x 64 avatar that belongs to the account the session opened with. Read only.
        /// Prints states and sizes, never the name or the SteamID64.
        /// </summary>
        [SteamRealFact]
        public void TheBadgeShowsTheSignedInAccountsOwnNameAndAvatar()
        {
            using var session = new Session();
            Assert.True(session.Stats.CanReadProfile, "This Steam client does not provide SteamFriends017.");

            using SteamAccountViewModel account = new(session.Stats);
            session.PumpUntil(() =>
            {
                account.Poll();
                return account.State != SteamAccountState.Loading;
            });

            this._Output.WriteLine($"state {account.State}; name present: {string.IsNullOrEmpty(account.PersonaName) == false}; avatar: {account.Avatar?.Width}x{account.Avatar?.Height}, owner is the signed-in account: {account.Avatar?.SteamId == session.Stats.CurrentSteamId}");
            Assert.Equal(SteamAccountState.Ready, account.State);
            Assert.Equal(session.Stats.ActiveSteamId, account.SteamId);
            Assert.False(string.IsNullOrEmpty(account.PersonaName));
            Assert.Equal(session.Stats.CurrentSteamId, account.Avatar.SteamId);
            Assert.Equal(64, account.Avatar.Width);
            Assert.Equal(64, account.Avatar.Height);
        }

        [SteamRealFact]
        public void AnUnlockIsConfirmedByTheVerdictAndUndone()
        {
            string id;
            using (var session = new Session())
            {
                var candidate = session.LoadSchema().Achievements.FirstOrDefault(a =>
                    (a.Permission & 3) == 0 &&
                    session.Stats.TryGetAchievement(a.Id, out var achieved, out _) == true &&
                    achieved == false);
                if (candidate == null)
                {
                    this._Output.WriteLine("Not run: every unprotected Spacewar achievement is already unlocked.");
                    return;
                }

                id = candidate.Id;
                this._Output.WriteLine($"{id}: locked before");
                Assert.True(session.Stats.SetAchievement(id, true));
                var verdict = session.Store();
                this._Output.WriteLine($"{id}: unlock stored, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetAchievement(id, out var achieved, out var unlockTime));
                this._Output.WriteLine($"{id}: fresh read {(achieved ? "unlocked" : "locked")} {unlockTime?.ToString("u", CultureInfo.InvariantCulture)}");
                Assert.True(achieved);

                Assert.True(session.Stats.SetAchievement(id, false));
                var verdict = session.Store();
                this._Output.WriteLine($"{id}: lock stored, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetAchievement(id, out var achieved, out _));
                this._Output.WriteLine($"{id}: fresh read after undo {(achieved ? "unlocked" : "locked")}");
                Assert.False(achieved);
            }
        }

        [SteamRealFact]
        public void AnIntegerStatisticChangeIsConfirmedByTheVerdictAndUndone()
        {
            string id;
            int before;
            using (var session = new Session())
            {
                var candidate = session.LoadSchema().Stats.OfType<IntegerStatDefinition>().FirstOrDefault(s =>
                    s.IncrementOnly == false &&
                    (s.Permission & 2) == 0 &&
                    s.SetByTrustedGameServer == false &&
                    session.Stats.TryGetIntegerStat(s.Id, out var value) == true &&
                    value < s.MaxValue);
                if (candidate == null)
                {
                    this._Output.WriteLine("Not run: Spacewar has no integer statistic SAM may change.");
                    return;
                }

                id = candidate.Id;
                Assert.True(session.Stats.TryGetIntegerStat(id, out before));
                this._Output.WriteLine($"{id}: {before} before");
                Assert.True(session.Stats.SetIntegerStat(id, before + 1));
                var verdict = session.Store();
                this._Output.WriteLine($"{id}: set to {before + 1}, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetIntegerStat(id, out var value));
                this._Output.WriteLine($"{id}: fresh read {value}");
                Assert.Equal(before + 1, value);

                Assert.True(session.Stats.SetIntegerStat(id, before));
                var verdict = session.Store();
                this._Output.WriteLine($"{id}: restored to {before}, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetIntegerStat(id, out var value));
                this._Output.WriteLine($"{id}: fresh read after undo {value}");
                Assert.Equal(before, value);
            }
        }

        /// <summary>
        /// What Steam itself does with an increment-only statistic and with a reset, which the fakes
        /// can only assume: an increase is kept, a decrease is refused with a verdict, and Reset all
        /// stats is answered by a verdict of its own. Runs only while every Spacewar statistic is at
        /// 0, because the reset at the end is what puts them back.
        /// </summary>
        [SteamRealFact]
        public void SteamKeepsAnIncreaseRefusesADecreaseAndAnswersAReset()
        {
            const string id = "NumGames";
            using (var session = new Session())
            {
                var stats = session.LoadSchema().Stats;
                var nonZero = stats.Where(s => session.ReadAsDouble(s) != 0d).Select(s => s.Id).ToList();
                if (nonZero.Count > 0)
                {
                    this._Output.WriteLine("Not run: these Spacewar statistics are not 0, so a reset would not restore them: " + string.Join(", ", nonZero));
                    return;
                }

                Assert.True(session.Stats.SetIntegerStat(id, 1));
                var verdict = session.Store();
                this._Output.WriteLine($"{id}: 0 -> 1, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetIntegerStat(id, out var value));
                this._Output.WriteLine($"{id}: fresh read {value}");
                Assert.Equal(1, value);

                var accepted = session.Stats.SetIntegerStat(id, 0);
                this._Output.WriteLine($"{id}: 1 -> 0 accepted locally: {accepted}");
                if (accepted == true)
                {
                    var verdict = session.Store();
                    this._Output.WriteLine($"{id}: decrease stored, verdict {verdict}");
                    Assert.NotEqual(_ResultOk, verdict);
                }
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetIntegerStat(id, out var value));
                this._Output.WriteLine($"{id}: fresh read after the refused decrease {value}");
                Assert.Equal(1, value);

                var verdicts = session.StoredCount;
                Assert.True(session.Stats.ResetAllStats(false));
                var answered = session.TryPumpUntil(() => session.StoredCount > verdicts);
                this._Output.WriteLine($"ResetAllStats(false): its own verdict arrived: {answered}" +
                    (answered ? $", result {session.LastStored}" : ""));
                Assert.True(answered, "Steam sent no verdict for the reset.");
            }

            using (var session = new Session())
            {
                var schema = session.LoadSchema();
                foreach (var stat in schema.Stats)
                {
                    this._Output.WriteLine($"{stat.Id}: fresh read after reset {session.ReadAsDouble(stat)}");
                    Assert.Equal(0d, session.ReadAsDouble(stat));
                }

                foreach (var achievement in schema.Achievements)
                {
                    Assert.True(session.Stats.TryGetAchievement(achievement.Id, out var achieved, out _));
                    Assert.False(achieved, achievement.Id + " was unlocked by a stats-only reset.");
                }
            }
        }

        /// <summary>
        /// How many verdicts each kind of reset is answered with: statistics only or with the
        /// achievements, with something to reset or nothing. The manager sets one verdict aside per
        /// reset so it cannot settle the next store (TheAnswerToAResetCannotSettleTheStoreAfterIt);
        /// a reset answered with none would instead swallow the next store's verdict. Records what
        /// Steam does; the one unlock it makes is reset away and re-read.
        /// </summary>
        [SteamRealFact]
        public void HowManyVerdictsEachKindOfResetIsAnsweredWith()
        {
            string id;
            using (var session = new Session())
            {
                var schema = session.LoadSchema();
                var changed = schema.Stats.Where(s => session.ReadAsDouble(s) != 0d).Select(s => s.Id)
                    .Concat(schema.Achievements
                        .Where(a => session.Stats.TryGetAchievement(a.Id, out var on, out _) == false || on == true)
                        .Select(a => a.Id))
                    .ToList();
                if (changed.Count > 0)
                {
                    this._Output.WriteLine("Not run: Spacewar is not at its defaults: " + string.Join(", ", changed));
                    return;
                }

                this._Output.WriteLine("Fresh read before: every achievement locked, every statistic 0.");
                this._Output.WriteLine("ResetAllStats(false), nothing to reset: " +
                    session.VerdictsAfter(() => session.Stats.ResetAllStats(false)));
                this._Output.WriteLine("ResetAllStats(true), nothing to reset: " +
                    session.VerdictsAfter(() => session.Stats.ResetAllStats(true)));

                id = schema.Achievements.First(a => (a.Permission & 3) == 0).Id;
                Assert.True(session.Stats.SetAchievement(id, true));
                var verdict = session.Store();
                this._Output.WriteLine($"{id}: unlock stored, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetAchievement(id, out var unlocked, out _));
                this._Output.WriteLine($"{id}: fresh read {(unlocked ? "unlocked" : "locked")}");
                Assert.True(unlocked);
                this._Output.WriteLine($"ResetAllStats(true), {id} unlocked: " +
                    session.VerdictsAfter(() => session.Stats.ResetAllStats(true)));
            }

            using (var session = new Session())
            {
                var schema = session.LoadSchema();
                foreach (var achievement in schema.Achievements)
                {
                    Assert.True(session.Stats.TryGetAchievement(achievement.Id, out var on, out _));
                    Assert.False(on, achievement.Id + " is still unlocked after the reset.");
                }

                foreach (var stat in schema.Stats)
                {
                    Assert.Equal(0d, session.ReadAsDouble(stat));
                }

                this._Output.WriteLine("Fresh read after: every achievement locked, every statistic 0.");
            }
        }

        /// <summary>
        /// Whether Steam tells every connection open on a game about a store that one of them made.
        /// The verdict carries only the app id, so if it does, a second window on the same game, or
        /// the game itself, can answer a store the first window is waiting on. Records what Steam
        /// does rather than asserting it either way; the unlock it stores is undone and re-read.
        /// </summary>
        [SteamRealFact]
        public void WhetherAStoreOnOneConnectionIsAnsweredOnAnotherToTheSameGame()
        {
            string id;
            using (var first = new Session())
            using (var second = new Session())
            {
                var candidate = first.LoadSchema().Achievements.FirstOrDefault(a =>
                    (a.Permission & 3) == 0 &&
                    first.Stats.TryGetAchievement(a.Id, out var achieved, out _) == true &&
                    achieved == false);
                if (candidate == null)
                {
                    this._Output.WriteLine("Not run: every unprotected Spacewar achievement is already unlocked.");
                    return;
                }

                id = candidate.Id;
                var heardBefore = second.StoredCount;
                Assert.True(first.Stats.SetAchievement(id, true));
                var verdict = first.Store();
                this._Output.WriteLine($"{id}: unlocked on the first connection, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);

                var heard = second.TryPumpUntil(() => second.StoredCount > heardBefore, TimeSpan.FromSeconds(5));
                this._Output.WriteLine($"second connection was sent that verdict too: {heard}" +
                    (heard ? $", result {second.LastStored}" : ""));

                heardBefore = second.StoredCount;
                Assert.True(first.Stats.SetAchievement(id, false));
                verdict = first.Store();
                this._Output.WriteLine($"{id}: locked again on the first connection, verdict {verdict}");
                Assert.Equal(_ResultOk, verdict);

                heard = second.TryPumpUntil(() => second.StoredCount > heardBefore, TimeSpan.FromSeconds(5));
                this._Output.WriteLine($"second connection was sent the undo's verdict too: {heard}");
            }

            using (var session = new Session())
            {
                Assert.True(session.Stats.TryGetAchievement(id, out var achieved, out _));
                this._Output.WriteLine($"{id}: fresh read after undo {(achieved ? "unlocked" : "locked")}");
                Assert.False(achieved);
            }
        }

        /// <summary>
        /// Whether two connections on one game share Steam's local copy of its values, which
        /// decides what a borrowed verdict means: with one shared copy, any store commits every
        /// value set before it, whichever connection set it. Nothing is stored: the change is put
        /// back before either connection closes.
        /// </summary>
        [SteamRealFact]
        public void WhetherAnUnstoredChangeOnOneConnectionIsSeenOnAnother()
        {
            using var first = new Session();
            using var second = new Session();
            var candidate = first.LoadSchema().Achievements.FirstOrDefault(a =>
                (a.Permission & 3) == 0 &&
                first.Stats.TryGetAchievement(a.Id, out var achieved, out _) == true &&
                achieved == false);
            if (candidate == null)
            {
                this._Output.WriteLine("Not run: every unprotected Spacewar achievement is already unlocked.");
                return;
            }

            var id = candidate.Id;
            Assert.True(first.Stats.SetAchievement(id, true));
            try
            {
                Assert.True(second.Stats.TryGetAchievement(id, out var seen, out _));
                this._Output.WriteLine($"{id}: set unlocked on the first connection, not stored; the second reads it as {(seen ? "unlocked: one shared copy" : "locked: separate copies")}");
            }
            finally
            {
                Assert.True(first.Stats.SetAchievement(id, false));
            }

            Assert.True(first.Stats.TryGetAchievement(id, out var after, out _));
            this._Output.WriteLine($"{id}: put back, first connection reads {(after ? "unlocked" : "locked")}");
            Assert.False(after);
        }

        /// <summary>One connection to Steam for Spacewar, with its stats requested and loaded.</summary>
        private sealed class Session : IDisposable
        {
            private static readonly TimeSpan _Timeout = TimeSpan.FromSeconds(30);

            private readonly List<int> _Received = new();
            private readonly List<int> _Stored = new();

            public Session()
            {
                this.Client = new Client();
                this.Client.Initialize(_Spacewar);
                this.Stats = new SteamStatsService(this.Client, _Spacewar);
                this.Stats.UserStatsReceived += this._Received.Add;
                this.Stats.UserStatsStored += this._Stored.Add;
                this.Load();
            }

            public Client Client { get; }

            public SteamStatsService Stats { get; }

            /// <summary>Asks Steam for the account's stats and waits for its answer.</summary>
            public void Load()
            {
                var before = this._Received.Count;
                Assert.True(this.Stats.RequestUserStats(), "Steam refused the stats request.");
                this.PumpUntil(() => this._Received.Count > before);
                Assert.Equal(_ResultOk, this._Received[^1]);
            }

            /// <summary>Stores, and returns Steam's verdict on the store.</summary>
            public int Store()
            {
                var before = this._Stored.Count;
                Assert.True(this.Stats.StoreStats(), "Steam refused the store request.");
                this.PumpUntil(() => this._Stored.Count > before);
                return this._Stored[^1];
            }

            public int StoredCount => this._Stored.Count;

            /// <summary>
            /// Runs <paramref name="call"/> and describes every verdict that arrives in the ten
            /// seconds after it: long enough for a second one, if Steam sends two.
            /// </summary>
            public string VerdictsAfter(Func<bool> call)
            {
                var before = this._Stored.Count;
                Assert.True(call(), "Steam refused the call.");
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed < TimeSpan.FromSeconds(10))
                {
                    this.Stats.RunCallbacks();
                    Thread.Sleep(50);
                }

                var verdicts = this._Stored.Skip(before).ToList();
                return verdicts.Count == 0
                    ? "no verdict"
                    : $"{verdicts.Count} verdict(s), result(s) {string.Join(", ", verdicts)}";
            }

            public int LastStored => this._Stored[^1];

            /// <summary>Like <see cref="PumpUntil"/>, but reports a timeout instead of throwing.</summary>
            public bool TryPumpUntil(Func<bool> done, TimeSpan? timeout = null)
            {
                try
                {
                    this.PumpUntil(done, timeout ?? _Timeout);
                    return true;
                }
                catch (TimeoutException)
                {
                    return false;
                }
            }

            public double ReadAsDouble(StatDefinition stat) => stat switch
            {
                IntegerStatDefinition => this.Stats.TryGetIntegerStat(stat.Id, out var i) == true ? i : double.NaN,
                FloatStatDefinition => this.Stats.TryGetFloatStat(stat.Id, out var f) == true ? f : double.NaN,
                _ => double.NaN,
            };

            public UserGameStatsSchema LoadSchema()
            {
                var schema = UserGameStatsSchema
                    .LoadAsync(this.Stats.InstallPath, _Spacewar, this.Stats.CurrentLanguage, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
                Assert.NotNull(schema);
                return schema;
            }

            public string Describe(StatDefinition stat)
            {
                switch (stat)
                {
                    case IntegerStatDefinition integer:
                        return this.Stats.TryGetIntegerStat(integer.Id, out var i) == true
                            ? string.Create(CultureInfo.InvariantCulture, $"{i} (min {integer.MinValue}, max {integer.MaxValue}, incrementOnly {integer.IncrementOnly}, permission {integer.Permission})")
                            : "unreadable";
                    case FloatStatDefinition single:
                        return this.Stats.TryGetFloatStat(single.Id, out var f) == true
                            ? string.Create(CultureInfo.InvariantCulture, $"{f} (incrementOnly {single.IncrementOnly}, permission {single.Permission})")
                            : "unreadable";
                    default:
                        return "unknown type";
                }
            }

            public void PumpUntil(Func<bool> done) => this.PumpUntil(done, _Timeout);

            private void PumpUntil(Func<bool> done, TimeSpan timeout)
            {
                var clock = Stopwatch.StartNew();
                while (done() == false)
                {
                    if (clock.Elapsed > timeout)
                    {
                        throw new TimeoutException("Steam did not answer within " + timeout.TotalSeconds + " s.");
                    }

                    this.Stats.RunCallbacks();
                    Thread.Sleep(50);
                }
            }

            public void Dispose()
            {
                this.Stats.Dispose();
                this.Client.Dispose();
            }
        }
    }
}
