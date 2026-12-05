using System.Runtime.CompilerServices;

// Lets SAM.Tests check where a window opened against its monitor's work area
// (Interop.MonitorWorkArea) without widening that helper to public just for testing.
[assembly: InternalsVisibleTo("SAM.Tests")]
