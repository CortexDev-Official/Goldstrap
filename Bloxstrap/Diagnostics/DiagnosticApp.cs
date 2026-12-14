using System;
using System.Collections.Generic;
using System.Linq;

namespace Bloxstrap.Diagnostics
{
    public static class DiagnosticApp
    {
        public static BackupService CreateBackupService()
        {
            return new BackupService(
                Paths.Base,
                DiagnosticPaths.Backups,
                () => DiagnosticSources.Collect(Paths.Base),
                appVersion: App.Version,
                log: message => App.Logger.WriteLine("Diagnostics::Backup", message));
        }

        public static AutoFixService CreateAutoFixService(BackupService backups)
        {
            return new AutoFixService(
                Paths.Base,
                Paths.Modifications,
                DiagnosticPaths.FastFlagFile,
                DiagnosticPaths.DisabledMods,
                DiagnosticPaths.FixHistoryFile,
                backups,
                log: message => App.Logger.WriteLine("Diagnostics::AutoFix", message));
        }

        public static List<ConfigSuspect> CollectSuspects()
        {
            var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (App.FastFlags.Loaded)
            {
                foreach (var pair in App.FastFlags.Prop)
                    flags[pair.Key] = pair.Value?.ToString() ?? "";
            }
            else
            {
                flags = SuspectCollector.ReadFastFlagsFile(DiagnosticPaths.FastFlagFile);
            }

            return SuspectCollector.Collect(flags, Paths.Modifications);
        }

        public static void ReloadConfigInMemory()
        {
            try
            {
                App.FastFlags.Load(false);
            }
            catch (Exception ex)
            {
                App.Logger.WriteException("Diagnostics::ReloadConfigInMemory", ex);
            }

            try
            {
                App.Settings.Load(false);
            }
            catch (Exception ex)
            {
                App.Logger.WriteException("Diagnostics::ReloadConfigInMemory", ex);
            }
        }
    }
}
