using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Bloxstrap.Diagnostics
{
    public static class SuspectCollector
    {
        public static List<ConfigSuspect> Collect(IReadOnlyDictionary<string, string> fastFlags, string modificationsDir)
        {
            var suspects = new List<ConfigSuspect>();

            foreach (var pair in fastFlags.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                suspects.Add(new ConfigSuspect
                {
                    Kind = SuspectKind.FastFlag,
                    Id = "flag:" + pair.Key,
                    Name = pair.Key,
                    Detail = pair.Value ?? ""
                });
            }

            if (Directory.Exists(modificationsDir))
            {
                foreach (string file in Directory.GetFiles(modificationsDir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    string relative = Path.GetRelativePath(modificationsDir, file);

                    if (relative.Equals(DiagnosticSources.FastFlagRelativeToModifications, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (relative.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (relative.Equals("README.txt", StringComparison.OrdinalIgnoreCase))
                        continue;

                    suspects.Add(new ConfigSuspect
                    {
                        Kind = SuspectKind.ModFile,
                        Id = "mod:" + DiagnosticFileUtil.NormalizeRelative(relative),
                        Name = Path.GetFileName(relative),
                        Detail = relative
                    });
                }
            }

            return suspects;
        }

        public static Dictionary<string, string> ReadFastFlagsFile(string fastFlagFile)
        {
            var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (!File.Exists(fastFlagFile))
                return flags;

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(fastFlagFile));

                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    return flags;

                foreach (JsonProperty property in document.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                        flags[property.Name] = property.Value.GetString() ?? "";
                    else
                        flags[property.Name] = property.Value.GetRawText();
                }
            }
            catch (Exception)
            {
            }

            return flags;
        }

        public static string GetFastFlagsPath(string baseDir)
        {
            return Path.Combine(baseDir, "Modifications", "ClientSettings", "ClientAppSettings.json");
        }
    }
}
