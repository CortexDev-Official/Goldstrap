using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Bloxstrap.Diagnostics
{
    public class CulpritFinder
    {
        public const int DefaultMaxTrials = 40;
        private const int MaxAttempts = 2;

        private readonly Func<TrialConfig, CancellationToken, Task<TrialResult>> _launcher;
        private readonly Action<string>? _progress;
        private IReadOnlyList<ConfigSuspect> _allSuspects = Array.Empty<ConfigSuspect>();

        public int MaxTrials { get; set; } = DefaultMaxTrials;

        public CulpritFinder(Func<TrialConfig, CancellationToken, Task<TrialResult>> launcher, Action<string>? progress = null)
        {
            _launcher = launcher;
            _progress = progress;
        }

        private enum EvalResult
        {
            Passed,
            Failed,
            Inconclusive
        }

        private class InconclusiveException : Exception
        {
        }

        public async Task<CulpritReport> RunAsync(IReadOnlyList<ConfigSuspect> suspects, CancellationToken token)
        {
            var report = new CulpritReport();
            var all = suspects.ToList();
            _allSuspects = all;

            try
            {
                EvalResult full = await EvaluateAsync(all, "full configuration", report, token);

                if (full == EvalResult.Inconclusive)
                {
                    report.Status = DiagnosisStatus.Inconclusive;
                    report.Summary = "The test was inconclusive: Roblox did not give a clear result. Nothing was blamed.";
                    return report;
                }

                if (full == EvalResult.Passed)
                {
                    report.Status = DiagnosisStatus.NoProblemFound;
                    report.RuledOut = all;
                    report.Summary = "The problem did not happen during the test, so no setting was blamed.";
                    return report;
                }

                if (all.Count == 0)
                {
                    report.Status = DiagnosisStatus.EnvironmentIssue;
                    report.Summary = "No FastFlags or mods are enabled, so the problem is not caused by them.";
                    return report;
                }

                EvalResult baseline = await EvaluateAsync(Array.Empty<ConfigSuspect>(), "without FastFlags and mods", report, token);

                if (baseline == EvalResult.Inconclusive)
                {
                    report.Status = DiagnosisStatus.Inconclusive;
                    report.Summary = "The test was inconclusive while checking a clean configuration. Nothing was blamed.";
                    return report;
                }

                if (baseline == EvalResult.Failed)
                {
                    report.Status = DiagnosisStatus.EnvironmentIssue;
                    report.Summary = "Roblox still fails with all FastFlags and mods turned off, so the problem is not caused by them.";
                    return report;
                }

                _progress?.Invoke("Looking for the smallest group of settings that causes the problem...");

                var debugger = new DeltaDebugger();
                DeltaDebugResult<ConfigSuspect> minimized;

                try
                {
                    minimized = await debugger.MinimizeAsync(all, async subset =>
                    {
                        EvalResult eval = await EvaluateAsync(subset, $"testing group of {subset.Count}", report, token);

                        if (eval == EvalResult.Inconclusive)
                            throw new InconclusiveException();

                        return eval == EvalResult.Failed;
                    }, token, Math.Max(0, MaxTrials - report.Trials.Count));
                }
                catch (InconclusiveException)
                {
                    report.Status = DiagnosisStatus.Inconclusive;
                    report.Summary = "The test was inconclusive, so Goldstrap stopped instead of blaming a setting.";
                    return report;
                }

                if (!minimized.Completed)
                {
                    report.Status = DiagnosisStatus.Inconclusive;
                    report.Summary = "The test reached its limit before it could confirm a cause. Nothing was confirmed.";
                    return report;
                }

                List<ConfigSuspect> minimal = minimized.Minimal;

                if (minimal.Count == 1)
                {
                    report.Status = DiagnosisStatus.Confirmed;
                    report.Confirmed = minimal;
                    report.RuledOut = all.Where(x => x.Id != minimal[0].Id).ToList();
                    report.Summary = $"Confirmed cause: {minimal[0].Name}";
                    return report;
                }

                foreach (ConfigSuspect suspect in minimal)
                {
                    if (report.Trials.Count >= MaxTrials)
                    {
                        report.Suspects = minimal;
                        break;
                    }

                    EvalResult single = await EvaluateAsync(new[] { suspect }, $"testing only {suspect.Name}", report, token);

                    if (single == EvalResult.Failed)
                        report.Confirmed.Add(suspect);
                    else
                        report.Suspects.Add(suspect);
                }

                report.RuledOut = all.Where(x => !minimal.Any(m => m.Id == x.Id)).ToList();
                report.Status = report.Confirmed.Count > 0 && report.Suspects.Count == 0
                    ? DiagnosisStatus.Confirmed
                    : DiagnosisStatus.ConfirmedCombination;

                if (report.Status == DiagnosisStatus.ConfirmedCombination)
                    report.Summary = "The problem only happens with these settings together: " + string.Join(", ", minimal.Select(x => x.Name));
                else
                    report.Summary = "Confirmed cause: " + string.Join(", ", report.Confirmed.Select(x => x.Name));

                return report;
            }
            catch (OperationCanceledException)
            {
                report.Status = DiagnosisStatus.Inconclusive;
                report.Summary = "Diagnosis was cancelled. No setting was blamed.";
                return report;
            }
        }

        private async Task<EvalResult> EvaluateAsync(IReadOnlyList<ConfigSuspect> subset, string description, CulpritReport report, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            TrialConfig config = TrialConfigBuilder.Build(_allSuspects, subset);
            int failures = 0;

            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                token.ThrowIfCancellationRequested();

                if (report.Trials.Count >= MaxTrials)
                    throw new InconclusiveException();

                Stopwatch watch = Stopwatch.StartNew();
                TrialResult result;

                try
                {
                    result = await _launcher(config, token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result = new TrialResult { Outcome = TrialOutcome.Inconclusive, Message = ex.Message };
                }

                watch.Stop();

                report.LastOutcome = result.Outcome;

                var record = new TrialRecord
                {
                    Number = report.Trials.Count + 1,
                    Description = description,
                    Outcome = result.Outcome,
                    Seconds = watch.Elapsed.TotalSeconds
                };

                report.Trials.Add(record);
                _progress?.Invoke($"Test {record.Number}: {description} ({result.Outcome})");

                if (result.Outcome == TrialOutcome.Success)
                    return EvalResult.Passed;

                if (result.Outcome == TrialOutcome.Inconclusive || result.Outcome == TrialOutcome.Cancelled)
                    return EvalResult.Inconclusive;

                failures++;
                record.ConfirmedFailure = failures >= 2;

                if (failures >= 2)
                    return EvalResult.Failed;
            }

            return EvalResult.Inconclusive;
        }
    }
}
