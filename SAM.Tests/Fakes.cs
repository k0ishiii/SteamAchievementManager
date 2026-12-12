using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Steam;
using SAM.Core.ViewModels;

namespace SAM.Tests
{
    /// <summary>
    /// The signed-in account as both fake services present it: which account the session opened with,
    /// which one Steam reports now, its persona name and avatar, and the callbacks that say they changed.
    /// </summary>
    internal abstract class FakeSteamAccount : ISteamAccountSource
    {
        public const ulong DefaultSteamId = 76561197960287930UL;

        public bool IsConnected { get; private set; } = true;

        public ulong ActiveSteamId { get; set; } = DefaultSteamId;

        /// <summary>Set to simulate Steam having been signed in to another account, or none (0), since.</summary>
        public ulong? SignedInSteamId;

        public int CurrentSteamIdReads;

        public ulong CurrentSteamId
        {
            get
            {
                this.CurrentSteamIdReads++;
                return this.SignedInSteamId ?? this.ActiveSteamId;
            }
        }

        public bool CanReadProfile { get; set; } = true;

        public string PersonaName { get; set; } = "TestUser";

        public int PersonaNameReads;

        /// <summary>Answers every avatar read. By default the account has no avatar.</summary>
        public Func<ulong, AvatarRead> AvatarReader = _ => AvatarRead.WithStatus(AvatarReadStatus.None);

        public int AvatarReads;

        public event Action Disconnected;

        public event Action<ulong, int> PersonaStateChanged;

        public event Action<ulong> AvatarLoaded;

        public string GetPersonaName()
        {
            this.PersonaNameReads++;
            return this.PersonaName;
        }

        public AvatarRead ReadAvatar(ulong steamId)
        {
            this.AvatarReads++;
            return this.AvatarReader(steamId);
        }

        public void SimulateDisconnect()
        {
            this.IsConnected = false;
            this.Disconnected?.Invoke();
        }

        public void RaisePersonaStateChanged(ulong steamId, int flags) => this.PersonaStateChanged?.Invoke(steamId, flags);

        public void RaiseAvatarLoaded(ulong steamId) => this.AvatarLoaded?.Invoke(steamId);

        /// <summary>A 2 x 2 avatar for <paramref name="steamId"/> whose pixels name their position, RGBA.</summary>
        public static AccountAvatar TestAvatar(ulong steamId, byte shade = 10)
        {
            var rgba = new byte[2 * 2 * 4];
            for (var i = 0; i < rgba.Length; i++)
            {
                rgba[i] = (byte)(shade + i);
            }

            return AccountAvatar.FromRgba(steamId, 2, 2, rgba);
        }
    }

    /// <summary>Stands in for a running Steam client's library surface.</summary>
    internal sealed class FakeLibrary : FakeSteamAccount, ISteamLibraryService
    {
        private readonly HashSet<uint> _Owned = new();
        private readonly Dictionary<uint, string> _Names = new();
        private readonly Dictionary<uint, string> _Capsules = new();

        public int OwnershipQueryCount;

        /// <summary>Runs on every ownership query, for a test that needs something to happen mid-scan.</summary>
        public Action<uint> OwnershipQueried;

        public string CurrentLanguage { get; set; } = "english";

        public bool IsDisposed { get; private set; }

        public event Action<uint> AppDataChanged;

        public void Add(uint appId, string name, string capsuleUrl = null)
        {
            this._Owned.Add(appId);
            this._Names[appId] = name;
            if (capsuleUrl != null)
            {
                this._Capsules[appId] = capsuleUrl;
            }
        }

        /// <summary>Simulates the account losing a game, a refund say.</summary>
        public void Remove(uint appId) => this._Owned.Remove(appId);

        public bool OwnsApp(uint appId)
        {
            this.OwnershipQueryCount++;
            this.OwnershipQueried?.Invoke(appId);
            return this._Owned.Contains(appId);
        }

