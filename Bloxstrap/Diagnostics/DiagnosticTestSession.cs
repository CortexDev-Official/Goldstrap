using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Bloxstrap.Diagnostics
{
    public class DiagnosticTestSession
    {
        public static DiagnosticTestSession? Current { get; set; }

        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string SessionDir { get; }
        public TrialConfig Config { get; }

        private int _robloxPid;
        private string _versionDirectory = "";

        public int RobloxPid => _robloxPid;
        public Task Started => _started.Task;
        public string MarkerFile => Path.Combine(SessionDir, "marker.json");

        private DiagnosticTestSession(string sessionDir, TrialConfig config)
        {
            SessionDir = sessionDir;
            Config = config;
        }

        public static DiagnosticTestSession Open(string sessionDir)
        {
            string sessionFile = Path.Combine(sessionDir, "session.json");
            TrialConfig config = JsonSerializer.Deserialize<TrialConfig>(File.ReadAllText(sessionFile)) ?? new TrialConfig();
            return new DiagnosticTestSession(sessionDir, config);
        }

        public bool IsFastFlagExcluded(string relativeToModifications)
        {
            return relativeToModifications.Equals(DiagnosticSources.FastFlagRelativeToModifications, StringComparison.OrdinalIgnoreCase);
        }

        public bool IsModFileExcluded(string relativeToModifications)
        {
            string normalized = DiagnosticFileUtil.NormalizeRelative(relativeToModifications);

            foreach (string excluded in Config.ExcludedModFiles)
            {
                if (DiagnosticFileUtil.NormalizeRelative(excluded).Equals(normalized, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public void PrepareVersionDirectory(string versionDirectory)
        {
            _versionDirectory = versionDirectory;
            WriteMarker(versionDirectory, 0);
        }

        public void OnRobloxStarted(int pid)
        {
            _robloxPid = pid;

            if (!string.IsNullOrEmpty(_versionDirectory))
                WriteMarker(_versionDirectory, pid);

            _started.TrySetResult();
        }

        private void WriteMarker(string versionDirectory, int robloxPid)
        {
            try
            {
                var marker = new SessionMarker
                {
                    VersionDirectory = versionDirectory,
                    ExcludedModFiles = Config.ExcludedModFiles,
                    RobloxPid = robloxPid
                };

                DiagnosticFileUtil.WriteAllTextAtomic(MarkerFile, JsonSerializer.Serialize(marker));
            }
            catch (Exception ex)
            {
                App.Logger.WriteException("Diagnostics::WriteMarker", ex);
            }
        }

        public static bool HasMarker(string sessionDir) => File.Exists(Path.Combine(sessionDir, "marker.json"));

        public static void RecoverAllSessions(string sessionsRoot, string? skipSessionDir, Action<string>? log = null)
        {
            try
            {
                if (!Directory.Exists(sessionsRoot))
                    return;

                foreach (string dir in Directory.GetDirectories(sessionsRoot))
                {
                    if (!string.IsNullOrEmpty(skipSessionDir) && Path.GetFullPath(dir).Equals(Path.GetFullPath(skipSessionDir), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (HasMarker(dir))
                        RecoverSession(dir, true, log);
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"Could not check old test sessions: {ex.Message}");
            }
        }

        public static bool RecoverSession(string sessionDir, bool killLeftoverRoblox, Action<string>? log = null)
        {
            string markerPath = Path.Combine(sessionDir, "marker.json");

            if (!File.Exists(markerPath))
                return true;

            try
            {
                SessionMarker? marker = JsonSerializer.Deserialize<SessionMarker>(File.ReadAllText(markerPath));

                if (marker is null)
                {
                    DeleteFileForce(markerPath);
                    return true;
                }

                if (killLeftoverRoblox && marker.RobloxPid > 0)
                    TryCloseTestRoblox(marker.RobloxPid, log);

                bool success = true;

                if (!string.IsNullOrEmpty(marker.VersionDirectory))
                {
                    string modificationsDir = Paths.Modifications;
                    string realFastFlags = Path.Combine(modificationsDir, "ClientSettings", "ClientAppSettings.json");
                    string versionFastFlags = Path.Combine(marker.VersionDirectory, "ClientSettings", "ClientAppSettings.json");

                    try
                    {
                        if (File.Exists(realFastFlags))
                            DiagnosticFileUtil.CopyAtomic(realFastFlags, versionFastFlags);
                        else
                            DeleteFileForce(versionFastFlags);
                    }
                    catch (Exception ex)
                    {
                        success = false;
                        log?.Invoke($"Failed to restore ClientAppSettings.json: {ex.Message}");
                    }

                    foreach (string relative in marker.ExcludedModFiles)
                    {
                        try
                        {
                            string source = Path.Combine(modificationsDir, relative);
                            string destination = Path.Combine(marker.VersionDirectory, relative);

                            if (File.Exists(source))
                                DiagnosticFileUtil.CopyAtomic(source, destination);
                        }
                        catch (Exception ex)
                        {
                            success = false;
                            log?.Invoke($"Failed to restore mod file {relative}: {ex.Message}");
                        }
                    }
                }

                if (success)
                {
                    log?.Invoke("Restored Roblox files after a diagnostic test");
                    DeleteFileForce(markerPath);
                }
                else
                {
                    log?.Invoke("Some diagnostic test files could not be restored yet. The marker is kept for retry.");
                }

                return success;
            }
            catch (Exception ex)
            {
                log?.Invoke($"Failed to restore diagnostic files: {ex.Message}");
                App.Logger.WriteException("Diagnostics::RecoverSession", ex);
                return false;
            }
        }

        private static void DeleteFileForce(string path)
        {
            if (!File.Exists(path))
                return;

            try
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
            catch (Exception)
            {
            }

            File.Delete(path);
        }

        private static void TryCloseTestRoblox(int pid, Action<string>? log)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);

                if (process.HasExited)
                    return;

                if (!process.ProcessName.Contains("RobloxPlayerBeta", StringComparison.OrdinalIgnoreCase))
                    return;

                process.CloseMainWindow();

                if (!process.WaitForExit(3000))
                    process.Kill();
            }
            catch (Exception ex)
            {
                log?.Invoke($"Could not close the test Roblox process: {ex.Message}");
            }
        }

        private class SessionMarker
        {
            public string VersionDirectory { get; set; } = "";
            public List<string> ExcludedModFiles { get; set; } = new();
            public int RobloxPid { get; set; }
        }
    }
}
