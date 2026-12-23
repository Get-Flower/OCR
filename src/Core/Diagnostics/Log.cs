using System;
using System.IO;

namespace OcrCad.Core.Diagnostics
{
    public interface ILog
    {
        void Info(string message);
        void Warn(string message);
        void Error(string message);
        void Error(string message, Exception ex);
    }

    /// <summary>Thread-safe append-only log. Never throws; a failed log write must not break a CAD command.</summary>
    public sealed class FileLog : ILog
    {
        private readonly object _sync = new object();
        private readonly string _path;

        public FileLog(string path)
        {
            _path = path;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            }
            catch
            {
                // logging is best effort
            }
        }

        public string FilePath { get { return _path; } }

        public void Info(string message) { Append("INFO ", message); }
        public void Warn(string message) { Append("WARN ", message); }
        public void Error(string message) { Append("ERROR", message); }
        public void Error(string message, Exception ex) { Append("ERROR", message + " :: " + ex); }

        private void Append(string level, string message)
        {
            try
            {
                string line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ") + " [" + level + "] " + message + Environment.NewLine;
                lock (_sync)
                {
                    File.AppendAllText(_path, line);
                }
            }
            catch
            {
                // swallowed by design
            }
        }
    }

    public sealed class NullLog : ILog
    {
        public static readonly NullLog Instance = new NullLog();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
        public void Error(string message, Exception ex) { }
    }
}
