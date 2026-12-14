using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bloxstrap.Diagnostics
{
    public class AutoFixService
    {
        private readonly string _baseDir;
        private readonly string _modificationsDir;
        private readonly string _fastFlagFile;
        private readonly string _disabledRoot;
        private readonly string _historyFile;
        private readonly BackupService _backups;
        private readonly Func<DateTime> _clock;
        private readonly Action<string>? _log;

        public AutoFixService(string baseDir, string modificationsDir, string fastFlagFile, string disabledRoot, string historyFile, BackupService backups, Func<DateTime>? clock = null, Action<string>? log = null)
        {
            _baseDir = Path.GetFullPath(baseDir);
            _modificationsDir = Path.GetFullPath(modificationsDir);
            _fastFlagFile = Path.GetFullPath(fastFlagFile);
            _disabledRoot = Path.GetFullPath(disabledRoot);
            _historyFile = Path.GetFullPath(historyFile);
            _backups = backups;
            _clock = clock ?? (() => DateTime.UtcNow);
            _log = log;
        }

        public FixProposal CreateProposal(IReadOnlyList<ConfigSuspect> confirmed)
        {
            var proposal = new FixProposal
            {
                Id = Guid.NewGuid().ToString("N")[..8]
            };

            foreach (ConfigSuspect suspect in confirmed)
            {
                if (suspect.Kind == SuspectKind.FastFlag)
                {
                    proposal.Changes.Add(new FixChange
                    {
                        Kind = FixChangeKind.RemoveFastFlag,
                        Key = suspect.Name,
                        Description = $"Remove FastFlag '{suspect.Name}' (current value: {suspect.Detail})"
                    });
                }
                else
                {
                    proposal.Changes.Add(new FixChange
                    {
                        Kind = FixChangeKind.DisableModFile,
                        Key = suspect.Detail,
                        Description = $"Disable mod file '{suspect.Detail}' (it will be moved to the DisabledMods folder and can be restored)"
                    });
                }
            }

            proposal.Summary = proposal.Changes.Count == 0
                ? "Nothing to fix"
                : $"Goldstrap will change only these {proposal.Changes.Count} item(s):";

            return proposal;
        }

        public AutoFixResult ApplyFix(FixProposal proposal)
        {
            if (proposal.Changes.Count == 0)
                return new AutoFixResult { Success = false, Message = "No confirmed problem to fix." };

            BackupResult backup = _backups.CreateBackup("before-fix");

            if (!backup.Success)
                return new AutoFixResult { Success = false, Message = "Could not create a backup, so no changes were made." };

            string recordId = _clock().ToString("yyyyMMdd-HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];
            string disabledFolder = Path.Combine(_disabledRoot, recordId);

            var record = new FixRecord
            {
                Id = recordId,
                CreatedUtc = _clock(),
                Status = FixStatus.Applied,
                Summary = proposal.Summary,
                Changes = proposal.Changes.ToList(),
                DisabledFolder = disabledFolder
            };

            string? originalFastFlagContent = File.Exists(_fastFlagFile) ? File.ReadAllText(_fastFlagFile) : null;
            var movedMods = new List<(string Source, string Destination)>();

            try
            {
                List<FixChange> flagChanges = proposal.Changes.Where(x => x.Kind == FixChangeKind.RemoveFastFlag).ToList();

                if (flagChanges.Count > 0)
                {
                    JsonObject flags = ReadFastFlags();

                    foreach (FixChange change in flagChanges)
                    {
                        if (flags.TryGetPropertyValue(change.Key, out JsonNode? node))
                        {
                            record.RemovedFastFlags[change.Key] = node is null ? "null" : node.ToJsonString();
                            flags.Remove(change.Key);
                        }
                    }

                    WriteFastFlags(flags);
                }

                foreach (FixChange change in proposal.Changes.Where(x => x.Kind == FixChangeKind.DisableModFile))
                {
                    string source = ResolveInsideModifications(change.Key);

                    if (!File.Exists(source))
                    {
                        _log?.Invoke($"Mod file not found, skipping: {change.Key}");
                        continue;
                    }

                    string destination = Path.Combine(disabledFolder, change.Key.Replace('/', Path.DirectorySeparatorChar));

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(source, destination, true);
                    movedMods.Add((source, destination));
                    record.DisabledModFiles.Add(change.Key);
                }

                SaveRecord(record);
                return new AutoFixResult { Success = true, Record = record, Message = "Fix applied." };
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Fix failed, rolling back: {ex.Message}");

                try
                {
                    foreach (var move in movedMods)
                    {
                        if (File.Exists(move.Destination))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(move.Source)!);
                            File.Move(move.Destination, move.Source, true);
                        }
                    }

                    if (originalFastFlagContent is not null && File.Exists(_fastFlagFile))
                        DiagnosticFileUtil.WriteAllTextAtomic(_fastFlagFile, originalFastFlagContent);
                }
                catch (Exception rollbackEx)
                {
                    _log?.Invoke($"Fix rollback problem: {rollbackEx.Message}");
                }

                record.Status = FixStatus.Failed;
                record.Message = "Fix failed and was rolled back: " + ex.Message;
                SaveRecord(record);

                return new AutoFixResult { Success = false, Record = record, Message = record.Message };
            }
        }

        public bool FinalizeVerification(string recordId, bool verified, string message, out string resultMessage)
        {
            FixHistory history = LoadHistory();
            FixRecord? record = history.Records.FirstOrDefault(x => x.Id == recordId);

            if (record is null)
            {
                resultMessage = "Fix record was not found.";
                return false;
            }

            if (verified)
            {
                record.Status = FixStatus.Verified;
                record.Message = message;
                SaveHistory(history);
                resultMessage = message;
                return true;
            }

            BackupResult backup = _backups.CreateBackup("auto-rollback");

            if (!backup.Success)
            {
                record.Message = message + " Automatic undo could not start because a safety backup failed.";
                SaveHistory(history);
                resultMessage = record.Message;
                return false;
            }

            if (UndoCore(record, out string undoMessage))
            {
                record.Status = FixStatus.Failed;
                record.Message = message + " The fix was undone automatically.";
                SaveHistory(history);
                resultMessage = record.Message;
                return false;
            }

            record.Message = message + " Undo failed: " + undoMessage;
            SaveHistory(history);
            resultMessage = record.Message;
            return false;
        }

        public bool UndoFix(string recordId, out string message)
        {
            FixHistory history = LoadHistory();
            FixRecord? record = history.Records.FirstOrDefault(x => x.Id == recordId);

            if (record is null)
            {
                message = "Fix record was not found.";
                return false;
            }

            if (record.Status == FixStatus.Reverted)
            {
                message = "This fix was already undone.";
                return false;
            }

            BackupResult backup = _backups.CreateBackup("before-undo");

            if (!backup.Success)
            {
                message = "Could not create a safety backup, so undo was cancelled.";
                return false;
            }

            if (!UndoCore(record, out message))
            {
                SaveHistory(history);
                return false;
            }

            record.Status = FixStatus.Reverted;
            record.Message = "Undone.";
            SaveHistory(history);
            message = "Fix undone.";
            return true;
        }

        public List<FixRecord> GetHistory()
        {
            return LoadHistory().Records;
        }

        private bool UndoCore(FixRecord record, out string message)
        {
            try
            {
                if (record.RemovedFastFlags.Count > 0 && File.Exists(_fastFlagFile))
                {
                    JsonObject flags = ReadFastFlags();

                    foreach (var pair in record.RemovedFastFlags)
                    {
                        JsonNode? node = pair.Value == "null" ? null : JsonNode.Parse(pair.Value);
                        flags[pair.Key] = node;
                    }

                    WriteFastFlags(flags);
                }

                foreach (string relative in record.DisabledModFiles)
                {
                    string stored = Path.Combine(record.DisabledFolder, relative.Replace('/', Path.DirectorySeparatorChar));
                    string destination = ResolveInsideModifications(relative);

                    if (!File.Exists(stored))
                        continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(stored, destination, true);
                }

                message = "Restored the previous settings.";
                return true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return false;
            }
        }

        private string ResolveInsideModifications(string relative)
        {
            string full = Path.Combine(_modificationsDir, relative.Replace('/', Path.DirectorySeparatorChar));

            if (!DiagnosticFileUtil.IsInsideDirectory(_modificationsDir, full))
                throw new InvalidDataException("Mod path escapes the Modifications folder");

            return full;
        }

        private JsonObject ReadFastFlags()
        {
            if (!File.Exists(_fastFlagFile))
                return new JsonObject();

            string content = File.ReadAllText(_fastFlagFile);

            if (string.IsNullOrWhiteSpace(content))
                return new JsonObject();

            return JsonNode.Parse(content) as JsonObject ?? throw new InvalidDataException("FastFlag file is not valid JSON");
        }

        private void WriteFastFlags(JsonObject flags)
        {
            DiagnosticFileUtil.WriteAllTextAtomic(_fastFlagFile, flags.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        private FixHistory LoadHistory()
        {
            try
            {
                if (!File.Exists(_historyFile))
                    return new FixHistory();

                return JsonSerializer.Deserialize<FixHistory>(File.ReadAllText(_historyFile)) ?? new FixHistory();
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Fix history is unreadable: {ex.Message}");

                try
                {
                    string corruptCopy = _historyFile + ".corrupt";

                    if (!File.Exists(corruptCopy))
                        File.Copy(_historyFile, corruptCopy);
                }
                catch (Exception)
                {
                }

                return new FixHistory();
            }
        }

        private void SaveRecord(FixRecord record)
        {
            FixHistory history = LoadHistory();
            history.Records.RemoveAll(x => x.Id == record.Id);
            history.Records.Add(record);
            SaveHistory(history);
        }

        private void SaveHistory(FixHistory history)
        {
            DiagnosticFileUtil.WriteAllTextAtomic(_historyFile, JsonSerializer.Serialize(history, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