        public string GetAppName(uint appId) => this._Names.TryGetValue(appId, out var n) ? n : null;

        public string GetCapsuleUrl(uint appId) => this._Capsules.TryGetValue(appId, out var c) ? c : null;

        public void RunCallbacks()
        {
        }

        /// <summary>Simulates Steam filling in (or changing) metadata after the fact.</summary>
        public void Rename(uint appId, string name, string capsuleUrl = null)
        {
            this._Names[appId] = name;
            if (capsuleUrl != null)
            {
                this._Capsules[appId] = capsuleUrl;
            }
            this.AppDataChanged?.Invoke(appId);
        }

        public void Dispose() => this.IsDisposed = true;
    }

    /// <summary>Keeps each account's owned games in memory, standing in for <see cref="OwnedGameCache"/>.</summary>
    internal sealed class FakeOwnedGameStore : IOwnedGameStore
    {
        public readonly Dictionary<ulong, List<GameListEntry>> Lists = new();

        public int LoadCount;

        public int SaveCount;

        /// <summary>When set, a load waits for it, so a test can hold the known games back.</summary>
        public Task LoadGate;

        public async Task<List<GameListEntry>> LoadAsync(ulong steamId, CancellationToken cancellationToken)
        {
            this.LoadCount++;
            if (this.LoadGate != null)
            {
                await this.LoadGate.ConfigureAwait(true);
            }

            return this.Lists.TryGetValue(steamId, out var games) == true ? games.ToList() : new();
        }

        public Task SaveAsync(ulong steamId, IReadOnlyCollection<GameListEntry> games, CancellationToken cancellationToken)
        {
            this.SaveCount++;
            this.Lists[steamId] = games.ToList();
            return Task.CompletedTask;
        }
    }

    /// <summary>Stands in for a running Steam client's stats surface.</summary>
    internal sealed class FakeStats : FakeSteamAccount, ISteamStatsService
    {
        private readonly Dictionary<string, bool> _Achievements = new();
        private readonly Dictionary<string, DateTime?> _UnlockTimes = new();
        private readonly Dictionary<string, int> _IntStats = new();
        private readonly Dictionary<string, float> _FloatStats = new();
        private readonly Dictionary<string, double> _GlobalPercentages = new();

        public readonly List<string> StoredAchievements = new();
        public readonly List<string> StoredStats = new();

        /// <summary>
        /// Every achievement write that went through, in order, with the state written --
        /// including any that put a previous value back. <see cref="StoredAchievements"/> only
        /// records which ids were touched; this records what each was set to.
        /// </summary>
        public readonly List<(string Id, bool Value)> AchievementWrites = new();

        /// <summary>The same record for statistic writes, integer and float alike.</summary>
        public readonly List<(string Id, double Value)> StatWrites = new();

        /// <summary>Achievement ids whose write is refused, for a batch that fails part-way through.</summary>
        public readonly HashSet<string> RefusedAchievementIds = new();

        /// <summary>Statistic ids whose write is refused, for a batch that fails part-way through.</summary>
        public readonly HashSet<string> RefusedStatIds = new();

        public bool StoreSucceeds = true;
        public bool SetAchievementSucceeds = true;
        public int StoreCallCount;
        public int ResetCallCount;
        public bool LastResetIncludedAchievements;

        /// <summary>
        /// Whether <see cref="StoreStats"/> delivers Steam's verdict itself. True models the
        /// ordinary case, where the confirmation follows closely enough to be indistinguishable
        /// from the call. Set it false to hold the verdict back and release it with
        /// <see cref="RaiseStatsStored"/>, which is what a store that is accepted locally and
        /// only refused later actually looks like.
        /// </summary>
        public bool AutoConfirmStore = true;

        /// <summary>The result <see cref="AutoConfirmStore"/> delivers; 1 is success.</summary>
        public int StoreConfirmationResult = 1;

