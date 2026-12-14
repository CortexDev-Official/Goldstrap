using System;
using System.Collections.Generic;

namespace Bloxstrap.Diagnostics
{
    public enum SuspectKind
    {
        FastFlag,
        ModFile
    }

    public enum TrialOutcome
    {
        Success,
        LaunchFailed,
        Crashed,
        Inconclusive,
        Cancelled
    }

    public enum DiagnosisStatus
    {
        NoProblemFound,
        Confirmed,
        ConfirmedCombination,
        SuspectOnly,
        EnvironmentIssue,
        Inconclusive
    }

    public enum BackupValidity
    {
        Valid,
        Corrupt
    }

    public enum FixChangeKind
    {
        RemoveFastFlag,
        DisableModFile
    }

    public enum FixStatus
    {
        Applied,
        Verified,
        Failed,
        Reverted
    }

    public class ConfigSuspect
    {
        public SuspectKind Kind { get; set; }
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    public class TrialConfig
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, string> FastFlags { get; set; } = new();
        public List<string> ExcludedModFiles { get; set; } = new();
    }

    public class TrialResult
    {
        public TrialOutcome Outcome { get; set; } = TrialOutcome.Inconclusive;
        public int RobloxPid { get; set; }
        public int ExitCode { get; set; }
        public string Message { get; set; } = "";
        public string LogTail { get; set; } = "";
        public DateTime StartedUtc { get; set; }
        public DateTime FinishedUtc { get; set; }
    }

    public class TrialRecord
    {
        public int Number { get; set; }
        public string Description { get; set; } = "";
        public TrialOutcome Outcome { get; set; }
        public bool ConfirmedFailure { get; set; }
        public double Seconds { get; set; }
    }

    public class CulpritReport
    {
        public DiagnosisStatus Status { get; set; } = DiagnosisStatus.Inconclusive;
        public string Summary { get; set; } = "";
        public List<ConfigSuspect> Confirmed { get; set; } = new();
        public List<ConfigSuspect> Suspects { get; set; } = new();
        public List<ConfigSuspect> RuledOut { get; set; } = new();
        public List<TrialRecord> Trials { get; set; } = new();
        public TrialOutcome LastOutcome { get; set; } = TrialOutcome.Inconclusive;
    }

    public class BackupFileEntry
    {
        public string SourcePath { get; set; } = "";
        public string StoredPath { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
        public bool IsConfig { get; set; }
    }

    public class BackupManifest
    {
        public int SchemaVersion { get; set; } = 1;
        public string Id { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public string Reason { get; set; } = "";
        public string AppVersion { get; set; } = "";
        public List<BackupFileEntry> Files { get; set; } = new();
    }

    public class BackupInfo
    {
        public string Id { get; set; } = "";
        public string Path { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public string Reason { get; set; } = "";
        public BackupValidity Validity { get; set; } = BackupValidity.Valid;
        public string Problem { get; set; } = "";
        public int FileCount { get; set; }
        public int ModFileCount { get; set; }
        public bool IsLastWorking { get; set; }
        public bool IsValid => Validity == BackupValidity.Valid;
    }

    public class BackupResult
    {
        public bool Success { get; set; }
        public BackupInfo? Backup { get; set; }
        public string Message { get; set; } = "";
    }

    public class RestoreResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public string SafetyBackupId { get; set; } = "";
        public bool RolledBack { get; set; }
    }

    public class CrashLogFile
    {
        public string Name { get; set; } = "";
        public string Content { get; set; } = "";
        public bool IsRobloxLog { get; set; }
        public DateTime LastWriteTimeUtc { get; set; }
    }

    public class CrashExplanation
    {
        public string RuleId { get; set; } = "unknown";
        public bool Known { get; set; }
        public string Title { get; set; } = "";
        public string Explanation { get; set; } = "";
        public List<string> Causes { get; set; } = new();
        public List<string> Suggestions { get; set; } = new();
        public string Evidence { get; set; } = "";
        public string LogSource { get; set; } = "";
        public bool ConfigRelated { get; set; }
    }

    public class FixChange
    {
        public FixChangeKind Kind { get; set; }
        public string Key { get; set; } = "";
        public string Description { get; set; } = "";
    }

    public class FixProposal
    {
        public string Id { get; set; } = "";
        public string Summary { get; set; } = "";
        public List<FixChange> Changes { get; set; } = new();
    }

    public class FixRecord
    {
        public string Id { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public FixStatus Status { get; set; }
        public string Summary { get; set; } = "";
        public List<FixChange> Changes { get; set; } = new();
        public Dictionary<string, string> RemovedFastFlags { get; set; } = new();
        public List<string> DisabledModFiles { get; set; } = new();
        public string DisabledFolder { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public class FixHistory
    {
        public List<FixRecord> Records { get; set; } = new();
    }

    public class AutoFixResult
    {
        public bool Success { get; set; }
        public FixRecord? Record { get; set; }
        public string Message { get; set; } = "";
    }

    public class BackupSource
    {
        public string RelativePath { get; set; } = "";
        public string FullPath { get; set; } = "";
        public bool IsConfig { get; set; }
        public bool IsModFile { get; set; }
    }

    public class LastWorkingPointerData
    {
        public string BackupId { get; set; } = "";
        public string Fingerprint { get; set; } = "";
        public DateTime MarkedUtc { get; set; }
    }

    public class RestoreMarkerData
    {
        public string TargetBackupId { get; set; } = "";
        public string SafetyBackupId { get; set; } = "";
        public DateTime StartedUtc { get; set; }
    }
}
