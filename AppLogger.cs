using System;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NotifyUser
{
    /// <summary>
    /// Thread-safe file logger. %ProgramData%\Company\NotifyUser\logs first, then
    /// %LOCALAPPDATA% and %TEMP%. Files are opened through SafeFileSystem, so a
    /// privileged process never follows a link planted in a writable directory.
    /// Logging errors are swallowed and never change the exit code.
    /// </summary>
    internal static class AppLogger
    {
        private static readonly object Sync = new object();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static SafeFileHandle file;
        private static string fileDate;
        private static string role = "main";
        private static bool echoToConsole;
        private static string currentPath;

        internal static string CurrentPath
        {
            get { lock (Sync) { return currentPath; } }
        }

        internal static void Initialize(string processRole, bool echo)
        {
            lock (Sync)
            {
                role = processRole;
                echoToConsole = echo;
            }
        }

        internal static void Info(string message)
        {
            Write("INFO", message, null);
        }

        internal static void Warn(string message)
        {
            Write("WARN", message, null);
        }

        /// <summary>Warning for the log only, not echoed to stderr (expected situations).</summary>
        internal static void WarnLogOnly(string message)
        {
            Write("WARN", message, null, false);
        }

        internal static void Error(string message)
        {
            Write("ERROR", message, null);
        }

        internal static void Error(string message, Exception ex)
        {
            Write("ERROR", message, ex);
        }

        private static void Write(string level, string message, Exception ex)
        {
            Write(level, message, ex, true);
        }

        private static void Write(string level, string message, Exception ex, bool echo)
        {
            try
            {
                DateTime now = DateTime.Now;
                StringBuilder sb = new StringBuilder();
                sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
                sb.Append(" [").Append(NativeMethods.GetCurrentProcessId().ToString(CultureInfo.InvariantCulture));
                sb.Append(' ').Append(role).Append("] ");
                sb.Append(level).Append(": ").Append(message);
                if (ex != null)
                {
                    sb.Append(Environment.NewLine).Append(ex.ToString());
                }

                sb.Append(Environment.NewLine);
                string line = sb.ToString();

                lock (Sync)
                {
                    if (echo && echoToConsole && level != "INFO")
                    {
                        try
                        {
                            WriteToStdErr(level + ": " + message + Environment.NewLine);
                        }
                        catch (Exception)
                        {
                            // No console: ignore.
                        }
                    }

                    string date = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    if (file == null || fileDate != date)
                    {
                        Open(date);
                    }

                    if (file != null)
                    {
                        try
                        {
                            SafeFileSystem.WriteAll(file, Utf8NoBom.GetBytes(line));
                        }
                        catch (Exception)
                        {
                            CloseFile();
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Logging must never break the program.
            }
        }

        private static void Open(string date)
        {
            CloseFile();
            string name = "NotifyUser-" + date + ".log";
            bool first = true;
            foreach (string directory in AppPaths.LogDirectories())
            {
                // An ordinary user must not create %ProgramData%\Company\...: the
                // folders would be user-owned and later used by SYSTEM.
                bool create = !first || AppPaths.IsPrivilegedProcess();
                first = false;
                string path = Path.Combine(directory, name);
                try
                {
                    file = SafeFileSystem.OpenForAppend(path, create);
                    fileDate = date;
                    currentPath = path;
                    return;
                }
                catch (Exception)
                {
                    // Try the next location.
                }
            }
        }

        private static void CloseFile()
        {
            if (file != null)
            {
                file.Dispose();
                file = null;
            }

            fileDate = null;
            currentPath = null;
        }

        /// <summary>Unicode-safe stderr: WriteConsoleW for a real console, Console.Error otherwise.</summary>
        private static void WriteToStdErr(string text)
        {
            IntPtr handle = NativeMethods.GetStdHandle(NativeMethods.STD_ERROR_HANDLE);
            uint mode;
            int written;
            if (handle != IntPtr.Zero && handle != new IntPtr(-1) && NativeMethods.GetConsoleMode(handle, out mode) &&
                NativeMethods.WriteConsole(handle, text, text.Length, out written, IntPtr.Zero))
            {
                return;
            }

            Console.Error.Write(text);
        }

        internal static void Shutdown()
        {
            lock (Sync)
            {
                CloseFile();
            }
        }
    }
}
