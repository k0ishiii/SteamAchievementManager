using System.Runtime.CompilerServices;

// Lets SAM.Tests assert on how a game launch is composed -- the resolved executable path and
// the argument the game shell will receive -- without spawning a real process to find out.
[assembly: InternalsVisibleTo("SAM.Tests")]
