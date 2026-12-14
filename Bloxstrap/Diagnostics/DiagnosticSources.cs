using System;
using System.Collections.Generic;
using System.IO;

namespace Bloxstrap.Diagnostics
{
    public static class DiagnosticSources
    {
        public const string FastFlagRelativeToModifications = @"ClientSettings\ClientAppSettings.json";

        private static readonly string[] ConfigFileNames =
        {
            "Settings.json",
            "State.json",
            "RobloxState.json",
            "Profile.json"
        };

        public static List<BackupSource> Collect(string baseDir)
        {
            var sources = new List<BackupSource>();

            foreach (string name in ConfigFileNames)
            {
                string path = Path.Combine(baseDir, name);

                if (File.Exists(path))
                {
                    sources.Add(new BackupSource
                    {
                        RelativePath = name,
                        FullPath = path,
                        IsConfig = true
                    });
                }
            }

            string modificationsDir = Path.Combine(baseDir, "Modifications");

            if (Directory.Exists(modificationsDir))
            {
                foreach (string file in Directory.GetFiles(modificationsDir, "*", SearchOption.AllDirectories))
                {
                    string relToMods = Path.GetRelativePath(modificationsDir, file);

                    if (relToMods.Equals(FastFlagRelativeToModifications, StringComparison.OrdinalIgnoreCase))
                    {
                        sources.Add(new BackupSource
                        {
                            RelativePath = Path.GetRelativePath(baseDir, file),
                            FullPath = file,
                            IsConfig = true
                        });
                        continue;
                    }

                    if (relToMods.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (relToMods.Equals("README.txt", StringComparison.OrdinalIgnoreCase))
                        continue;

                    sources.Add(new BackupSource
                    {
                        RelativePath = Path.GetRelativePath(baseDir, file),
                        FullPath = file,
                        IsConfig = false,
                        IsModFile = true
                    });
                }
            }

            return sources;
        }
    }
}
