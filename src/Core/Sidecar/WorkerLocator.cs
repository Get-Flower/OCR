using System;
using System.Collections.Generic;
using System.IO;

namespace OcrCad.Core.Sidecar
{
    /// <summary>Resolves OcrCad.Worker.exe relative to settings or the adapter directory.</summary>
    public static class WorkerLocator
    {
        public const string ExeName = "OcrCad.Worker.exe";

        public static string Find(string configuredPath, string adapterDirectory)
        {
            string found;
            IReadOnlyList<string> candidates = BuildCandidates(configuredPath, adapterDirectory);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (TryResolve(candidates[i], out found)) return found;
            }

            return candidates.Count > 0 ? candidates[candidates.Count - 1] : null;
        }

        public static IReadOnlyList<string> BuildCandidates(string configuredPath, string adapterDirectory)
        {
            var list = new List<string>();
            if (!string.IsNullOrEmpty(configuredPath)) list.Add(configuredPath.Trim());

            string env = Environment.GetEnvironmentVariable("OCRCAD_WORKER");
            if (!string.IsNullOrEmpty(env)) list.Add(env.Trim());

            if (!string.IsNullOrEmpty(adapterDirectory))
            {
                list.Add(Path.Combine(adapterDirectory, "Worker", ExeName));
                list.Add(Path.Combine(adapterDirectory, "..", "Worker", ExeName));
                list.Add(Path.Combine(adapterDirectory, "..", "..", "Worker", ExeName));
            }

            return list;
        }

        private static bool TryResolve(string candidate, out string resolved)
        {
            resolved = null;
            if (string.IsNullOrEmpty(candidate)) return false;
            try
            {
                string full = Path.GetFullPath(candidate);
                if (Directory.Exists(full)) full = Path.Combine(full, ExeName);
                if (File.Exists(full))
                {
                    resolved = full;
                    return true;
                }
            }
            catch
            {
                // invalid path characters etc.
            }

            return false;
        }
    }
}
