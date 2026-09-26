using System.Runtime.CompilerServices;

// Lets SAM.Tests assert on how the picker is launched -- the resolved executable path and the
// start info it would be given -- without spawning a real process to find out.
[assembly: InternalsVisibleTo("SAM.Tests")]
