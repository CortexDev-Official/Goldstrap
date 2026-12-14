using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Bloxstrap.Diagnostics
{
    public class DeltaDebugResult<T>
    {
        public List<T> Minimal { get; set; } = new();
        public bool Completed { get; set; } = true;
        public bool TestLimitReached { get; set; }
    }

    public class DeltaDebugger
    {
        public async Task<DeltaDebugResult<T>> MinimizeAsync<T>(IReadOnlyList<T> items, Func<IReadOnlyList<T>, Task<bool>> testFails, CancellationToken token, int maxTests = 50)
        {
            var result = new DeltaDebugResult<T> { Minimal = items.ToList() };
            int testsUsed = 0;

            if (items.Count <= 1)
                return result;

            var current = items.ToList();
            int granularity = 2;

            while (current.Count >= 2)
            {
                token.ThrowIfCancellationRequested();

                List<List<T>> chunks = Split(current, granularity);
                bool reduced = false;

                foreach (List<T> chunk in chunks.OrderByDescending(x => x.Count))
                {
                    if (testsUsed >= maxTests)
                    {
                        result.TestLimitReached = true;
                        result.Completed = false;
                        result.Minimal = current;
                        return result;
                    }

                    testsUsed++;

                    if (await testFails(chunk))
                    {
                        current = chunk;
                        granularity = 2;
                        reduced = true;
                        break;
                    }
                }

                if (reduced)
                    continue;

                foreach (List<T> chunk in chunks)
                {
                    if (testsUsed >= maxTests)
                    {
                        result.TestLimitReached = true;
                        result.Completed = false;
                        result.Minimal = current;
                        return result;
                    }

                    var complement = current.Where(item => !chunk.Contains(item)).ToList();

                    if (complement.Count == 0 || complement.Count == current.Count)
                        continue;

                    testsUsed++;

                    if (await testFails(complement))
                    {
                        current = complement;
                        granularity = Math.Max(granularity - 1, 2);
                        reduced = true;
                        break;
                    }
                }

                if (reduced)
                    continue;

                if (granularity >= current.Count)
                    break;

                granularity = Math.Min(current.Count, granularity * 2);
            }

            result.Minimal = current;
            return result;
        }

        private static List<List<T>> Split<T>(List<T> items, int parts)
        {
            var chunks = new List<List<T>>();
            int count = Math.Min(parts, items.Count);

            for (int i = 0; i < count; i++)
            {
                int start = i * items.Count / count;
                int end = (i + 1) * items.Count / count;

                var chunk = new List<T>();

                for (int j = start; j < end; j++)
                    chunk.Add(items[j]);

                if (chunk.Count > 0)
                    chunks.Add(chunk);
            }

            return chunks;
        }
    }
}
