using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace NotifyUser
{
    /// <summary>
    /// Writes the user's answer. Hybrid scheme: the child (user token) writes
    /// files and HKCU; the parent (SYSTEM) writes HKLM/HKU/HKCR/HKCC and retries
    /// a file the child could not write. All writes are best effort: failures are
    /// logged as warnings and never change the exit code.
    /// </summary>
    internal static class ResponseService
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>Child side. Returns false when a file write failed and the parent should retry.</summary>
        internal static bool WriteFromChild(NotifyConfig config, string button, int processId, string userName)
        {
            ResponseConfig r = config.Response;
            if (!r.Enabled || button == null)
            {
                return true;
            }

            DateTimeOffset time = DateTimeOffset.Now;
            if (r.Destination == ResponseDestination.File)
            {
                string path = null;
                try
                {
                    path = AppPaths.Resolve(r.FilePath, config.ConfigDirectory, null);
                    WriteFile(path, BuildJson(time, userName, processId, button, true));
                    AppLogger.Info("Ответ записан в файл: " + path);
                    return true;
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Не удалось записать файл ответа \"" + (path ?? r.FilePath) + "\": " + ex.Message + ". Запись повторит родительский процесс.");
                    return false;
                }
            }

            RegistryHive hive;
            string subKey;
            if (!TryParseRegistryKey(r.RegistryKey, out hive, out subKey))
            {
                AppLogger.Warn("Некорректная ветка реестра: " + r.RegistryKey);
                return true;
            }

            if (hive != RegistryHive.CurrentUser)
            {
                AppLogger.Info("Ветку " + r.RegistryKey + " запишет родительский процесс.");
                return true;
            }

            try
            {
                WriteRegistry(hive, subKey, r.RegistryValueName, BuildJson(time, userName, processId, button, false));
                AppLogger.Info("Ответ записан в реестр: " + r.RegistryKey + "\\" + r.RegistryValueName);
            }
            catch (Exception ex)
            {
                // The parent never substitutes the user's own hive.
                AppLogger.Warn("Не удалось записать ответ в " + r.RegistryKey + "\\" + r.RegistryValueName + ": " + ex.Message);
            }

            return true;
        }

        /// <summary>Parent side: system hives, and the file when the child reported a failure.</summary>
        internal static void WriteFromParent(
            NotifyConfig config,
            string button,
            int childProcessId,
            string userName,
            IDictionary<string, string> userEnvironment,
            bool childFileWriteFailed)
        {
            ResponseConfig r = config.Response;
            if (!r.Enabled || button == null)
            {
                return;
            }

            DateTimeOffset time = DateTimeOffset.Now;
            if (r.Destination == ResponseDestination.File)
            {
                if (!childFileWriteFailed)
                {
                    return;
                }

                if (userEnvironment == null && AppPaths.HasEnvironmentReference(r.FilePath))
                {
                    AppLogger.Warn("Повторная запись файла ответа пропущена: нет окружения пользователя для раскрытия \"" + r.FilePath + "\".");
                    return;
                }

                string path = null;
                try
                {
                    path = AppPaths.Resolve(r.FilePath, config.ConfigDirectory, userEnvironment);
                    WriteFile(path, BuildJson(time, userName, childProcessId, button, true));
                    AppLogger.Info("Ответ записан родительским процессом в файл: " + path);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Родительский процесс не смог записать файл ответа \"" + (path ?? r.FilePath) + "\": " + ex.Message);
                }

                return;
            }

            RegistryHive hive;
            string subKey;
            if (!TryParseRegistryKey(r.RegistryKey, out hive, out subKey) || hive == RegistryHive.CurrentUser)
            {
                return;
            }

            try
            {
                WriteRegistry(hive, subKey, r.RegistryValueName, BuildJson(time, userName, childProcessId, button, false));
                AppLogger.Info("Ответ записан родительским процессом в реестр: " + r.RegistryKey + "\\" + r.RegistryValueName);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Не удалось записать ответ в " + r.RegistryKey + "\\" + r.RegistryValueName + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Writes the file atomically (temporary file in the same directory, then
        /// replace). A privileged process (SYSTEM or elevated administrator) writes
        /// only through SafeFileSystem: local drive paths, no junctions, symbolic
        /// links or mount points anywhere in the path, so a user cannot redirect
        /// the write into a system file. An ordinary user process uses plain .NET
        /// I/O: following links there cannot exceed the user's own rights.
        /// </summary>
        private static void WriteFile(string path, string json)
        {
            byte[] data = Utf8NoBom.GetBytes(json + "\r\n");
            if (AppPaths.IsPrivilegedProcess())
            {
                if (!SafeFileSystem.IsLocalDrivePath(path))
                {
                    throw new IOException("привилегированный процесс пишет только по локальным путям вида C:\\...");
                }

                SafeFileSystem.WriteAllBytesAtomic(path, data);
                return;
            }

            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temp, data);
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null, true);
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception)
                    {
                        // Ignore cleanup failure.
                    }
                }
            }
        }

        private static void WriteRegistry(RegistryHive hive, string subKey, string valueName, string json)
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (RegistryKey key = baseKey.CreateSubKey(subKey, RegistryKeyPermissionCheck.ReadWriteSubTree))
            {
                if (key == null)
                {
                    throw new IOException("не удалось создать ключ");
                }

                key.SetValue(valueName, json, RegistryValueKind.String);
            }
        }

        internal static string BuildJson(DateTimeOffset time, string userName, int processId, string button, bool indented)
        {
            string t = Json.Quote(time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture));
            string u = Json.Quote(userName ?? string.Empty);
            string p = processId.ToString(CultureInfo.InvariantCulture);
            string b = Json.Quote(button);
            if (!indented)
            {
                return "{\"time\":" + t + ",\"username\":" + u + ",\"processId\":" + p + ",\"button\":" + b + "}";
            }

            return "{\r\n" +
                   "  \"time\": " + t + ",\r\n" +
                   "  \"username\": " + u + ",\r\n" +
                   "  \"processId\": " + p + ",\r\n" +
                   "  \"button\": " + b + "\r\n" +
                   "}";
        }

        /// <summary>Parses "ROOT\sub\key"; short and long root names are accepted.</summary>
        internal static bool TryParseRegistryKey(string value, out RegistryHive hive, out string subKey)
        {
            hive = RegistryHive.CurrentUser;
            subKey = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            int slash = trimmed.IndexOf('\\');
            if (slash <= 0)
            {
                return false;
            }

            string root = trimmed.Substring(0, slash).ToUpperInvariant();
            string rest = trimmed.Substring(slash + 1).Trim('\\');
            if (rest.Length == 0 || rest.Length > 255 * 8 || rest.IndexOf("\\\\", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            switch (root)
            {
                case "HKCU":
                case "HKEY_CURRENT_USER":
                    hive = RegistryHive.CurrentUser;
                    break;
                case "HKLM":
                case "HKEY_LOCAL_MACHINE":
                    hive = RegistryHive.LocalMachine;
                    break;
                case "HKCR":
                case "HKEY_CLASSES_ROOT":
                    hive = RegistryHive.ClassesRoot;
                    break;
                case "HKU":
                case "HKEY_USERS":
                    hive = RegistryHive.Users;
                    break;
                case "HKCC":
                case "HKEY_CURRENT_CONFIG":
                    hive = RegistryHive.CurrentConfig;
                    break;
                default:
                    return false;
            }

            subKey = rest;
            return true;
        }
    }
}
