using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace NotifyUser
{
    internal sealed class SessionInfo
    {
        internal int Id;
        internal NativeMethods.WTS_CONNECTSTATE_CLASS State;
        internal string UserName;
        internal string Domain;
        internal int Protocol;

        internal string FullUserName
        {
            get { return string.IsNullOrEmpty(Domain) ? UserName : Domain + "\\" + UserName; }
        }

        internal string ProtocolName
        {
            get
            {
                switch (Protocol)
                {
                    case 0: return "Console";
                    case 1: return "ICA";
                    case 2: return "RDP";
                    default: return Protocol.ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        public override string ToString()
        {
            return "#" + Id.ToString(CultureInfo.InvariantCulture) + " " + State + " " + ProtocolName +
                   " user=\"" + FullUserName + "\"";
        }
    }

    internal enum LaunchStatus
    {
        Exited,
        NoSession,
        LaunchFailed,
        TimedOut
    }

    internal sealed class LaunchResult
    {
        internal LaunchStatus Status;
        internal int ChildExitCode;
        internal int ChildProcessId;
        internal string UserName;
        internal IDictionary<string, string> UserEnvironment;
    }

    /// <summary>Selects the interactive session and runs the UI child process in it.</summary>
    internal static class SessionLauncher
    {
        private const string Desktop = "winsta0\\default";

        internal static LaunchResult Run(CommandLineOptions options, NotifyConfig config)
        {
            if (options.Session == SessionMode.Current)
            {
                return RunInCurrentSession(config, options.TimeoutMinutes);
            }

            // Ordinary user (or elevated admin without SeTcbPrivilege): another session's
            // token is out of reach, but the own interactive session works with the own token.
            if (!WindowsIdentity.GetCurrent().IsSystem)
            {
                uint ownSession;
                if (NativeMethods.ProcessIdToSessionId(NativeMethods.GetCurrentProcessId(), out ownSession) && ownSession != 0)
                {
                    int requested = options.Session == SessionMode.Explicit ? options.SessionId
                        : config.TargetSessionId.HasValue ? config.TargetSessionId.Value : -1;
                    if (requested < 0 || requested == (int)ownSession)
                    {
                        AppLogger.Info("Запуск не от SYSTEM: окно показывается в собственной сессии " + ownSession +
                                       " под текущим пользователем.");
                        return RunInCurrentSession(config, options.TimeoutMinutes);
                    }

                    AppLogger.Warn("Запуск не от SYSTEM: запрошена чужая сессия " + requested +
                                   " (своя — " + ownSession + "); для неё нужен SYSTEM.");
                }
            }

            List<SessionInfo> sessions;
            try
            {
                sessions = EnumerateSessions();
            }
            catch (Win32Exception ex)
            {
                AppLogger.Error("WTSEnumerateSessions: ошибка Win32 " + ex.NativeErrorCode + " (" + ex.Message + ").");
                return Fail(LaunchStatus.LaunchFailed);
            }

            foreach (SessionInfo s in sessions)
            {
                AppLogger.Info("Сессия: " + s);
            }

            SessionInfo target;
            if (options.Session == SessionMode.Explicit || config.TargetSessionId.HasValue)
            {
                int id = options.Session == SessionMode.Explicit ? options.SessionId : config.TargetSessionId.Value;
                string source = options.Session == SessionMode.Explicit ? "--session" : "targetSessionId";
                target = sessions.Find(delegate(SessionInfo s) { return s.Id == id; });
                string reason;
                if (target == null)
                {
                    AppLogger.Warn("Сессия " + id + " (" + source + ") не найдена.");
                    return Fail(LaunchStatus.NoSession);
                }

                if (!IsEligible(target, out reason))
                {
                    AppLogger.Warn("Сессия " + id + " (" + source + ") не подходит: " + reason + ".");
                    return Fail(LaunchStatus.NoSession);
                }

                AppLogger.Info("Выбрана сессия " + target + " (" + source + ").");
            }
            else
            {
                target = null;
                foreach (SessionInfo s in sessions)
                {
                    string reason;
                    if (IsEligible(s, out reason) && (target == null || s.Id < target.Id))
                    {
                        target = s;
                    }
                }

                if (target == null)
                {
                    AppLogger.Warn("Нет активной сессии Console/RDP с пользователем.");
                    return Fail(LaunchStatus.NoSession);
                }

                AppLogger.Info("Выбрана сессия " + target + " (auto).");
            }

            SafeKernelHandle userToken;
            if (!NativeMethods.WTSQueryUserToken(target.Id, out userToken))
            {
                int error = Marshal.GetLastWin32Error();
                AppLogger.Error("WTSQueryUserToken(" + target.Id + "): ошибка Win32 " + error + ". " + Hint(error));
                return Fail(LaunchStatus.LaunchFailed);
            }

            using (userToken)
            {
                SafeKernelHandle primary;
                if (!NativeMethods.DuplicateTokenEx(userToken, NativeMethods.MAXIMUM_ALLOWED, IntPtr.Zero,
                        NativeMethods.SECURITY_IMPERSONATION_LEVEL.SecurityImpersonation,
                        NativeMethods.TOKEN_TYPE.TokenPrimary, out primary))
                {
                    int error = Marshal.GetLastWin32Error();
                    AppLogger.Error("DuplicateTokenEx: ошибка Win32 " + error + ". " + Hint(error));
                    return Fail(LaunchStatus.LaunchFailed);
                }

                using (primary)
                {
                    LaunchResult result = LaunchWithToken(primary, config, options.TimeoutMinutes, target.FullUserName);
                    return result;
                }
            }
        }

        private static LaunchResult RunInCurrentSession(NotifyConfig config, int timeoutMinutes)
        {
            uint sessionId;
            if (!NativeMethods.ProcessIdToSessionId(NativeMethods.GetCurrentProcessId(), out sessionId))
            {
                int error = Marshal.GetLastWin32Error();
                AppLogger.Error("ProcessIdToSessionId: ошибка Win32 " + error + ".");
                return Fail(LaunchStatus.LaunchFailed);
            }

            if (sessionId == 0)
            {
                AppLogger.Warn("--session current: процесс работает в сессии 0, интерактивного рабочего стола нет.");
                return Fail(LaunchStatus.NoSession);
            }

            string userName = WindowsIdentity.GetCurrent().Name;
            AppLogger.Info("Выбрана текущая сессия " + sessionId + ", пользователь " + userName + ".");

            SafeKernelHandle own;
            if (NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(),
                    NativeMethods.TOKEN_DUPLICATE | NativeMethods.TOKEN_QUERY | NativeMethods.TOKEN_ASSIGN_PRIMARY, out own))
            {
                using (own)
                {
                    SafeKernelHandle primary;
                    if (NativeMethods.DuplicateTokenEx(own, MaximumAllowedForCurrent(), IntPtr.Zero,
                            NativeMethods.SECURITY_IMPERSONATION_LEVEL.SecurityImpersonation,
                            NativeMethods.TOKEN_TYPE.TokenPrimary, out primary))
                    {
                        using (primary)
                        {
                            LaunchResult result = LaunchWithToken(primary, config, timeoutMinutes, userName);
                            if (result.Status != LaunchStatus.LaunchFailed)
                            {
                                return result;
                            }
                        }
                    }
                    else
                    {
                        AppLogger.Warn("DuplicateTokenEx: ошибка Win32 " + Marshal.GetLastWin32Error() + ".");
                    }
                }
            }
            else
            {
                AppLogger.Warn("OpenProcessToken: ошибка Win32 " + Marshal.GetLastWin32Error() + ".");
            }

            AppLogger.Warn("CreateProcessAsUser недоступен; запуск дочернего процесса через Process.Start.");
            return LaunchWithProcessStart(config, timeoutMinutes, userName);
        }

        private static uint MaximumAllowedForCurrent()
        {
            return NativeMethods.MAXIMUM_ALLOWED;
        }

        private static LaunchResult LaunchWithToken(SafeKernelHandle token, NotifyConfig config, int timeoutMinutes, string userName)
        {
            IntPtr environment = IntPtr.Zero;
            IDictionary<string, string> userEnvironment = null;
            if (NativeMethods.CreateEnvironmentBlock(out environment, token, false))
            {
                userEnvironment = ParseEnvironmentBlock(environment);
            }
            else
            {
                environment = IntPtr.Zero;
                AppLogger.Warn("CreateEnvironmentBlock: ошибка Win32 " + Marshal.GetLastWin32Error() +
                               ". Дочерний процесс получит окружение родителя.");
            }

            try
            {
                NativeMethods.STARTUPINFO si = new NativeMethods.STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(NativeMethods.STARTUPINFO));
                si.lpDesktop = Desktop;
                si.dwFlags = NativeMethods.STARTF_USESHOWWINDOW;
                si.wShowWindow = NativeMethods.SW_HIDE;

                StringBuilder commandLine = new StringBuilder(BuildChildCommandLine(config.ConfigPath, true));
                uint flags = NativeMethods.CREATE_UNICODE_ENVIRONMENT | NativeMethods.CREATE_NEW_CONSOLE | NativeMethods.CREATE_SUSPENDED;

                NativeMethods.PROCESS_INFORMATION pi;
                if (!NativeMethods.CreateProcessAsUser(token, AppPaths.ExePath, commandLine, IntPtr.Zero, IntPtr.Zero,
                        false, flags, environment, AppPaths.ExeDirectory, ref si, out pi))
                {
                    int error = Marshal.GetLastWin32Error();
                    AppLogger.Error("CreateProcessAsUser: ошибка Win32 " + error + ". " + Hint(error));
                    return Fail(LaunchStatus.LaunchFailed);
                }

                using (SafeKernelHandle process = new SafeKernelHandle(pi.hProcess))
                using (SafeKernelHandle thread = new SafeKernelHandle(pi.hThread))
                using (SafeKernelHandle job = CreateKillOnCloseJob())
                {
                    if (job != null && !NativeMethods.AssignProcessToJobObject(job, process))
                    {
                        AppLogger.Warn("AssignProcessToJobObject: ошибка Win32 " + Marshal.GetLastWin32Error() +
                                       ". Дочерний процесс не будет завершён автоматически при аварии родителя.");
                    }

                    NativeMethods.ResumeThread(thread);
                    AppLogger.Info("Дочерний процесс запущен: PID " + pi.dwProcessId + ", пользователь " + userName + ".");

                    LaunchResult result = WaitForChild(process, timeoutMinutes);
                    result.ChildProcessId = pi.dwProcessId;
                    result.UserName = userName;
                    result.UserEnvironment = userEnvironment;
                    return result;
                }
            }
            finally
            {
                if (environment != IntPtr.Zero)
                {
                    NativeMethods.DestroyEnvironmentBlock(environment);
                }
            }
        }

        private static LaunchResult WaitForChild(SafeKernelHandle process, int timeoutMinutes)
        {
            uint timeoutMs = (uint)timeoutMinutes * 60u * 1000u;
            uint wait = NativeMethods.WaitForSingleObject(process, timeoutMs);
            LaunchResult result = new LaunchResult();
            if (wait == NativeMethods.WAIT_TIMEOUT)
            {
                AppLogger.Warn("Истёк таймаут ожидания окна (" + timeoutMinutes + " мин.); дочерний процесс завершается.");
                NativeMethods.TerminateProcess(process, 1);
                NativeMethods.WaitForSingleObject(process, 10000);
                result.Status = LaunchStatus.TimedOut;
                return result;
            }

            if (wait != NativeMethods.WAIT_OBJECT_0)
            {
                AppLogger.Error("WaitForSingleObject: ошибка Win32 " + Marshal.GetLastWin32Error() + ".");
                NativeMethods.TerminateProcess(process, 1);
                result.Status = LaunchStatus.LaunchFailed;
                return result;
            }

            uint code;
            if (!NativeMethods.GetExitCodeProcess(process, out code))
            {
                AppLogger.Error("GetExitCodeProcess: ошибка Win32 " + Marshal.GetLastWin32Error() + ".");
                code = 1;
            }

            result.Status = LaunchStatus.Exited;
            result.ChildExitCode = unchecked((int)code);
            return result;
        }

        private static LaunchResult LaunchWithProcessStart(NotifyConfig config, int timeoutMinutes, string userName)
        {
            ProcessStartInfo psi = new ProcessStartInfo(AppPaths.ExePath, BuildChildCommandLine(config.ConfigPath, false));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = AppPaths.ExeDirectory;

            Process process;
            try
            {
                process = Process.Start(psi);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Process.Start: " + ex.Message);
                return Fail(LaunchStatus.LaunchFailed);
            }

            using (process)
            using (SafeKernelHandle job = CreateKillOnCloseJob())
            {
                if (job != null)
                {
                    NativeMethods.AssignProcessToJobObject(job, process.Handle);
                }

                AppLogger.Info("Дочерний процесс запущен: PID " + process.Id + ", пользователь " + userName + ".");
                LaunchResult result = new LaunchResult();
                result.ChildProcessId = process.Id;
                result.UserName = userName;
                if (!process.WaitForExit(timeoutMinutes * 60 * 1000))
                {
                    AppLogger.Warn("Истёк таймаут ожидания окна (" + timeoutMinutes + " мин.); дочерний процесс завершается.");
                    try
                    {
                        process.Kill();
                        process.WaitForExit(10000);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Warn("Не удалось завершить дочерний процесс: " + ex.Message);
                    }

                    result.Status = LaunchStatus.TimedOut;
                    return result;
                }

                result.Status = LaunchStatus.Exited;
                result.ChildExitCode = process.ExitCode;
                return result;
            }
        }

        private static SafeKernelHandle CreateKillOnCloseJob()
        {
            SafeKernelHandle job = NativeMethods.CreateJobObject(IntPtr.Zero, null);
            if (job == null || job.IsInvalid)
            {
                AppLogger.Warn("CreateJobObject: ошибка Win32 " + Marshal.GetLastWin32Error() + ".");
                return null;
            }

            NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (!NativeMethods.SetInformationJobObject(job, NativeMethods.JobObjectExtendedLimitInformation, ref info,
                    Marshal.SizeOf(typeof(NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION))))
            {
                AppLogger.Warn("SetInformationJobObject: ошибка Win32 " + Marshal.GetLastWin32Error() + ".");
                job.Dispose();
                return null;
            }

            return job;
        }

        private static string BuildChildCommandLine(string configPath, bool includeExe)
        {
            string args = "--child --config " + CommandLine.Quote(configPath);
            return includeExe ? CommandLine.Quote(AppPaths.ExePath) + " " + args : args;
        }

        internal static List<SessionInfo> EnumerateSessions()
        {
            IntPtr buffer;
            int count;
            if (!NativeMethods.WTSEnumerateSessions(NativeMethods.WTS_CURRENT_SERVER_HANDLE, 0, 1, out buffer, out count))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            List<SessionInfo> result = new List<SessionInfo>();
            try
            {
                int size = Marshal.SizeOf(typeof(NativeMethods.WTS_SESSION_INFO));
                for (int i = 0; i < count; i++)
                {
                    NativeMethods.WTS_SESSION_INFO raw = (NativeMethods.WTS_SESSION_INFO)Marshal.PtrToStructure(
                        IntPtr.Add(buffer, i * size), typeof(NativeMethods.WTS_SESSION_INFO));

                    SessionInfo info = new SessionInfo();
                    info.Id = raw.SessionId;
                    info.UserName = QueryString(raw.SessionId, NativeMethods.WTS_INFO_CLASS.WTSUserName);
                    info.Domain = QueryString(raw.SessionId, NativeMethods.WTS_INFO_CLASS.WTSDomainName);
                    int state = QueryInt(raw.SessionId, NativeMethods.WTS_INFO_CLASS.WTSConnectState, 4);
                    info.State = state >= 0 ? (NativeMethods.WTS_CONNECTSTATE_CLASS)state : raw.State;
                    info.Protocol = QueryInt(raw.SessionId, NativeMethods.WTS_INFO_CLASS.WTSClientProtocolType, 2);
                    result.Add(info);
                }
            }
            finally
            {
                NativeMethods.WTSFreeMemory(buffer);
            }

            return result;
        }

        /// <summary>Active Console/RDP session with a real (non-service) user.</summary>
        internal static bool IsEligible(SessionInfo s, out string reason)
        {
            if (s.State != NativeMethods.WTS_CONNECTSTATE_CLASS.WTSActive)
            {
                reason = "состояние " + s.State + " (нужно WTSActive)";
                return false;
            }

            if (s.Protocol != 0 && s.Protocol != 2)
            {
                reason = "протокол " + s.ProtocolName + " (нужен Console или RDP)";
                return false;
            }

            if (string.IsNullOrEmpty(s.UserName))
            {
                reason = "нет вошедшего пользователя";
                return false;
            }

            if (IsServiceAccount(s.UserName))
            {
                reason = "служебная учётная запись " + s.UserName;
                return false;
            }

            reason = null;
            return true;
        }

        internal static bool IsServiceAccount(string user)
        {
            string u = user.Trim();
            return u.Length == 0 ||
                   string.Equals(u, "SYSTEM", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u, "LOCAL SERVICE", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u, "NETWORK SERVICE", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u, "ANONYMOUS LOGON", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u, "Font Driver Host", StringComparison.OrdinalIgnoreCase) ||
                   u.StartsWith("DWM-", StringComparison.OrdinalIgnoreCase) ||
                   u.StartsWith("UMFD-", StringComparison.OrdinalIgnoreCase) ||
                   u.EndsWith("$", StringComparison.Ordinal);
        }

        private static string QueryString(int sessionId, NativeMethods.WTS_INFO_CLASS infoClass)
        {
            IntPtr buffer;
            int bytes;
            if (!NativeMethods.WTSQuerySessionInformation(NativeMethods.WTS_CURRENT_SERVER_HANDLE, sessionId, infoClass, out buffer, out bytes))
            {
                return string.Empty;
            }

            try
            {
                return Marshal.PtrToStringUni(buffer) ?? string.Empty;
            }
            finally
            {
                NativeMethods.WTSFreeMemory(buffer);
            }
        }

        private static int QueryInt(int sessionId, NativeMethods.WTS_INFO_CLASS infoClass, int size)
        {
            IntPtr buffer;
            int bytes;
            if (!NativeMethods.WTSQuerySessionInformation(NativeMethods.WTS_CURRENT_SERVER_HANDLE, sessionId, infoClass, out buffer, out bytes))
            {
                return -1;
            }

            try
            {
                if (bytes < size)
                {
                    return -1;
                }

                return size == 2 ? Marshal.ReadInt16(buffer) : Marshal.ReadInt32(buffer);
            }
            finally
            {
                NativeMethods.WTSFreeMemory(buffer);
            }
        }

        private static IDictionary<string, string> ParseEnvironmentBlock(IntPtr block)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IntPtr p = block;
            int guard = 0;
            while (guard++ < 65536)
            {
                string entry = Marshal.PtrToStringUni(p);
                if (string.IsNullOrEmpty(entry))
                {
                    break;
                }

                int eq = entry.IndexOf('=', 1);
                if (eq > 0)
                {
                    result[entry.Substring(0, eq)] = entry.Substring(eq + 1);
                }

                p = IntPtr.Add(p, (entry.Length + 1) * 2);
            }

            return result;
        }

        private static string Hint(int error)
        {
            switch (error)
            {
                case NativeMethods.ERROR_PRIVILEGE_NOT_HELD:
                    return "Нет привилегии (SeTcbPrivilege / SeAssignPrimaryTokenPrivilege): запускайте NotifyUser.exe от SYSTEM.";
                case 1008:
                    return "В сессии нет пользователя с токеном (ERROR_NO_TOKEN): пользователь не вошёл или выходит из системы.";
                case 5:
                    return "Отказано в доступе: запускайте от SYSTEM.";
                case 2:
                case 3:
                    return "Файл exe не найден или недоступен пользователю.";
                default:
                    return new Win32Exception(error).Message;
            }
        }

        private static LaunchResult Fail(LaunchStatus status)
        {
            LaunchResult r = new LaunchResult();
            r.Status = status;
            return r;
        }
    }
}
