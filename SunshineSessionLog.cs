using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace AutoBlack
{
    internal sealed class SunshineSessionLog
    {
        private const string Info = "]: Info: ";
        private const string SessionStarted = "New streaming session started [active sessions: ";
        private readonly string path;
        private readonly byte[] buffer = new byte[8192];
        private readonly byte[] header = new byte[32];
        private readonly StringBuilder line = new StringBuilder();
        private readonly Stopwatch processCheck = Stopwatch.StartNew();
        private long offset;
        private int headerLength;
        private DateTime creationTime;
        private int clients;

        internal SunshineSessionLog(string path)
        {
            this.path = path;
        }

        internal static string FindDefaultPath()
        {
            try
            {
                using (var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineService"))
                {
                    string command = service == null ? null : service.GetValue("ImagePath") as string;
                    if (!string.IsNullOrWhiteSpace(command))
                    {
                        command = command.TrimStart();
                        int start = command[0] == '"' ? 1 : 0;
                        int end = start == 1 ? command.IndexOf('"', 1) : command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                        if (end > start)
                        {
                            string executable = command.Substring(start, end - start + (start == 0 ? 4 : 0));
                            var directory = new FileInfo(Environment.ExpandEnvironmentVariables(executable)).Directory;
                            if (directory != null && string.Equals(directory.Name, "tools", StringComparison.OrdinalIgnoreCase))
                                directory = directory.Parent;
                            if (directory != null)
                            {
                                string found = FindLogIn(directory.FullName);
                                if (found != null)
                                    return found;
                            }
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (ArgumentException) { }

            return FindLogIn(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sunshine"));
        }

        private static string FindLogIn(string directory)
        {
            string configDirectory = Path.Combine(directory, "config");
            if (!Directory.Exists(configDirectory) && !File.Exists(Path.Combine(directory, "sunshine.exe")))
                return null;

            try
            {
                foreach (string entry in File.ReadLines(Path.Combine(configDirectory, "sunshine.conf")))
                {
                    int separator = entry.IndexOf('=');
                    if (separator < 0 || entry.Substring(0, separator).Trim() != "log_path")
                        continue;
                    string configuredPath = entry.Substring(separator + 1).Trim();
                    if (configuredPath.Length != 0)
                        return Path.GetFullPath(Path.Combine(configDirectory, configuredPath));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            return Path.Combine(configDirectory, "sunshine.log");
        }

        internal bool Read(out bool clientConnected)
        {
            clientConnected = false;
            try
            {
                ReadNewLines(ref clientConnected);
            }
            catch (FileNotFoundException)
            {
                Reset();
            }
            catch (DirectoryNotFoundException)
            {
                Reset();
            }
            catch (IOException)
            {
                // Sunshine may be reopening the log. Retry on the next tick.
            }
            catch (UnauthorizedAccessException)
            {
                // The log may be temporarily inaccessible during a service restart.
            }

            if (clients > 0 && (clientConnected || processCheck.ElapsedMilliseconds >= 1000))
            {
                processCheck.Restart();
                Process[] processes = Process.GetProcessesByName("sunshine");
                try
                {
                    if (processes.Length == 0)
                        clients = 0;
                }
                finally
                {
                    foreach (Process process in processes)
                        process.Dispose();
                }
            }

            return clients > 0;
        }

        private void ReadNewLines(ref bool clientConnected)
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                Reset();
                return;
            }

            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                // Directory metadata can lag while Sunshine still has the file open for writing.
                long length = stream.Length;
                if (length < offset || file.CreationTimeUtc != creationTime)
                    Reset();
                creationTime = file.CreationTimeUtc;

                // Sunshine truncates the log on startup. Check its first timestamp even if
                // the replacement has already grown past the old read position.
                int headBytes = stream.Read(buffer, 0, (int)Math.Min(length, header.Length));
                if (headBytes < headerLength || !HeaderMatches())
                    Reset();

                Buffer.BlockCopy(buffer, 0, header, 0, headBytes);
                headerLength = headBytes;
                stream.Position = offset;

                int count;
                while (offset < length && (count = stream.Read(buffer, 0, (int)Math.Min(length - offset, buffer.Length))) != 0)
                {
                    offset += count;
                    // The event text is ASCII. Keep unfinished lines across writes.
                    for (int i = 0; i < count; i++)
                    {
                        if (buffer[i] == '\n')
                        {
                            ReadEvent(line.ToString().TrimEnd('\r'), ref clientConnected);
                            line.Clear();
                        }
                        else
                        {
                            line.Append((char)buffer[i]);
                        }
                    }
                }
            }
        }

        private bool HeaderMatches()
        {
            for (int i = 0; i < headerLength; i++)
            {
                if (buffer[i] != header[i])
                    return false;
            }
            return true;
        }

        private void ReadEvent(string text, ref bool clientConnected)
        {
            int marker = text.IndexOf(Info, StringComparison.Ordinal);
            if (marker < 0 || text[0] != '[')
                return;

            string message = text.Substring(marker + Info.Length);
            if (message == "CLIENT CONNECTED")
            {
                clients++;
                clientConnected = true;
            }
            else if (message.StartsWith(SessionStarted, StringComparison.Ordinal) && message.EndsWith("]", StringComparison.Ordinal))
            {
                // This count includes the new session. Its actual connection is still logged separately.
                int reported;
                if (int.TryParse(message.Substring(SessionStarted.Length, message.Length - SessionStarted.Length - 1), out reported) && reported > 0)
                    clients = Math.Min(clients, reported - 1);
            }
            else if (message == "CLIENT DISCONNECTED" || message.EndsWith(": Ping Timeout", StringComparison.Ordinal))
            {
                clients = Math.Max(0, clients - 1);
            }
            else if (message.StartsWith("Sunshine version: ", StringComparison.Ordinal))
            {
                clients = 0;
                clientConnected = false;
            }
        }

        private void Reset()
        {
            offset = 0;
            headerLength = 0;
            clients = 0;
            line.Clear();
        }
    }
}