        /// <summary>Verdicts delivered so far, so a test can assert none were invented.</summary>
        public int StoreConfirmationCount;

        /// <summary>
        /// Whether a seeded global percentage is actually readable yet, mirroring how the
        /// real cache isn't populated until Steam finishes answering
        /// RequestGlobalAchievementPercentages. Defaults true so tests that don't care about
        /// that asynchrony can seed a value and read it back immediately.
        /// </summary>
        public bool GlobalPercentagesAvailable = true;

        public int RequestGlobalAchievementPercentagesCallCount;

        public uint AppId { get; set; } = 480;

        public string AppName { get; set; } = "Spacewar";

        public string CurrentLanguage { get; set; } = "english";

        public string InstallPath { get; set; }

        public bool IsDisposed { get; private set; }

        public event Action<int> UserStatsReceived;

        public event Action<int> UserStatsStored;

        public void SeedAchievement(string id, bool achieved, DateTime? unlockTime = null)
        {
            this._Achievements[id] = achieved;
            this._UnlockTimes[id] = unlockTime;
        }

        public void SeedInt(string id, int value) => this._IntStats[id] = value;

        public void SeedFloat(string id, float value) => this._FloatStats[id] = value;

        public void SeedGlobalPercentage(string id, double percentage) => this._GlobalPercentages[id] = percentage;

        /// <summary>What <see cref="RequestUserStats"/> answers: false is a request Steam would not take.</summary>
        public bool RequestUserStatsSucceeds = true;

        public int RequestUserStatsCallCount;

        public bool RequestUserStats()
        {
            this.RequestUserStatsCallCount++;
            return this.RequestUserStatsSucceeds;
        }

        public void RaiseStatsReceived(int result) => this.UserStatsReceived?.Invoke(result);

        /// <summary>How many times the callbacks were pumped.</summary>
        public int RunCallbacksCount;

        public void RunCallbacks()
        {
            this.RunCallbacksCount++;
        }

        public bool TryGetAchievement(string id, out bool isAchieved, out DateTime? unlockTime)
        {
            unlockTime = null;
            if (this._Achievements.TryGetValue(id, out isAchieved) == false)
            {
                return false;
            }
            this._UnlockTimes.TryGetValue(id, out unlockTime);
            return true;
        }

        public bool SetAchievement(string id, bool isAchieved)
        {
            if (this.SetAchievementSucceeds == false || this.RefusedAchievementIds.Contains(id) == true)
            {
                return false;
            }
            this._Achievements[id] = isAchieved;
            this.StoredAchievements.Add(id);
            this.AchievementWrites.Add((id, isAchieved));
            return true;
        }

        public bool TryGetIntegerStat(string id, out int value) => this._IntStats.TryGetValue(id, out value);

        public bool TryGetFloatStat(string id, out float value) => this._FloatStats.TryGetValue(id, out value);

        public bool SetIntegerStat(string id, int value)
        {
            if (this.RefusedStatIds.Contains(id) == true)
            {
                return false;
            }
            this._IntStats[id] = value;
            this.StoredStats.Add(id);
            this.StatWrites.Add((id, value));
            return true;
        }

        public bool SetFloatStat(string id, float value)
        {
            if (this.RefusedStatIds.Contains(id) == true)
            {
                return false;
            }
            this._FloatStats[id] = value;
            this.StoredStats.Add(id);
            this.StatWrites.Add((id, value));
            return true;
        }

        public bool StoreStats()
        {
            this.StoreCallCount++;
            if (this.StoreSucceeds == false)
            {
                // Refused outright: Steam sends no verdict for a store it never dispatched.
                return false;
            }

            if (this.AutoConfirmStore == true)
            {
                this.RaiseStatsStored(this.StoreConfirmationResult);
            }
            return true;
        }

        /// <summary>Delivers Steam's verdict for a store, exactly as the callback would.</summary>
        public void RaiseStatsStored(int result)
        {
            this.StoreConfirmationCount++;
            this.UserStatsStored?.Invoke(result);
        }

