using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;

namespace AutoBlack
{
    internal sealed class RunLog
    {
        private const int MaxFileBytes = 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private readonly object gate = new object();
        internal readonly string DirectoryPath;

        internal RunLog(string directory)
        {
            DirectoryPath = directory;
        }

        internal void Write(string kind, string message)
        {
            Write(DateTimeOffset.Now, kind, message);
        }

        internal void Write(DateTimeOffset time, string kind, string message)
        {
            string line = time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture) +
                " [" + kind + "] " + message + Environment.NewLine;
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(DirectoryPath);
                    var current = new FileInfo(Path.Combine(DirectoryPath, "AutoBlack.log"));
                    if (current.Exists && current.Length + Utf8.GetByteCount(line) > MaxFileBytes)
                    {
                        string previous = Path.Combine(DirectoryPath, "AutoBlack.1.log");
                        if (File.Exists(previous))
                            File.Replace(current.FullName, previous, null);
                        else
                            File.Move(current.FullName, previous);
                    }
                    File.AppendAllText(current.FullName, line, Utf8);
                }
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is SecurityException))
                    throw;
                Trace.TraceWarning("无法写入 AutoBlack 运行日志（{0}）。", error.GetType().Name);
            }
        }
    }
}
