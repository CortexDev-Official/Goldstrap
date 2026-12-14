using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Bloxstrap.Diagnostics
{
    public class BackupService
    {
        public const int SchemaVersion = 1;
        public const int MaxBackups = 15;

        private const string StagingFolder = ".staging";
        private const string ManifestFile = "manifest.json";
        private const string FilesFolder = "files";
        private const string PointerFile = "last-working.json";
        private const string RestoreMarkerDataFile = "restore-in-progress.json";

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private readonly object _gate = new();
        private readonly string _baseDir;
        private readonly string _backupRoot;
        private readonly Func<IReadOnlyList<BackupSource>> _sourceProvider;
        private readonly Func<DateTime> _clock;
        private readonly Action<string>? _log;
        private readonly string _appVersion;

        public BackupService(string baseDir, string backupRoot, Func<IReadOnlyList<BackupSource>>? sourceProvider = null, Func<DateTime>? clock = null, Action<string>? log = null, string appVersion = "")
        {
            _baseDir = Path.GetFullPath(baseDir);
            _backupRoot = Path.GetFullPath(backupRoot);
            _sourceProvider = sourceProvider ?? (() => DiagnosticSources.Collect(_baseDir));
            _clock = clock ?? (() => DateTime.UtcNow);
            _log = log;
            _appVersion = appVersion;
        }

        public string BackupRoot => _backupRoot;

        public BackupResult CreateBackup(string reason)
        {
            lock (_gate)
                return CreateBackupCore(reason);
        }

        public BackupResult MarkKnownGood()
        {
            lock (_gate)
            {
                string fingerprint = ComputeFingerprint();
                LastWorkingPointerData? pointer = ReadPointer();

                if (pointer is not null && pointer.Fingerprint == fingerprint && ValidateBackupDir(pointer.BackupId.Length > 0 ? FindBackupDirectory(pointer.BackupId) : null)?.IsValid == true)
                    return new BackupResult { Success = true, Backup = GetBackup(pointer.BackupId), Message = "Last known working configuration is already saved" };

                BackupResult result = CreateBackupCore("working");

                if (!result.Success || result.Backup is null)
                    return result;

                var newPointer = new LastWorkingPointerData
                {
                    BackupId = result.Backup.Id,
                    Fingerprint = fingerprint,
                    MarkedUtc = _clock()
                };

                DiagnosticFileUtil.WriteAllTextAtomic(Path.Combine(_backupRoot, PointerFile), JsonSerializer.Serialize(newPointer, JsonOptions));

                return result;
            }
        }

        public string? GetLastWorkingId()
        {
            LastWorkingPointerData? pointer = ReadPointer();

            if (pointer is null || string.IsNullOrEmpty(pointer.BackupId))
                return null;

            string? dir = FindBackupDirectory(pointer.BackupId);
            BackupInfo? info = ValidateBackupDir(dir);

            return info is not null && info.IsValid ? info.Id : null;
        }

        public List<BackupInfo> ListBackups()
        {
            var backups = new List<BackupInfo>();

            if (!Directory.Exists(_backupRoot))
                return backups;

            string? lastWorking = GetLastWorkingId();

            foreach (string dir in Directory.GetDirectories(_backupRoot))
            {
                string name = Path.GetFileName(dir);

                if (name.Equals(StagingFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                BackupInfo? info = ValidateBackupDir(dir);

                if (info is null)
                    continue;

                info.IsLastWorking = lastWorking is not null && info.Id == lastWorking;
                backups.Add(info);
            }

            return backups.OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id, StringComparer.Ordinal).ToList();
        }

        public BackupInfo? GetBackup(string id)
        {
            return ValidateBackupDir(FindBackupDirectory(id));
        }

        public BackupInfo? ValidateBackup(string id)
        {
            BackupInfo? info = ValidateBackupDir(FindBackupDirectory(id));

            if (info is not null && GetLastWorkingId() == info.Id)
                info.IsLastWorking = true;

            return info;
        }

        public RestoreResult RestoreBackup(string id)
        {
            lock (_gate)
            {
                string? dir = FindBackupDirectory(id);
                BackupInfo? info = ValidateBackupDir(dir);

                if (info is null || dir is null)
                    return new RestoreResult { Success = false, Message = "Backup was not found or is damaged. Nothing was changed." };

                if (!info.IsValid)
                    return new RestoreResult { Success = false, Message = $"Backup is damaged: {info.Problem}. Nothing was changed." };

                BackupManifest manifest = ReadManifest(dir)!;

                BackupResult safety = CreateBackupCore("before-restore", info.Id);

                if (!safety.Success || safety.Backup is null)
                    return new RestoreResult { Success = false, Message = "Could not create a safety backup, so the restore was cancelled." };

                string safetyDir = FindBackupDirectory(safety.Backup.Id)!;
                BackupManifest safetyManifest = ReadManifest(safetyDir)!;

                var marker = new RestoreMarkerData
                {
                    TargetBackupId = info.Id,
                    SafetyBackupId = safety.Backup.Id,
                    StartedUtc = _clock()
                };

                string markerPath = Path.Combine(_backupRoot, RestoreMarkerDataFile);
                DiagnosticFileUtil.WriteAllTextAtomic(markerPath, JsonSerializer.Serialize(marker, JsonOptions));

                try
                {
                    ApplyManifest(dir, manifest);
                    File.Delete(markerPath);

                    return new RestoreResult
                    {
                        Success = true,
                        SafetyBackupId = safety.Backup.Id,
                        Message = $"Restored backup {info.Id}. A safety backup was saved before restoring."
                    };
                }
                catch (Exception ex)
                {
                    _log?.Invoke($"Restore failed, rolling back: {ex.Message}");

                    bool rolledBack = false;

                    try
                    {
                        ApplyManifest(safetyDir, safetyManifest);
                        rolledBack = true;
                        File.Delete(markerPath);
                    }
                    catch (Exception rollbackEx)
                    {
                        _log?.Invoke($"Rollback failed: {rollbackEx.Message}");
                    }

                    return new RestoreResult
                    {
                        Success = false,
                        RolledBack = rolledBack,
                        SafetyBackupId = safety.Backup.Id,
                        Message = rolledBack
                            ? "Restore failed, so your previous configuration was put back."
                            : "Restore failed and the rollback also failed. Goldstrap will retry the rollback on next start."
                    };
                }
            }
        }

        public string RecoverPendingOperations()
        {
            lock (_gate)
            {
                var messages = new List<string>();

                string stagingRoot = Path.Combine(_backupRoot, StagingFolder);

                if (Directory.Exists(stagingRoot))
                {
                    foreach (string dir in Directory.GetDirectories(stagingRoot))
                    {
                        try
                        {
                            Directory.Delete(dir, true);
                            messages.Add("Removed unfinished backup staging folder");
                        }
                        catch (Exception ex)
                        {
                            messages.Add($"Could not remove staging folder: {ex.Message}");
                        }
                    }
                }

                string markerPath = Path.Combine(_backupRoot, RestoreMarkerDataFile);

                if (File.Exists(markerPath))
                {
                    try
                    {
                        RestoreMarkerData? marker = JsonSerializer.Deserialize<RestoreMarkerData>(File.ReadAllText(markerPath));

                        if (marker is not null && !string.IsNullOrEmpty(marker.SafetyBackupId))
                        {
                            string? safetyDir = FindBackupDirectory(marker.SafetyBackupId);
                            BackupManifest? manifest = safetyDir is null ? null : ReadManifest(safetyDir);

                            if (safetyDir is not null && manifest is not null)
                            {
                                ApplyManifest(safetyDir, manifest);
                                File.Delete(markerPath);
                                messages.Add("Rolled back an interrupted restore");
                            }
                            else
                            {
                                messages.Add("Interrupted restore marker points to a missing safety backup");
                            }
                        }
                        else
                        {
                            File.Delete(markerPath);
                            messages.Add("Removed an invalid restore marker");
                        }
                    }
                    catch (Exception ex)
                    {
                        messages.Add($"Could not recover interrupted restore: {ex.Message}");
                    }
                }

                return string.Join("; ", messages);
            }
        }

        private BackupResult CreateBackupCore(string reason, string? extraProtectedId = null)
        {
            string? staging = null;

            try
            {
                Directory.CreateDirectory(_backupRoot);

                DateTime now = _clock();
                string id = $"{now:yyyyMMdd-HHmmss}_{Sanitize(reason)}_{Guid.NewGuid().ToString("N")[..8]}";
                staging = Path.Combine(_backupRoot, StagingFolder, id);
                string finalDir = Path.Combine(_backupRoot, id);

                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);

                Directory.CreateDirectory(Path.Combine(staging, FilesFolder));

                var manifest = new BackupManifest
                {
                    SchemaVersion = SchemaVersion,
                    Id = id,
                    CreatedUtc = now,
                    Reason = reason,
                    AppVersion = _appVersion
                };

                foreach (BackupSource source in _sourceProvider())
                {
                    if (!File.Exists(source.FullPath))
                        continue;

                    string group = source.IsConfig ? "config" : "mods";
                    string storedRel = group + "/" + DiagnosticFileUtil.NormalizeRelative(source.RelativePath);
                    string storedPath = Path.Combine(staging, FilesFolder, storedRel.Replace('/', Path.DirectorySeparatorChar));

                    Directory.CreateDirectory(Path.GetDirectoryName(storedPath)!);
                    File.Copy(source.FullPath, storedPath, true);

                    manifest.Files.Add(new BackupFileEntry
                    {
                        SourcePath = DiagnosticFileUtil.NormalizeRelative(source.RelativePath),
                        StoredPath = "files/" + storedRel,
                        Size = new FileInfo(storedPath).Length,
                        Sha256 = DiagnosticFileUtil.Sha256Hex(storedPath),
                        IsConfig = source.IsConfig
                    });
                }

                File.WriteAllText(Path.Combine(staging, ManifestFile), JsonSerializer.Serialize(manifest, JsonOptions));

                Directory.CreateDirectory(_backupRoot);
                Directory.Move(staging, finalDir);
                staging = null;

                PruneOldBackups(extraProtectedId);

                BackupInfo? info = ValidateBackupDir(finalDir);
                _log?.Invoke($"Created backup {id} ({manifest.Files.Count} files)");

                return new BackupResult
                {
                    Success = true,
                    Backup = info,
                    Message = $"Backup created ({manifest.Files.Count} files)"
                };
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Failed to create backup: {ex.Message}");

                if (staging is not null && Directory.Exists(staging))
                {
                    try
                    {
                        Directory.Delete(staging, true);
                    }
                    catch (Exception)
                    {
                    }
                }

                return new BackupResult { Success = false, Message = $"Failed to create backup: {ex.Message}" };
            }
        }

        private void PruneOldBackups(string? extraProtectedId = null)
        {
            var entries = new List<(string Dir, DateTime Created, string Id)>();

            foreach (string dir in Directory.GetDirectories(_backupRoot))
            {
                string name = Path.GetFileName(dir);

                if (name.Equals(StagingFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                BackupManifest? manifest = ReadManifest(dir);

                if (manifest is null)
                    continue;

                entries.Add((dir, manifest.CreatedUtc, manifest.Id));
            }

            if (entries.Count <= MaxBackups)
                return;

            string? protectedId = GetLastWorkingId();
            int excess = entries.Count - MaxBackups;

            foreach (var entry in entries.OrderBy(x => x.Created))
            {
                if (excess <= 0)
                    break;

                if ((protectedId is not null && entry.Id == protectedId) || (extraProtectedId is not null && entry.Id == extraProtectedId))
                    continue;

                try
                {
                    Directory.Delete(entry.Dir, true);
                    excess--;
                }
                catch (Exception ex)
                {
                    _log?.Invoke($"Could not remove old backup {entry.Id}: {ex.Message}");
                }
            }
        }

        private void ApplyManifest(string backupDir, BackupManifest manifest)
        {
            var backupSourcePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (BackupFileEntry entry in manifest.Files)
            {
                if (string.IsNullOrWhiteSpace(entry.SourcePath) || Path.IsPathRooted(entry.SourcePath))
                    throw new InvalidDataException("Backup manifest contains an invalid path");

                string destination = Path.Combine(_baseDir, entry.SourcePath.Replace('/', Path.DirectorySeparatorChar));

                if (!DiagnosticFileUtil.IsInsideDirectory(_baseDir, destination))
                    throw new InvalidDataException("Backup manifest path escapes the Goldstrap folder");

                string stored = Path.Combine(backupDir, entry.StoredPath.Replace('/', Path.DirectorySeparatorChar));

                if (!DiagnosticFileUtil.IsInsideDirectory(backupDir, stored) || !File.Exists(stored))
                    throw new InvalidDataException($"Backup file is missing: {entry.StoredPath}");

                DiagnosticFileUtil.CopyAtomic(stored, destination);
                backupSourcePaths.Add(DiagnosticFileUtil.NormalizeRelative(entry.SourcePath));
            }

            foreach (BackupSource source in _sourceProvider())
            {
                if (!source.IsModFile || !File.Exists(source.FullPath))
                    continue;

                string normalized = DiagnosticFileUtil.NormalizeRelative(source.RelativePath);

                if (backupSourcePaths.Contains(normalized))
                    continue;

                try
                {
                    File.SetAttributes(source.FullPath, FileAttributes.Normal);
                    File.Delete(source.FullPath);
                }
                catch (Exception ex)
                {
                    _log?.Invoke($"Could not remove extra mod file {normalized}: {ex.Message}");
                }
            }
        }

        private BackupManifest? ReadManifest(string dir)
        {
            try
            {
                string path = Path.Combine(dir, ManifestFile);

                if (!File.Exists(path))
                    return null;

                return JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private BackupInfo? ValidateBackupDir(string? dir)
        {
            if (dir is null || !Directory.Exists(dir))
                return null;

            string name = Path.GetFileName(dir);
            var info = new BackupInfo { Id = name, Path = dir };

            BackupManifest? manifest;

            try
            {
                string manifestPath = Path.Combine(dir, ManifestFile);

                if (!File.Exists(manifestPath))
                    return new BackupInfo { Id = name, Path = dir, Validity = BackupValidity.Corrupt, Problem = "Manifest file is missing" };

                manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath));

                if (manifest is null)
                    return new BackupInfo { Id = name, Path = dir, Validity = BackupValidity.Corrupt, Problem = "Manifest is empty" };
            }
            catch (Exception ex)
            {
                return new BackupInfo { Id = name, Path = dir, Validity = BackupValidity.Corrupt, Problem = "Manifest is unreadable: " + ex.Message };
            }

            if (manifest.SchemaVersion != SchemaVersion)
                return new BackupInfo { Id = name, Path = dir, Validity = BackupValidity.Corrupt, Problem = "Backup format is not supported" };

            if (string.IsNullOrEmpty(manifest.Id))
                manifest.Id = name;

            info.Id = manifest.Id;
            info.CreatedUtc = manifest.CreatedUtc;
            info.Reason = manifest.Reason;
            info.FileCount = manifest.Files.Count;
            info.ModFileCount = manifest.Files.Count(x => !x.IsConfig);

            foreach (BackupFileEntry entry in manifest.Files)
            {
                if (string.IsNullOrWhiteSpace(entry.SourcePath) || Path.IsPathRooted(entry.SourcePath) || IsUnsafeRelative(entry.SourcePath))
                    return Corrupt(info, "Backup contains an unsafe path");

                string stored = Path.Combine(dir, (entry.StoredPath ?? "").Replace('/', Path.DirectorySeparatorChar));

                if (!DiagnosticFileUtil.IsInsideDirectory(dir, stored) || !File.Exists(stored))
                    return Corrupt(info, $"Missing stored file: {entry.SourcePath}");

                var fileInfo = new FileInfo(stored);

                if (fileInfo.Length != entry.Size)
                    return Corrupt(info, $"Size mismatch: {entry.SourcePath}");

                if (!string.Equals(DiagnosticFileUtil.Sha256Hex(stored), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    return Corrupt(info, $"Checksum mismatch: {entry.SourcePath}");
            }

            return info;
        }

        private static BackupInfo Corrupt(BackupInfo info, string problem)
        {
            info.Validity = BackupValidity.Corrupt;
            info.Problem = problem;
            return info;
        }

        private static bool IsUnsafeRelative(string path)
        {
            string normalized = DiagnosticFileUtil.NormalizeRelative(path);
            return normalized.Split('/').Any(segment => segment == "..");
        }

        private string? FindBackupDirectory(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            string direct = Path.Combine(_backupRoot, id);

            if (Directory.Exists(direct) && !Path.GetFileName(direct).Equals(StagingFolder, StringComparison.OrdinalIgnoreCase))
                return direct;

            if (!Directory.Exists(_backupRoot))
                return null;

            foreach (string dir in Directory.GetDirectories(_backupRoot))
            {
                if (Path.GetFileName(dir).Equals(StagingFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                BackupManifest? manifest = ReadManifest(dir);

                if (manifest is not null && manifest.Id == id)
                    return dir;
            }

            return null;
        }

        private LastWorkingPointerData? ReadPointer()
        {
            try
            {
                string path = Path.Combine(_backupRoot, PointerFile);

                if (!File.Exists(path))
                    return null;

                return JsonSerializer.Deserialize<LastWorkingPointerData>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string ComputeFingerprint()
        {
            var lines = new List<string>();

            foreach (BackupSource source in _sourceProvider().OrderBy(x => x.RelativePath, StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(source.FullPath))
                    continue;

                var file = new FileInfo(source.FullPath);
                lines.Add($"{DiagnosticFileUtil.NormalizeRelative(source.RelativePath)}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");
            }

            return DiagnosticFileUtil.Sha256HexOfText(string.Join("\n", lines));
        }

        private static string Sanitize(string value)
        {
            var chars = value.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray();
            string result = new string(chars);
            return result.Length > 24 ? result[..24] : result;
        }

    }
}
