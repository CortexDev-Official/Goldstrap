using System.IO;

namespace Bloxstrap.Diagnostics
{
    public static class DiagnosticPaths
    {
        public static string Root => Path.Combine(Paths.Base, "Diagnostics");
        public static string Backups => Path.Combine(Paths.Base, "Backups");
        public static string DisabledMods => Path.Combine(Root, "DisabledMods");
        public static string FixHistoryFile => Path.Combine(Root, "FixHistory.json");
        public static string SessionsRoot => Path.Combine(Paths.Temp, "Diagnostics", "Sessions");
        public static string FastFlagFile => SuspectCollector.GetFastFlagsPath(Paths.Base);
    }
}
