using System;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Values of the "Category" trait every test class carries, for
    /// <c>dotnet test --filter Category=Unit</c> and the like.
    /// </summary>
    internal static class TestCategory
    {
        public const string Name = "Category";

        /// <summary>Pure logic, in memory; fakes stand in for Steam.</summary>
        public const string Unit = "Unit";

        /// <summary>Touches the file system or a local HTTP server; still never Steam.</summary>
        public const string Integration = "Integration";

        /// <summary>Real WPF windows and controls on the shared dispatcher fixture.</summary>
        public const string UI = "UI";

        /// <summary>Timed work at a scale far beyond real use, against a generous budget that catches regressions of an order of magnitude.</summary>
        public const string Performance = "Performance";

        /// <summary>The repository's release metadata: versions, changelog and readme agree.</summary>
        public const string Release = "Release";

        /// <summary>The real Steam client and the signed-in account. Opt-in: see <see cref="SteamRealFactAttribute"/>.</summary>
        public const string SteamReal = "SteamReal";
    }

    /// <summary>
    /// A fact that runs only when the environment variable <c>SAM_STEAM_REAL</c> is <c>1</c>, because it
    /// reads and writes the account signed in to the Steam client on this machine. Anywhere else, CI
    /// included, it reports as skipped and touches nothing.
    /// </summary>
    public sealed class SteamRealFactAttribute : FactAttribute
    {
        public const string EnvironmentVariable = "SAM_STEAM_REAL";

        public SteamRealFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(EnvironmentVariable) != "1")
            {
                this.Skip = "Real Steam test: set SAM_STEAM_REAL=1, with Steam running and signed in, to run it.";
            }
        }
    }
}
