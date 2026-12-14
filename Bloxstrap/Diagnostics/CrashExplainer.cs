using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Bloxstrap.Diagnostics
{
    public static class CrashLogCollector
    {
        public static List<CrashLogFile> Collect(string? robloxLogsDir, string? goldstrapLogsDir, int maxRobloxLogs = 6, int maxGoldstrapLogs = 2)
        {
            var files = new List<CrashLogFile>();

            AddLogs(files, robloxLogsDir, "*.log", maxRobloxLogs, 200_000, true);
            AddLogs(files, goldstrapLogsDir, "*.log", maxGoldstrapLogs, 100_000, false);

            return files;
        }

        private static void AddLogs(List<CrashLogFile> files, string? directory, string pattern, int maxCount, int tailBytes, bool isRoblox)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return;

            IEnumerable<FileInfo> logs;

            try
            {
                logs = new DirectoryInfo(directory).GetFiles(pattern)
                    .OrderByDescending(x => x.LastWriteTimeUtc)
                    .Take(maxCount)
                    .ToList();
            }
            catch (Exception)
            {
                return;
            }

            foreach (FileInfo log in logs)
            {
                try
                {
                    using var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    long start = Math.Max(0, stream.Length - tailBytes);
                    stream.Seek(start, SeekOrigin.Begin);

                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    string content = reader.ReadToEnd();

                    files.Add(new CrashLogFile
                    {
                        Name = log.Name,
                        Content = content,
                        IsRobloxLog = isRoblox,
                        LastWriteTimeUtc = log.LastWriteTimeUtc
                    });
                }
                catch (Exception)
                {
                }
            }
        }
    }

    public class CrashExplainer
    {
        private class Rule
        {
            public string Id { get; init; } = "";
            public string Title { get; init; } = "";
            public string Explanation { get; init; } = "";
            public string[] Causes { get; init; } = Array.Empty<string>();
            public string[] Suggestions { get; init; } = Array.Empty<string>();
            public string[] Patterns { get; init; } = Array.Empty<string>();
            public bool ConfigRelated { get; init; }
        }

        private static readonly Rule[] Rules =
        {
            new Rule
            {
                Id = "fastflags_invalid",
                Title = "The FastFlag settings file could not be read",
                Explanation = "Goldstrap found a problem with ClientAppSettings.json, the file that holds your FastFlags.",
                Causes = new[] { "A FastFlag was edited and the file is no longer valid JSON.", "A custom FastFlag has an invalid value." },
                Suggestions = new[] { "Open the FastFlags page and remove the last FastFlag you added.", "Restore a backup from the Backups section.", "Run Culprit Finder to test your FastFlags." },
                Patterns = new[] { @"ClientAppSettings\.json", @"not valid|invalid json|JsonReaderException|JsonException|Failed to load!" },
                ConfigRelated = true
            },
            new Rule
            {
                Id = "access_denied",
                Title = "Windows blocked a file",
                Explanation = "Roblox or Goldstrap was not allowed to read or write a file it needs.",
                Causes = new[] { "Antivirus or Windows Security is blocking the file.", "The Goldstrap or Roblox folder has wrong permissions.", "Another program is using the file." },
                Suggestions = new[] { "Allow Goldstrap and Roblox in your antivirus.", "Close other programs that may lock the Roblox folder.", "Try again." },
                Patterns = new[] { @"UnauthorizedAccessException|Access to the path .* is denied|Access is denied|0x80070005" },
                ConfigRelated = false
            },
            new Rule
            {
                Id = "disk_space",
                Title = "Not enough free disk space",
                Explanation = "The drive does not have enough free space to download or start Roblox.",
                Causes = new[] { "The drive is full.", "Roblox needs to download an update." },
                Suggestions = new[] { "Free some disk space and try again." },
                Patterns = new[] { @"NotEnoughSpace|There is not enough space|not enough space|0x80070070" },
                ConfigRelated = false
            },
            new Rule
            {
                Id = "network",
                Title = "Network connection problem",
                Explanation = "Goldstrap could not reach the Roblox servers.",
                Causes = new[] { "The internet connection is down or unstable.", "A firewall, VPN or DNS setting is blocking the connection.", "Roblox servers may be temporarily unavailable." },
                Suggestions = new[] { "Check your internet connection and try again.", "Try turning off your VPN or changing your DNS.", "If it keeps happening, check the Roblox status page." },
                Patterns = new[] { @"Failed to contact clientsettingscdn|Unable to connect|No such host is known|The remote name could not be resolved|Unable to download|Name or service not known" },
                ConfigRelated = false
            },
            new Rule
            {
                Id = "dll_missing",
                Title = "A Windows file needed by Roblox is missing",
                Explanation = "Roblox tried to start but Windows reported a missing or broken system file.",
                Causes = new[] { "A Roblox file did not download correctly.", "Windows or the .NET runtime is missing files.", "Antivirus removed a file." },
                Suggestions = new[] { "Turn on Force Roblox reinstallation on the Deployment page, then launch Roblox.", "Check your antivirus quarantine list.", "Update Windows." },
                Patterns = new[] { @"0xc0000135|0xc000007b|DLL load failed|The code execution cannot proceed because .* was not found|mfplat\.dll" },
                ConfigRelated = false
            },
            new Rule
            {
                Id = "graphics_driver",
                Title = "Graphics or rendering problem",
                Explanation = "Roblox reported a problem with the graphics renderer or GPU driver.",
                Causes = new[] { "The GPU driver is old or broken.", "A rendering FastFlag is forcing an unsupported graphics mode.", "The graphics card does not support the selected mode." },
                Suggestions = new[] { "Update your graphics driver.", "Set the rendering mode back to Default in the Mods or FastFlags page.", "Run Culprit Finder to test graphics FastFlags." },
                Patterns = new[] { @"(D3D11|Vulkan|OpenGL|DXGI_ERROR|device removed|renderer).{0,200}(crash|error|fail|not supported|removed|lost)", @"(crash|error|fail|not supported|removed|lost).{0,200}(D3D11|Vulkan|OpenGL|DXGI_ERROR)" },
                ConfigRelated = true
            },
            new Rule
            {
                Id = "corrupt_install",
                Title = "Roblox files look damaged",
                Explanation = "A Roblox package or file failed a check while Goldstrap was preparing it.",
                Causes = new[] { "A download was interrupted.", "A disk or network error damaged a file.", "A mod file conflicts with the current Roblox version." },
                Suggestions = new[] { "Turn on Force Roblox reinstallation on the Deployment page, then launch Roblox.", "Run Culprit Finder to test your mods." },
                Patterns = new[] { @"hash mismatch|checksum|corrupt|Failed to extract|Unsafe path in archive|does not match" },
                ConfigRelated = true
            },
            new Rule
            {
                Id = "roblox_update",
                Title = "Roblox version problem",
                Explanation = "Roblox reported that the installed version is not the one it expected.",
                Causes = new[] { "Roblox updated in the background.", "A custom channel is selected that does not have this version.", "The channel setting needs a reset." },
                Suggestions = new[] { "Set the Channel back to production on the Deployment page.", "Launch Roblox again so Goldstrap can repair the installation." },
                Patterns = new[] { @"version mismatch|update is required|is outdated|version does not match|InvalidChannelException" },
                ConfigRelated = false
            },
            new Rule
            {
                Id = "roblox_crash",
                Title = "Roblox crashed",
                Explanation = "The Roblox client closed because of a crash.",
                Causes = new[] { "A FastFlag or mod is incompatible with this Roblox version.", "The graphics driver crashed.", "A Roblox or Windows file is damaged." },
                Suggestions = new[] { "Run Culprit Finder to test your FastFlags and mods.", "Restore your last known working backup from the Backups section.", "Update your graphics driver." },
                Patterns = new[] { @"Fatal error|Roblox has crashed|Crash dump|0xc0000005|ACCESS_VIOLATION|Exception code" },
                ConfigRelated = true
            }
        };

        private static readonly Regex SessionStampRegex = new(@"_(\d{8}T\d{6}Z)_", RegexOptions.CultureInvariant);

        public CrashExplanation Analyze(IReadOnlyList<CrashLogFile> files)
        {
            var explanation = new CrashExplanation();

            if (files.Count == 0)
                return explanation;

            CrashLogFile primary = SelectPrimary(files);
            explanation.LogSource = primary.Name;

            List<CrashLogFile> scope = BuildSessionScope(primary, files);

            foreach (Rule rule in Rules)
            {
                bool allMatch = rule.Patterns.All(pattern =>
                    scope.Any(file => Regex.IsMatch(file.Content, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));

                if (!allMatch)
                    continue;

                explanation.RuleId = rule.Id;
                explanation.Known = true;
                explanation.Title = rule.Title;
                explanation.Explanation = rule.Explanation;
                explanation.Causes = rule.Causes.ToList();
                explanation.Suggestions = rule.Suggestions.ToList();
                explanation.ConfigRelated = rule.ConfigRelated;
                explanation.Evidence = ExtractEvidence(scope, rule.Patterns);
                return explanation;
            }

            explanation.RuleId = "unknown";
            explanation.Known = false;
            explanation.Title = "Unknown error";
            explanation.Explanation = "Goldstrap does not have an explanation for this log yet.";
            explanation.Causes = new List<string>();
            explanation.Suggestions = new List<string>
            {
                "Open the log file if you want to share it with support.",
                "You can still run Culprit Finder to test your FastFlags and mods."
            };
            explanation.Evidence = ExtractTail(primary.Content);
            explanation.ConfigRelated = true;

            return explanation;
        }

        private static CrashLogFile SelectPrimary(IReadOnlyList<CrashLogFile> files)
        {
            CrashLogFile? playerLog = files
                .Where(x => x.IsRobloxLog && !IsCrashHandlerLog(x.Name))
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .FirstOrDefault();

            if (playerLog is not null)
                return playerLog;

            CrashLogFile? robloxLog = files
                .Where(x => x.IsRobloxLog)
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .FirstOrDefault();

            if (robloxLog is not null)
                return robloxLog;

            return files.OrderByDescending(x => x.LastWriteTimeUtc).First();
        }

        private static List<CrashLogFile> BuildSessionScope(CrashLogFile primary, IReadOnlyList<CrashLogFile> files)
        {
            var scope = new List<CrashLogFile> { primary };

            if (primary.IsRobloxLog)
            {
                foreach (CrashLogFile file in files)
                {
                    if (file == primary || !file.IsRobloxLog || !IsCrashHandlerLog(file.Name))
                        continue;

                    if (IsSameSession(primary, file))
                        scope.Add(file);
                }
            }

            CrashLogFile? newestGoldstrap = files
                .Where(x => !x.IsRobloxLog)
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .FirstOrDefault();

            if (newestGoldstrap is not null && !scope.Contains(newestGoldstrap))
            {
                bool noRobloxLogs = files.All(x => !x.IsRobloxLog);
                bool closeInTime = primary.LastWriteTimeUtc != DateTime.MinValue
                    && newestGoldstrap.LastWriteTimeUtc != DateTime.MinValue
                    && Math.Abs((newestGoldstrap.LastWriteTimeUtc - primary.LastWriteTimeUtc).TotalMinutes) <= 30;

                if (noRobloxLogs || closeInTime)
                    scope.Add(newestGoldstrap);
            }

            return scope;
        }

        private static bool IsCrashHandlerLog(string name)
        {
            return name.Contains("CrashHandler", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSameSession(CrashLogFile first, CrashLogFile second)
        {
            DateTime? firstStamp = ParseSessionStamp(first.Name);
            DateTime? secondStamp = ParseSessionStamp(second.Name);

            if (firstStamp is not null && secondStamp is not null)
                return Math.Abs((firstStamp.Value - secondStamp.Value).TotalSeconds) <= 120;

            return false;
        }

        private static DateTime? ParseSessionStamp(string name)
        {
            Match match = SessionStampRegex.Match(name);

            if (!match.Success)
                return null;

            if (DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out DateTime stamp))
                return stamp;

            return null;
        }

        private static string ExtractEvidence(IReadOnlyList<CrashLogFile> files, string[] patterns)
        {
            var lines = new List<string>();

            foreach (CrashLogFile file in files)
            {
                foreach (string line in file.Content.Split('\n'))
                {
                    string trimmed = line.Trim();

                    if (trimmed.Length == 0)
                        continue;

                    if (patterns.Any(p => Regex.IsMatch(trimmed, p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
                    {
                        lines.Add(Trim(trimmed, 240));

                        if (lines.Count >= 12)
                            return string.Join("\n", lines);
                    }
                }
            }

            return lines.Count > 0 ? string.Join("\n", lines) : ExtractTail(files[0].Content);
        }

        private static string ExtractTail(string content)
        {
            string[] lines = content.Split('\n')
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .TakeLast(12)
                .Select(x => Trim(x, 240))
                .ToArray();

            return string.Join("\n", lines);
        }

        private static string Trim(string value, int max) => value.Length <= max ? value : value[..max] + "...";
    }
}
