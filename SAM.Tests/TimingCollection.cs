using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Tests that time real waits: a deadline, a stall, a cancellation after a delay. xUnit runs
    /// this collection after every other collection has finished, with nothing beside it.
    /// </summary>
    /// <remarks>
    /// Running in parallel, other tests can keep the thread pool busy for seconds, and a test's own
    /// server and the code under test can then wait that long for a thread. A slow but steady
    /// download was twice declared stalled in CI although the run as a whole never stopped: the
    /// longest pause between any two test results in that window was 2.6 s.
    /// </remarks>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class TimingCollection
    {
        public const string Name = "Timing";
    }
}
