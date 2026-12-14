using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace NotifyUser
{
    /// <summary>Well-known paths and path resolution helpers.</summary>
    internal static class AppPaths
    {
        internal const string CompanyFolder = "Company";
        internal const string ProductFolder = "NotifyUser";
        internal const string DefaultConfigFileName = "NotifyUser.json";
        internal const int MaxPathLength = 32000;

        private static string exePath;

        internal static string ExePath
        {
            get
            {
                if (exePath == null)
                {
                    StringBuilder sb = new StringBuilder(32768);
                    int length = NativeMethods.GetModuleFileName(IntPtr.Zero, sb, sb.Capacity);
                    exePath = length > 0 ? sb.ToString(0, length) : typeof(AppPaths).Assembly.Location;
                    if (exePath.StartsWith("\\\\?\\", StringComparison.Ordinal) &&
                        !exePath.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase))
                    {
                        exePath = exePath.Substring(4);
                    }
                }

                return exePath;
            }
        }

        internal static string ExeDirectory
        {
            get { return Path.GetDirectoryName(ExePath); }
        }

        internal static string DefaultConfigPath
        {
            get { return Path.Combine(ExeDirectory, DefaultConfigFileName); }
        }

        /// <summary>Log directories in priority order: ProgramData, LocalAppData, Temp.</summary>
        internal static IList<string> LogDirectories()
        {
            List<string> result = new List<string>();
            AddLogDirectory(result, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            AddLogDirectory(result, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            AddLogDirectory(result, Path.GetTempPath());
            return result;
        }

        private static void AddLogDirectory(List<string> list, string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                return;
            }

            try
            {
                string dir = Path.GetFullPath(Path.Combine(root, CompanyFolder, ProductFolder, "logs"));
                foreach (string existing in list)
                {
                    if (string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }

                list.Add(dir);
            }
            catch (Exception)
            {
                // A broken environment variable must not break logging.
            }
        }

        /// <summary>
        /// Expands environment variables (with the given block, or the current
        /// process environment when null), resolves a relative path against
        /// baseDirectory and returns a normalized absolute path.
        /// </summary>
        internal static string Resolve(string configured, string baseDirectory, IDictionary<string, string> environment)
        {
            if (string.IsNullOrWhiteSpace(configured))
            {
                throw new ArgumentException("Путь пустой.");
            }

            string expanded = environment == null
                ? Environment.ExpandEnvironmentVariables(configured)
                : Expand(configured, environment);

            if (expanded.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("Путь содержит недопустимый символ.");
            }

            if (!Path.IsPathRooted(expanded))
            {
                expanded = Path.Combine(baseDirectory, expanded);
            }

            string full = Path.GetFullPath(expanded);
            if (full.Length > MaxPathLength)
            {
                throw new PathTooLongException("Путь длиннее " + MaxPathLength + " символов.");
            }

            return full;
        }

        /// <summary>%NAME% expansion against an explicit environment (unknown names stay as is).</summary>
        internal static string Expand(string value, IDictionary<string, string> environment)
        {
            StringBuilder sb = new StringBuilder(value.Length);
            int i = 0;
            while (i < value.Length)
            {
                int start = value.IndexOf('%', i);
                if (start < 0)
                {
                    sb.Append(value, i, value.Length - i);
                    break;
                }

                int end = value.IndexOf('%', start + 1);
                if (end < 0)
                {
                    sb.Append(value, i, value.Length - i);
                    break;
                }

                sb.Append(value, i, start - i);
                string name = value.Substring(start + 1, end - start - 1);
                string replacement;
                if (name.Length > 0 && environment.TryGetValue(name, out replacement))
                {
                    sb.Append(replacement);
                    i = end + 1;
                }
                else
                {
                    // Keep the first '%' and continue from the second one, as Windows does.
                    sb.Append(value, start, end - start);
                    i = end;
                }
            }

            return sb.ToString();
        }

        private static bool? privileged;

        /// <summary>SYSTEM or an elevated administrator token.</summary>
        internal static bool IsPrivilegedProcess()
        {
            if (!privileged.HasValue)
            {
                try
                {
                    WindowsIdentity identity = WindowsIdentity.GetCurrent();
                    privileged = identity.IsSystem || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch (Exception)
                {
                    privileged = true;
                }
            }

            return privileged.Value;
        }

        /// <summary>True when the text contains a %NAME% reference.</summary>
        internal static bool HasEnvironmentReference(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int start = value.IndexOf('%');
            return start >= 0 && value.IndexOf('%', start + 1) > start + 1;
        }
    }
}
