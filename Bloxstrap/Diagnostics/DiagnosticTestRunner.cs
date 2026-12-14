using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Bloxstrap.Diagnostics
{
    public static class DiagnosticTestRunner
    {
        private const int LaunchTimeoutMs = 90_000;
        private const int ObserveMs = 8_000;

        public static void Run(string? sessionDir)
        {
            Task.Run(() => RunAsync(sessionDir)).GetAwaiter().GetResult();
        }

        private static async Task RunAsync(string? sessionDir)
        {
            var result = new TrialResult
            {
                StartedUtc = DateTime.UtcNow,
                Outcome = TrialOutcome.Inconclusive
            };

            DiagnosticTestSession? session = null;

            try
            {
                if (string.IsNullOrWhiteSpace(sessionDir) || !Directory.Exists(sessionDir))
                {
                    result.Message = "Test session folder is missing.";
                    return;
                }

                session = DiagnosticTestSession.Open(sessionDir);
                DiagnosticTestSession.Current = session;

                App.LaunchSettings.QuietFlag.Active = true;
                App.Settings.Prop.CheckForUpdates = false;
                App.Settings.Prop.BackgroundUpdatesEnabled = false;
                App.Settings.Prop.ConfirmLaunches = false;

                var bootstrapper = new Bootstrapper(LaunchMode.Player);
                App.Bootstrapper = bootstrapper;

                Task runTask = Task.Run(bootstrapper.Run);

                Task finished = await Task.WhenAny(session.Started, runTask, Task.Delay(LaunchTimeoutMs)).ConfigureAwait(false);

                if (finished == session.Started && session.RobloxPid > 0)
                {
                    result.RobloxPid = session.RobloxPid;

                    Process? roblox = null;

                    try
                    {
                        roblox = Process.GetProcessById(session.RobloxPid);
                    }
                    catch (Exception)
                    {
                    }

                    if (roblox is null)
                    {
                        result.Outcome = TrialOutcome.Crashed;
                        result.Message = "Roblox closed before the test could check it.";
                    }
                    else
                    {
                        bool exited = false;
                        DateTime deadline = DateTime.UtcNow.AddMilliseconds(ObserveMs);

                        while (DateTime.UtcNow < deadline)
                        {
                            if (roblox.HasExited)
                            {
                                exited = true;
                                break;
                            }

                            await Task.Delay(250).ConfigureAwait(false);
                        }

                        if (exited)
                        {
                            try
                            {
                                result.ExitCode = roblox.ExitCode;
                            }
                            catch (Exception)
                            {
                            }

                            result.Outcome = TrialOutcome.Crashed;
                            result.Message = $"Roblox exited during the test (exit code {result.ExitCode}).";
                        }
                        else
                        {
                            result.Outcome = TrialOutcome.Success;
                            result.Message = "Roblox stayed open during the test.";

                            try
                            {
                                roblox.CloseMainWindow();

                                if (!roblox.WaitForExit(4000))
                                    roblox.Kill();
                            }
                            catch (Exception ex)
                            {
                                result.Message += $" Could not close the test Roblox window: {ex.Message}";
                            }
                        }
                    }

                    result.LogTail = ReadLatestRobloxLogTail();
                }
                else if (runTask.IsCompleted)
                {
                    try
                    {
                        await runTask.ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        result.Message = ex.GetBaseException().Message;
                    }

                    result.Outcome = TrialOutcome.LaunchFailed;

                    if (string.IsNullOrEmpty(result.Message))
                        result.Message = "Roblox did not start.";
                }
                else
                {
                    result.Outcome = TrialOutcome.Inconclusive;
                    result.Message = "Timed out waiting for Roblox to start.";
                }
            }
            catch (Exception ex)
            {
                result.Outcome = TrialOutcome.LaunchFailed;
                result.Message = ex.GetBaseException().Message;
            }
            finally
            {
                if (session is not null)
                {
                    if (result.RobloxPid == 0)
                        result.RobloxPid = session.RobloxPid;

                    DiagnosticTestSession.RecoverSession(session.SessionDir, false, message => App.Logger.WriteLine("Diagnostics::TestRunner", message));
                    DiagnosticTestSession.Current = null;
                }

                result.FinishedUtc = DateTime.UtcNow;

                if (!string.IsNullOrWhiteSpace(sessionDir) && Directory.Exists(sessionDir))
                {
                    try
                    {
                        DiagnosticFileUtil.WriteAllTextAtomic(Path.Combine(sessionDir, "result.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                    }
                    catch (Exception ex)
                    {
                        App.Logger.WriteException("Diagnostics::TestRunner", ex);
                    }
                }
            }
        }

        private static string ReadLatestRobloxLogTail()
        {
            try
            {
                string logsDir = Paths.RobloxLogs;

                if (!Directory.Exists(logsDir))
                    return "";

                FileInfo? newest = new DirectoryInfo(logsDir).GetFiles("*.log")
                    .OrderByDescending(x => x.LastWriteTimeUtc)
                    .FirstOrDefault();

                if (newest is null)
                    return "";

                using var stream = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long start = Math.Max(0, stream.Length - 2000);
                stream.Seek(start, SeekOrigin.Begin);

                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception)
            {
                return "";
            }
        }
    }
}
