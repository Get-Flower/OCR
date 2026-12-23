using System;
using System.Globalization;

namespace OcrCad.Worker
{
    /// <summary>
    /// OcrCad sidecar process. Hosts rasterization, imaging, OCR and the preview window.
    /// M1 exposes render_ocr (Skia rasterizer + adaptive density); OCR and preview arrive in M3.
    /// </summary>
    internal static class Program
    {
        internal const string WorkerName = "OcrCad.Worker";
        internal const string WorkerVersion = "0.3.0";

        private static int Main(string[] args)
        {
            string pipeName = null;
            string token = null;
            int idleSeconds = 300;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--pipe":
                        pipeName = NextArg(args, ref i);
                        break;
                    case "--token":
                        token = NextArg(args, ref i);
                        break;
                    case "--idle":
                        int.TryParse(NextArg(args, ref i), NumberStyles.Integer, CultureInfo.InvariantCulture, out idleSeconds);
                        break;
                    case "--version":
                        Console.WriteLine(WorkerName + " " + WorkerVersion);
                        return 0;
                }
            }

            if (string.IsNullOrEmpty(pipeName))
            {
                Console.Error.WriteLine("usage: OcrCad.Worker --pipe <name> [--token <token>] [--idle <seconds>]");
                return 2;
            }

            WorkerCancellation.Initialize(token);
            return new PipeServer(pipeName, token, idleSeconds).Run();
        }

        private static string NextArg(string[] args, ref int index)
        {
            if (index + 1 >= args.Length) return null;
            index++;
            return args[index];
        }
    }
}
