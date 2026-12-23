using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using SkiaSharp;

namespace OcrCad.Worker.Ocr
{
    /// <summary>
    /// Tesseract 5 CLI fallback (chi_sim). Used only when RapidOCR cannot be loaded.
    /// Resolves tesseract.exe from OCRCAD_TESSERACT or PATH; missing executable reports a clear error.
    /// </summary>
    public sealed class TesseractEngine
    {
        public OcrEngineResult Recognize(SKBitmap bitmap, string lang)
        {
            var result = new OcrEngineResult { Engine = "tesseract" };
            if (bitmap == null) return result;

            string exe = FindExecutable();
            if (string.IsNullOrEmpty(exe))
            {
                throw new InvalidOperationException("tesseract executable not found (set OCRCAD_TESSERACT or add tesseract to PATH).");
            }

            string temp = Path.Combine(Path.GetTempPath(), "ocrcad-ocr-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (SKImage image = SKImage.FromBitmap(bitmap))
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                using (FileStream fs = File.Create(temp))
                {
                    data.SaveTo(fs);
                }

                string language = SanitizeLanguage(lang);
                string arguments = "\"" + temp + "\" stdout -l " + language + " --psm 6 tsv";
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process process = Process.Start(psi))
                {
                    if (process == null) throw new InvalidOperationException("Failed to start tesseract.");
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(60000))
                    {
                        try { process.Kill(); } catch { }
                        throw new TimeoutException("tesseract timed out.");
                    }

                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException("tesseract exited with code " + process.ExitCode + ": " + error.Trim());
                    }

                    return ParseTsv(output);
                }
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        /// <summary>Restricts the language argument to validated tesseract language tokens (e.g. chi_sim+eng).</summary>
        public static string SanitizeLanguage(string lang)
        {
            if (string.IsNullOrEmpty(lang)) return "chi_sim+eng";
            var tokens = new List<string>();
            foreach (string raw in lang.Split('+'))
            {
                string token = raw.Trim();
                if (token.Length == 0) continue;
                bool valid = true;
                foreach (char c in token)
                {
                    if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                        || c == '_' || c == '-' || c == '.')
                    {
                        continue;
                    }

                    valid = false;
                    break;
                }

                if (valid) tokens.Add(token);
            }

            return tokens.Count == 0 ? "chi_sim+eng" : string.Join("+", tokens);
        }

        /// <summary>Parses tesseract TSV output into line-level boxes with pixel quads.</summary>
        public static OcrEngineResult ParseTsv(string tsv)
        {
            var result = new OcrEngineResult { Engine = "tesseract" };
            if (string.IsNullOrEmpty(tsv)) return result;

            var lines = new Dictionary<string, List<string[]>>();
            var order = new List<string>();
            string[] rows = tsv.Replace("\r", "").Split('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                string row = rows[i];
                if (string.IsNullOrWhiteSpace(row)) continue;
                string[] cols = row.Split('\t');
                if (cols.Length < 12) continue;
                int level;
                if (!int.TryParse(cols[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || level != 5) continue;
                string text = cols[11].Trim();
                if (text.Length == 0) continue;
                string key = cols[1] + "/" + cols[2] + "/" + cols[3] + "/" + cols[4];
                List<string[]> list;
                if (!lines.TryGetValue(key, out list))
                {
                    list = new List<string[]>();
                    lines[key] = list;
                    order.Add(key);
                }

                list.Add(cols);
            }

            for (int k = 0; k < order.Count; k++)
            {
                List<string[]> words = lines[order[k]];
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                double scoreSum = 0;
                var sb = new StringBuilder();
                for (int w = 0; w < words.Count; w++)
                {
                    string[] c = words[w];
                    double left, top, width, height, conf;
                    double.TryParse(c[6], NumberStyles.Float, CultureInfo.InvariantCulture, out left);
                    double.TryParse(c[7], NumberStyles.Float, CultureInfo.InvariantCulture, out top);
                    double.TryParse(c[8], NumberStyles.Float, CultureInfo.InvariantCulture, out width);
                    double.TryParse(c[9], NumberStyles.Float, CultureInfo.InvariantCulture, out height);
                    double.TryParse(c[10], NumberStyles.Float, CultureInfo.InvariantCulture, out conf);
                    if (left < minX) minX = left;
                    if (top < minY) minY = top;
                    if (left + width > maxX) maxX = left + width;
                    if (top + height > maxY) maxY = top + height;
                    scoreSum += Math.Max(0, conf) / 100.0;
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(c[11]);
                }

                result.Boxes.Add(new OcrDetectedBox
                {
                    QuadXy = OcrQuadOrder.Normalize(new double[] { minX, minY, maxX, minY, maxX, maxY, minX, maxY }),
                    Text = sb.ToString().Trim(),
                    Score = words.Count > 0 ? scoreSum / words.Count : 0
                });
            }

            return result;
        }

        private static string FindExecutable()
        {
            string configured = Environment.GetEnvironmentVariable("OCRCAD_TESSERACT");
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;

            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(Path.PathSeparator))
            {
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    string candidate = Path.Combine(dir.Trim('"'), "tesseract.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch
                {
                    // ignore malformed PATH entries
                }
            }

            return null;
        }
    }
}