        public bool ResetAllStats(bool includeAchievements)
        {
            this.ResetCallCount++;
            this.LastResetIncludedAchievements = includeAchievements;
            return true;
        }

        public void RequestGlobalAchievementPercentages() => this.RequestGlobalAchievementPercentagesCallCount++;

        public bool TryGetGlobalAchievementPercentage(string id, out double percentage)
        {
            if (this.GlobalPercentagesAvailable == false ||
                this._GlobalPercentages.TryGetValue(id, out percentage) == false)
            {
                percentage = 0d;
                return false;
            }
            return true;
        }

        public IReadOnlyList<string> AchievementIds => this._Achievements.Keys.ToList();

        /// <summary>What this fake currently holds for an achievement -- set but not necessarily stored.</summary>
        public bool AchievementState(string id) => this._Achievements[id];

        /// <summary>What this fake currently holds for an integer statistic.</summary>
        public int IntegerStat(string id) => this._IntStats[id];

        /// <summary>What this fake currently holds for a float statistic.</summary>
        public float FloatStat(string id) => this._FloatStats[id];

        public void Dispose() => this.IsDisposed = true;
    }

    /// <summary>
    /// Runs a block under a given culture and puts the original back afterwards, for the tests
    /// that pin behaviour a developer on an English system would otherwise never see.
    /// </summary>
    /// <remarks>
    /// The culture is per thread (and flows through awaits), so this only affects the test
    /// that creates it -- other tests running in parallel on other threads keep their own.
    /// </remarks>
    internal sealed class CultureScope : IDisposable
    {
        private readonly System.Globalization.CultureInfo _PreviousCulture;
        private readonly System.Globalization.CultureInfo _PreviousUiCulture;

        public CultureScope(string name)
        {
            this._PreviousCulture = System.Globalization.CultureInfo.CurrentCulture;
            this._PreviousUiCulture = System.Globalization.CultureInfo.CurrentUICulture;

            var culture = System.Globalization.CultureInfo.GetCultureInfo(name);
            System.Globalization.CultureInfo.CurrentCulture = culture;
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }

        public void Dispose()
        {
            System.Globalization.CultureInfo.CurrentCulture = this._PreviousCulture;
            System.Globalization.CultureInfo.CurrentUICulture = this._PreviousUiCulture;
        }
    }

    /// <summary>
    /// Scripts a sequence of yes/no answers to <see cref="IDialogService.ShowConfirmationAsync"/>
    /// and records exactly what it was asked, so a test can assert on both the questions and
    /// their order without a real message box ever appearing.
    /// </summary>
    internal sealed class FakeDialogService : IDialogService
    {
        public readonly List<(string Title, string Message, DialogSeverity Severity)> Calls = new();
        public readonly Queue<bool> Answers = new();

        /// <summary>What <see cref="ShowSaveFileAsync"/> hands back; null simulates the user cancelling.</summary>
        public string SaveFilePathToReturn;

        /// <summary>What <see cref="ShowOpenFileAsync"/> hands back; null simulates the user cancelling.</summary>
        public string OpenFilePathToReturn;

        public readonly List<string> SaveFilePrompts = new();
        public int OpenFilePromptCount;

        public Task<bool> ShowConfirmationAsync(string title, string message, DialogSeverity severity)
        {
            this.Calls.Add((title, message, severity));
            var answer = this.Answers.Count > 0 ? this.Answers.Dequeue() : false;
            return Task.FromResult(answer);
        }

        public Task<string> ShowSaveFileAsync(string suggestedFileName)
        {
            this.SaveFilePrompts.Add(suggestedFileName);
            return Task.FromResult(this.SaveFilePathToReturn);
        }

        public Task<string> ShowOpenFileAsync()
        {
            this.OpenFilePromptCount++;
            return Task.FromResult(this.OpenFilePathToReturn);
        }
    }
}
