using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OcrCad.Core.Json;

namespace OcrCad.Core.Sessions
{
    /// <summary>Session manifest written after OCRTEXT write-back; consumed by OCRTEXT_CLEAN.</summary>
    public sealed class SessionManifest
    {
        public string HostId { get; set; } = "";
        public string DwgPath { get; set; } = "";
        public string SavedAtUtc { get; set; } = "";
        public double WidthUcs { get; set; }
        public double HeightUcs { get; set; }
        public double RegionMinU { get; set; }
        public double RegionMinV { get; set; }
        public List<string> Written { get; } = new List<string>();
        public List<string> Source { get; } = new List<string>();
        public List<string> SourceFingerprints { get; } = new List<string>();
        public int Blocks { get; set; }

        public Dictionary<string, object> ToJson()
        {
            var written = new List<object>();
            for (int i = 0; i < Written.Count; i++) written.Add(Written[i]);
            var source = new List<object>();
            for (int i = 0; i < Source.Count; i++) source.Add(Source[i]);
            var fingerprints = new List<object>();
            for (int i = 0; i < SourceFingerprints.Count; i++) fingerprints.Add(SourceFingerprints[i]);

            return new Dictionary<string, object>
            {
                { "hostId", HostId },
                { "dwgPath", DwgPath },
                { "savedAtUtc", SavedAtUtc },
                {
                    "region", new Dictionary<string, object>
                    {
                        { "minU", RegionMinU },
                        { "minV", RegionMinV },
                        { "width", WidthUcs },
                        { "height", HeightUcs }
                    }
                },
                { "written", written },
                { "source", source },
                { "sourceFingerprints", fingerprints },
                { "blocks", Blocks }
            };
        }

        public static SessionManifest FromJson(Dictionary<string, object> map)
        {
            var manifest = new SessionManifest();
            if (map == null) return manifest;
            manifest.HostId = map.GetString("hostId", "");
            manifest.DwgPath = map.GetString("dwgPath", "");
            manifest.SavedAtUtc = map.GetString("savedAtUtc", "");
            Dictionary<string, object> region = map.GetMap("region");
            if (region != null)
            {
                manifest.RegionMinU = region.GetDouble("minU");
                manifest.RegionMinV = region.GetDouble("minV");
                manifest.WidthUcs = region.GetDouble("width");
                manifest.HeightUcs = region.GetDouble("height");
            }

            ReadStrings(map.GetArray("written"), manifest.Written);
            ReadStrings(map.GetArray("source"), manifest.Source);
            ReadStrings(map.GetArray("sourceFingerprints"), manifest.SourceFingerprints);
            manifest.Blocks = map.GetInt("blocks");
            return manifest;
        }

        private static void ReadStrings(List<object> array, List<string> target)
        {
            if (array == null) return;
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i] != null) target.Add(Convert.ToString(array[i], CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>Stores the last write manifest per host under %APPDATA%\OcrCad\sessions\&lt;HostId&gt;\last_write.json.</summary>
    public static class SessionManifestStore
    {
        public static string DirectoryForHost(string hostId)
        {
            string safe = string.IsNullOrEmpty(hostId) ? "Unknown" : hostId;
            foreach (char c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
            return Path.Combine(OcrCad.Core.Diagnostics.Settings.DefaultSessionsDir, safe);
        }

        public static string LastWritePath(string hostId)
        {
            return Path.Combine(DirectoryForHost(hostId), "last_write.json");
        }

        public static void SaveLast(SessionManifest manifest)
        {
            if (manifest == null) return;
            string path = LastWritePath(manifest.HostId);
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            manifest.SavedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            File.WriteAllText(path, MiniJson.Serialize(manifest.ToJson()));
        }

        public static SessionManifest LoadLast(string hostId)
        {
            string path = LastWritePath(hostId);
            try
            {
                if (!File.Exists(path)) return null;
                var map = MiniJson.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
                return SessionManifest.FromJson(map);
            }
            catch
            {
                return null;
            }
        }

        public static void DeleteLast(string hostId)
        {
            string path = LastWritePath(hostId);
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // a stale manifest only affects diagnostics; cleaning already succeeded
            }
        }
    }
}
