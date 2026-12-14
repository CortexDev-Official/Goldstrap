using System;
using System.IO;

namespace Bloxstrap.Diagnostics
{
    public static class DiagnosticRecovery
    {
        public static void RecoverOnStartup(string? skipSessionDir = null)
        {
            try
            {
                BackupService backups = DiagnosticApp.CreateBackupService();
                string backupMessage = backups.RecoverPendingOperations();

                if (!string.IsNullOrEmpty(backupMessage))
                    App.Logger.WriteLine("Diagnostics::RecoverOnStartup", backupMessage);
            }
            catch (Exception ex)
            {
                App.Logger.WriteException("Diagnostics::RecoverOnStartup", ex);
            }

            try
            {
                RecoverStaleTestSessions(skipSessionDir);
            }
            catch (Exception ex)
            {
                App.Logger.WriteException("Diagnostics::RecoverOnStartup", ex);
            }
        }

        private static void RecoverStaleTestSessions(string? skipSessionDir)
        {
            string root = DiagnosticPaths.SessionsRoot;

            if (!Directory.Exists(root))
                return;

            foreach (string dir in Directory.GetDirectories(root))
            {
                if (!string.IsNullOrEmpty(skipSessionDir) && Path.GetFullPath(dir).Equals(Path.GetFullPath(skipSessionDir), StringComparison.OrdinalIgnoreCase))
                    continue;

                if (DiagnosticTestSession.HasMarker(dir))
                {
                    App.Logger.WriteLine("Diagnostics::RecoverOnStartup", $"Recovering interrupted test session {Path.GetFileName(dir)}");
                    DiagnosticTestSession.RecoverSession(dir, true, message => App.Logger.WriteLine("Diagnostics::RecoverOnStartup", message));
                }
                else if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddMinutes(-10))
                {
                    try
                    {
                        Directory.Delete(dir, true);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }
    }
}
