using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Bloxstrap.Diagnostics
{
    public class ProcessTrialLauncher
    {
        private readonly Action<string>? _log;

        public int TimeoutMs { get; set; } = 130_000;

        public ProcessTrialLauncher(Action<string>? log = null)
        {
            _log = log;
        }

        public async Task<TrialResult> LaunchAsync(TrialConfig config, CancellationToken token)
        {
            DateTime started = DateTime.UtcNow;

            DiagnosticTestSession.RecoverAllSessions(DiagnosticPaths.SessionsRoot, null, _log);

            string sessionDir = Path.Combine(DiagnosticPaths.SessionsRoot, Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(sessionDir);
                File.WriteAllText(Path.Combine(sessionDir, "session.json"), JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));

                var startInfo = new ProcessStartInfo
                {
                    FileName = Paths.Process,
                    Arguments = $"-diagtest \"{sessionDir}\"",
                    UseShellExecute = false,
                    WorkingDirectory = Paths.Base
                };

                using Process? process = Process.Start(startInfo);

                if (process is null)
                {
                    return new TrialResult
                    {
                        Outcome = TrialOutcome.Inconclusive,
                        Message = "Could not start the Goldstrap test process.",
                        StartedUtc = started,
                        FinishedUtc = DateTime.UtcNow
                    };
                }

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeoutCts.CancelAfter(TimeoutMs);

                try
                {
                    await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    try
                    {
                        if (!process.HasExited)
                            process.Kill();
                    }
                    catch (Exception)
                    {
                    }

                    DiagnosticTestSession.RecoverSession(sessionDir, true, _log);

                    if (token.IsCancellationRequested)
                    {
                        return new TrialResult
                        {
                            Outcome = TrialOutcome.Cancelled,
                            Message = "Test cancelled.",
                            StartedUtc = started,
                            FinishedUtc = DateTime.UtcNow
                        };
                    }

                    return new TrialResult
                    {
                        Outcome = TrialOutcome.Inconclusive,
                        Message = "The test timed out.",
                        StartedUtc = started,
                        FinishedUtc = DateTime.UtcNow
                    };
                }

                TrialResult? result = null;
                string resultPath = Path.Combine(sessionDir, "result.json");

                if (File.Exists(resultPath))
                {
                    try
                    {
                        result = JsonSerializer.Deserialize<TrialResult>(File.ReadAllText(resultPath));
                    }
                    catch (Exception ex)
                    {
                        _log?.Invoke($"Test result was unreadable: {ex.Message}");
                    }
                }

                bool restored = DiagnosticTestSession.RecoverSession(sessionDir, true, _log);

                if (result is not null)
                {
                    if (!restored)
                        result.Message = (result.Message + " Some Roblox files could not be restored yet; Goldstrap will retry.").Trim();

                    return result;
                }

                if (!restored)
                    return new TrialResult
                    {
                        Outcome = TrialOutcome.Inconclusive,
                        Message = "The test process ended without a clear result and Roblox files still need to be restored.",
                        StartedUtc = started,
                        FinishedUtc = DateTime.UtcNow
                    };

                return new TrialResult
                {
                    Outcome = TrialOutcome.Inconclusive,
                    Message = "The test process ended without a clear result.",
                    StartedUtc = started,
                    FinishedUtc = DateTime.UtcNow
                };
            }
            catch (Exception ex)
            {
                DiagnosticTestSession.RecoverSession(sessionDir, true, _log);

                return new TrialResult
                {
                    Outcome = TrialOutcome.Inconclusive,
                    Message = "Test could not run: " + ex.Message,
                    StartedUtc = started,
                    FinishedUtc = DateTime.UtcNow
                };
            }
            finally
            {
                try
                {
                    if (Directory.Exists(sessionDir) && !DiagnosticTestSession.HasMarker(sessionDir))
                        Directory.Delete(sessionDir, true);
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
