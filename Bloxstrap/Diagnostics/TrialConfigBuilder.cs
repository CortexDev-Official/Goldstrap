using System.Collections.Generic;
using System.Linq;

namespace Bloxstrap.Diagnostics
{
    public static class TrialConfigBuilder
    {
        public static TrialConfig Build(IReadOnlyList<ConfigSuspect> allSuspects, IReadOnlyList<ConfigSuspect> enabledSuspects)
        {
            var enabledIds = new HashSet<string>(enabledSuspects.Select(x => x.Id));
            var config = new TrialConfig();

            foreach (ConfigSuspect suspect in allSuspects)
            {
                if (suspect.Kind == SuspectKind.FastFlag)
                {
                    if (enabledIds.Contains(suspect.Id))
                        config.FastFlags[suspect.Name] = suspect.Detail;
                }
                else if (suspect.Kind == SuspectKind.ModFile)
                {
                    if (!enabledIds.Contains(suspect.Id))
                        config.ExcludedModFiles.Add(suspect.Detail);
                }
            }

            return config;
        }
    }
}
