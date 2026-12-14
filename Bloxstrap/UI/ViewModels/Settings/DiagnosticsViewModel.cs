using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Bloxstrap.Diagnostics;
using CommunityToolkit.Mvvm.Input;

namespace Bloxstrap.UI.ViewModels.Settings
{
    public class BackupRow
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public bool IsValid { get; set; }
        public string ValidityText { get; set; } = "";
    }

    public class DiagnosticsViewModel : NotifyPropertyChangedViewModel
    {
        private readonly BackupService _backups = DiagnosticApp.CreateBackupService();
        private readonly AutoFixService _autoFix;

        private CancellationTokenSource? _cancelSource;
        private FixProposal? _lastProposal;
        private bool _busy;

        private BackupRow? _selectedBackup;
        private bool _canRestore;
        private string _statusText = "";
        private int _progressValue;
        private string _progressText = "";
        private string _suspectSummary = "";

        private string _crashTitle = "";
        private string _crashKnownText = "";
        private string _crashExplanationText = "";
        private string _crashDetailsText = "";
        private string _crashEvidenceText = "";
        private string _crashSourceText = "";

        private string _diagnosisSummary = "";
        private string _diagnosisDetailsText = "";

        private string _fixSummary = "";
        private string _fixChangesText = "";
        private string _fixStatusText = "";
        private bool _canApplyFix;
        private bool _canUndo;

        public ObservableCollection<BackupRow> Backups { get; } = new();

        public DiagnosticsViewModel()
        {
            _autoFix = DiagnosticApp.CreateAutoFixService(_backups);
            Refresh();
        }

        public BackupRow? SelectedBackup
        {
            get => _selectedBackup;
            set
            {
                _selectedBackup = value;
                OnPropertyChanged(nameof(SelectedBackup));
                CanRestore = value is not null && value.IsValid && !_busy;
            }
        }

        public bool CanRestore
        {
            get => _canRestore;
            private set { _canRestore = value; OnPropertyChanged(nameof(CanRestore)); }
        }

        public bool IsBusy => _busy;

        public string StatusText
        {
            get => _statusText;
            private set { _statusText = value; OnPropertyChanged(nameof(StatusText)); }
        }

        public int ProgressValue
        {
            get => _progressValue;
            private set { _progressValue = value; OnPropertyChanged(nameof(ProgressValue)); }
        }

        public string ProgressText
        {
            get => _progressText;
            private set { _progressText = value; OnPropertyChanged(nameof(ProgressText)); }
        }

        public string SuspectSummary
        {
            get => _suspectSummary;
            private set { _suspectSummary = value; OnPropertyChanged(nameof(SuspectSummary)); }
        }

        public string CrashTitle
        {
            get => _crashTitle;
            private set { _crashTitle = value; OnPropertyChanged(nameof(CrashTitle)); }
        }

        public string CrashKnownText
        {
            get => _crashKnownText;
            private set { _crashKnownText = value; OnPropertyChanged(nameof(CrashKnownText)); }
        }

        public string CrashExplanationText
        {
            get => _crashExplanationText;
            private set { _crashExplanationText = value; OnPropertyChanged(nameof(CrashExplanationText)); }
        }

        public string CrashDetailsText
        {
            get => _crashDetailsText;
            private set { _crashDetailsText = value; OnPropertyChanged(nameof(CrashDetailsText)); }
        }

        public string CrashEvidenceText
        {
            get => _crashEvidenceText;
            private set { _crashEvidenceText = value; OnPropertyChanged(nameof(CrashEvidenceText)); }
        }

        public string CrashSourceText
        {
            get => _crashSourceText;
            private set { _crashSourceText = value; OnPropertyChanged(nameof(CrashSourceText)); }
        }

        public string DiagnosisSummary
        {
            get => _diagnosisSummary;
            private set { _diagnosisSummary = value; OnPropertyChanged(nameof(DiagnosisSummary)); }
        }

        public string DiagnosisDetailsText
        {
            get => _diagnosisDetailsText;
            private set { _diagnosisDetailsText = value; OnPropertyChanged(nameof(DiagnosisDetailsText)); }
        }

        public string FixSummary
        {
            get => _fixSummary;
            private set { _fixSummary = value; OnPropertyChanged(nameof(FixSummary)); }
        }

        public string FixChangesText
        {
            get => _fixChangesText;
            private set { _fixChangesText = value; OnPropertyChanged(nameof(FixChangesText)); }
        }

        public string FixStatusText
        {
            get => _fixStatusText;
            private set { _fixStatusText = value; OnPropertyChanged(nameof(FixStatusText)); }
        }

        public bool CanApplyFix
        {
            get => _canApplyFix;
            private set { _canApplyFix = value; OnPropertyChanged(nameof(CanApplyFix)); }
        }

        public bool CanUndo
        {
            get => _canUndo;
            private set { _canUndo = value; OnPropertyChanged(nameof(CanUndo)); }
        }

        public ICommand RefreshCommand => new RelayCommand(Refresh);
        public ICommand CreateBackupCommand => new AsyncRelayCommand(CreateBackupAsync);
        public ICommand RestoreCommand => new AsyncRelayCommand(RestoreAsync);
        public ICommand AnalyzeCrashCommand => new AsyncRelayCommand(AnalyzeCrashAsync);
        public ICommand StartDiagnosisCommand => new AsyncRelayCommand(StartDiagnosisAsync);
        public ICommand CancelCommand => new RelayCommand(Cancel);
        public ICommand ApplyFixCommand => new AsyncRelayCommand(ApplyFixAsync);
        public ICommand UndoFixCommand => new AsyncRelayCommand(UndoFixAsync);

        public void Refresh()
        {
            RefreshBackups();
            RefreshSuspects();
            RefreshHistory();
        }

        private void RefreshBackups()
        {
            string? selectedId = SelectedBackup?.Id;

            Backups.Clear();

            foreach (BackupInfo info in _backups.ListBackups())
            {
                string title = $"{info.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm} | {ReasonLabel(info.Reason)}";

                if (info.IsLastWorking)
                    title += " | " + Strings.Diagnostics_Backup_LastWorking;

                Backups.Add(new BackupRow
                {
                    Id = info.Id,
                    Title = title,
                    IsValid = info.IsValid,
                    ValidityText = info.IsValid
                        ? $"{Strings.Diagnostics_Backup_Valid} ({info.FileCount} files)"
                        : $"{Strings.Diagnostics_Backup_Corrupt}: {info.Problem}"
                });
            }

            if (Backups.Count == 0)
            {
                Backups.Add(new BackupRow
                {
                    Id = "",
                    Title = Strings.Diagnostics_Backup_None,
                    IsValid = false,
                    ValidityText = ""
                });
            }

            SelectedBackup = Backups.FirstOrDefault(x => x.Id == selectedId && x.IsValid) ?? Backups.FirstOrDefault(x => x.IsValid);
            CanRestore = SelectedBackup is not null && SelectedBackup.IsValid && !_busy;
        }

        private void RefreshSuspects()
        {
            List<ConfigSuspect> suspects = DiagnosticApp.CollectSuspects();
            int flags = suspects.Count(x => x.Kind == SuspectKind.FastFlag);
            int mods = suspects.Count(x => x.Kind == SuspectKind.ModFile);
            SuspectSummary = string.Format(Strings.Diagnostics_Culprit_SuspectsFormat, flags, mods);
        }

        private void RefreshHistory()
        {
            List<FixRecord> records = _autoFix.GetHistory().ToList();
            CanUndo = records.Any(x => x.Status == FixStatus.Applied || x.Status == FixStatus.Verified);
        }

        private async Task CreateBackupAsync()
        {
            if (_busy)
                return;

            _busy = true;
            OnPropertyChanged(nameof(IsBusy));

            try
            {
                BackupResult result = await Task.Run(() => _backups.CreateBackup("manual"));
                StatusText = result.Message;
            }
            catch (Exception ex)
            {
                StatusText = ex.Message;
            }
            finally
            {
                _busy = false;
                OnPropertyChanged(nameof(IsBusy));
                Refresh();
            }
        }

        private async Task RestoreAsync()
        {
            if (_busy || SelectedBackup is null || !SelectedBackup.IsValid)
                return;

            string id = SelectedBackup.Id;

            if (Frontend.ShowMessageBox(Strings.Diagnostics_Backup_RestoreConfirm, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes)
                return;

            _busy = true;
            OnPropertyChanged(nameof(IsBusy));
            StatusText = Strings.Diagnostics_Busy;

            try
            {
                RestoreResult result = await Task.Run(() => _backups.RestoreBackup(id));

                if (result.Success)
                    DiagnosticApp.ReloadConfigInMemory();

                StatusText = result.Message;
            }
            catch (Exception ex)
            {
                StatusText = ex.Message;
            }
            finally
            {
                _busy = false;
                OnPropertyChanged(nameof(IsBusy));
                Refresh();
            }
        }

        private async Task AnalyzeCrashAsync()
        {
            if (_busy)
                return;

            StatusText = Strings.Diagnostics_Busy;

            try
            {
                CrashExplanation explanation = await Task.Run(() =>
                {
                    List<CrashLogFile> logs = CrashLogCollector.Collect(Paths.RobloxLogs, Paths.Logs);
                    return new CrashExplainer().Analyze(logs);
                });

                if (string.IsNullOrEmpty(explanation.LogSource))
                {
                    CrashTitle = Strings.Diagnostics_Explainer_NoLogs;
                    CrashKnownText = "";
                    CrashExplanationText = "";
                    CrashDetailsText = "";
                    CrashEvidenceText = "";
                    CrashSourceText = "";
                    StatusText = "";
                    return;
                }

                CrashTitle = explanation.Title;
                CrashKnownText = explanation.Known ? Strings.Diagnostics_Explainer_Known : Strings.Diagnostics_Explainer_Unknown;
                CrashExplanationText = explanation.Explanation;

                var details = new List<string>();

                if (explanation.Causes.Count > 0)
                {
                    details.Add(Strings.Diagnostics_Explainer_Causes + ":");
                    details.AddRange(explanation.Causes.Select(x => "  - " + x));
                }

                if (explanation.Suggestions.Count > 0)
                {
                    details.Add("");
                    details.Add(Strings.Diagnostics_Explainer_Suggestions + ":");
                    details.AddRange(explanation.Suggestions.Select(x => "  - " + x));
                }

                CrashDetailsText = string.Join("\n", details);
                CrashEvidenceText = string.IsNullOrEmpty(explanation.Evidence) ? "" : Strings.Diagnostics_Explainer_Evidence + ":\n" + ShortenEvidence(explanation.Evidence);
                CrashSourceText = Strings.Diagnostics_Explainer_Source + ": " + explanation.LogSource;
                StatusText = "";
            }
            catch (Exception ex)
            {
                StatusText = ex.Message;
            }
        }

        private void Cancel()
        {
            _cancelSource?.Cancel();
        }

        private void SetProgress(string message)
        {
            if (!System.Windows.Application.Current.Dispatcher.CheckAccess())
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() => SetProgress(message));
                return;
            }

            ProgressText = message;
            ProgressValue = Math.Min(90, ProgressValue + 5);
        }

        private async Task StartDiagnosisAsync()
        {
            if (_busy)
                return;

            RefreshSuspects();
            List<ConfigSuspect> suspects = DiagnosticApp.CollectSuspects();

            if (suspects.Count == 0)
            {
                StatusText = Strings.Diagnostics_Culprit_NothingToTest;
                return;
            }

            if (Utilities.IsRobloxRunning())
            {
                StatusText = Strings.Diagnostics_Culprit_RobloxRunning;
                return;
            }

            if (Frontend.ShowMessageBox(Strings.Diagnostics_Culprit_Confirm, System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes)
                return;

            _busy = true;
            OnPropertyChanged(nameof(IsBusy));
            CanRestore = false;
            CanApplyFix = false;
            DiagnosisSummary = "";
            DiagnosisDetailsText = "";
            FixSummary = "";
            FixChangesText = "";
            FixStatusText = "";
            _lastProposal = null;
            ProgressValue = 0;
            ProgressText = "";

            try
            {
                StatusText = Strings.Diagnostics_Busy;
                BackupResult backup = await Task.Run(() => _backups.CreateBackup("before-diagnosis"));

                if (!backup.Success)
                {
                    StatusText = backup.Message;
                    return;
                }

                _cancelSource = new CancellationTokenSource();
                var launcher = new ProcessTrialLauncher(message => App.Logger.WriteLine("Diagnostics::Trial", message));
                var finder = new CulpritFinder(launcher.LaunchAsync, SetProgress);

                CulpritReport report = await finder.RunAsync(suspects, _cancelSource.Token);
                ApplyReport(report);
                StatusText = report.Summary;
                ProgressValue = 100;
            }
            catch (Exception ex)
            {
                StatusText = ex.Message;
                App.Logger.WriteException("DiagnosticsViewModel::StartDiagnosis", ex);
            }
            finally
            {
                _cancelSource?.Dispose();
                _cancelSource = null;
                _busy = false;
                OnPropertyChanged(nameof(IsBusy));
                ProgressText = "";
                RefreshBackups();
                RefreshSuspects();
            }
        }

        private void ApplyReport(CulpritReport report)
        {
            DiagnosisSummary = report.Summary;

            var lines = new List<string>();
            lines.Add(Strings.Diagnostics_Culprit_Confirmed + ": " + FormatSuspects(report.Confirmed));

            if (report.Suspects.Count > 0)
                lines.Add(Strings.Diagnostics_Culprit_Suspects + ": " + FormatSuspects(report.Suspects));

            lines.Add(Strings.Diagnostics_Culprit_RuledOut + ": " + report.RuledOut.Count);
            DiagnosisDetailsText = string.Join("\n", lines);

            List<ConfigSuspect> fixTargets;

            if (report.Status == DiagnosisStatus.Confirmed && report.Confirmed.Count > 0)
                fixTargets = report.Confirmed;
            else if (report.Status == DiagnosisStatus.ConfirmedCombination && (report.Confirmed.Count + report.Suspects.Count) > 0)
                fixTargets = report.Confirmed.Concat(report.Suspects).ToList();
            else
                fixTargets = new List<ConfigSuspect>();

            if (fixTargets.Count > 0)
            {
                FixProposal proposal = _autoFix.CreateProposal(fixTargets);
                _lastProposal = proposal;
                FixSummary = proposal.Summary;
                FixChangesText = string.Join("\n", proposal.Changes.Select(x => "  - " + x.Description));
                CanApplyFix = proposal.Changes.Count > 0;
            }
            else
            {
                _lastProposal = null;
                FixSummary = Strings.Diagnostics_Fix_NothingConfirmed;
                FixChangesText = "";
                CanApplyFix = false;
            }
        }

        private async Task ApplyFixAsync()
        {
            if (_busy || _lastProposal is null || _lastProposal.Changes.Count == 0)
                return;

            string message = Strings.Diagnostics_Fix_Confirm + "\n\n" + FixChangesText;

            if (Frontend.ShowMessageBox(message, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes)
                return;

            FixProposal proposal = _lastProposal;

            _busy = true;
            OnPropertyChanged(nameof(IsBusy));
            CanApplyFix = false;
            CanRestore = false;
            ProgressValue = 0;
            StatusText = Strings.Diagnostics_Busy;

            try
            {
                AutoFixResult result = await Task.Run(() => _autoFix.ApplyFix(proposal));

                if (!result.Success || result.Record is null)
                {
                    StatusText = result.Message;
                    FixStatusText = result.Message;
                    return;
                }

                DiagnosticApp.ReloadConfigInMemory();
                FixStatusText = result.Message;

                if (Utilities.IsRobloxRunning())
                {
                    FixStatusText = Strings.Diagnostics_Fix_Inconclusive;
                    StatusText = FixStatusText;
                    return;
                }

                _cancelSource = new CancellationTokenSource();
                var launcher = new ProcessTrialLauncher(log => App.Logger.WriteLine("Diagnostics::Verify", log));
                var finder = new CulpritFinder(launcher.LaunchAsync, SetProgress);
                List<ConfigSuspect> remaining = DiagnosticApp.CollectSuspects();

                ProgressText = Strings.Diagnostics_Fix_Verifying;
                CulpritReport verifyReport = await finder.RunAsync(remaining, _cancelSource.Token);

                if (verifyReport.Status == DiagnosisStatus.NoProblemFound)
                {
                    _autoFix.FinalizeVerification(result.Record.Id, true, Strings.Diagnostics_Fix_Verified, out string verifiedMessage);
                    FixStatusText = verifiedMessage;
                    StatusText = verifiedMessage;
                }
                else if (verifyReport.Status == DiagnosisStatus.Inconclusive)
                {
                    FixStatusText = Strings.Diagnostics_Fix_Inconclusive;
                    StatusText = FixStatusText;
                }
                else
                {
                    _autoFix.FinalizeVerification(result.Record.Id, false, Strings.Diagnostics_Fix_FailedRolledBack, out string rolledBackMessage);
                    DiagnosticApp.ReloadConfigInMemory();
                    FixStatusText = rolledBackMessage;
                    StatusText = rolledBackMessage;
                }

                ProgressValue = 100;
                _lastProposal = null;
                FixSummary = "";
                FixChangesText = "";
                CanApplyFix = false;
            }
            catch (Exception ex)
            {
                StatusText = ex.Message;
                App.Logger.WriteException("DiagnosticsViewModel::ApplyFix", ex);
            }
            finally
            {
                _cancelSource?.Dispose();
                _cancelSource = null;
                _busy = false;
                OnPropertyChanged(nameof(IsBusy));
                ProgressText = "";
                Refresh();
            }
        }

        private async Task UndoFixAsync()
        {
            if (_busy)
                return;

            FixRecord? record = _autoFix.GetHistory()
                .OrderByDescending(x => x.CreatedUtc)
                .FirstOrDefault(x => x.Status == FixStatus.Applied || x.Status == FixStatus.Verified);

            if (record is null)
            {
                StatusText = Strings.Diagnostics_Fix_NoUndo;
                return;
            }

            if (Frontend.ShowMessageBox(Strings.Diagnostics_Fix_UndoConfirm, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes)
                return;

            _busy = true;
            OnPropertyChanged(nameof(IsBusy));
            StatusText = Strings.Diagnostics_Busy;

            try
            {
                var undoResult = await Task.Run(() =>
                {
                    bool ok = _autoFix.UndoFix(record.Id, out string undoMessage);
                    return (ok, undoMessage);
                });

                if (undoResult.ok)
                    DiagnosticApp.ReloadConfigInMemory();

                StatusText = undoResult.undoMessage;
                FixStatusText = undoResult.undoMessage;
            }
            catch (Exception ex)
            {
                StatusText = ex.Message;
            }
            finally
            {
                _busy = false;
                OnPropertyChanged(nameof(IsBusy));
                Refresh();
            }
        }

        private static string FormatSuspects(IReadOnlyCollection<ConfigSuspect> suspects)
        {
            if (suspects.Count == 0)
                return Strings.Diagnostics_None;

            var names = suspects.Take(4).Select(x => x.Kind == SuspectKind.FastFlag ? x.Name : x.Name).ToList();
            string text = string.Join(", ", names);

            if (suspects.Count > names.Count)
                text += $" +{suspects.Count - names.Count} more";

            return text;
        }

        private static string ShortenEvidence(string evidence)
        {
            string[] lines = evidence.Split('\n').Where(x => !string.IsNullOrWhiteSpace(x)).TakeLast(6).ToArray();
            string text = string.Join("\n", lines);

            return text.Length <= 600 ? text : text[..600] + "...";
        }
        private static string ReasonLabel(string reason)
        {
            return reason switch
            {
                "manual" => Strings.Diagnostics_Backup_Reason_Manual,
                "before-diagnosis" => Strings.Diagnostics_Backup_Reason_BeforeDiagnosis,
                "before-fix" => Strings.Diagnostics_Backup_Reason_BeforeFix,
                "before-restore" => Strings.Diagnostics_Backup_Reason_BeforeRestore,
                "before-undo" => Strings.Diagnostics_Backup_Reason_BeforeUndo,
                "auto-rollback" => Strings.Diagnostics_Backup_Reason_AutoRollback,
                "working" => Strings.Diagnostics_Backup_Reason_Working,
                _ => reason
            };
        }


    }
}
