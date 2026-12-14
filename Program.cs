using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Windows.Forms;

[assembly: AssemblyTitle("NotifyUser")]
[assembly: AssemblyDescription("Notification window for the active interactive user session")]
[assembly: AssemblyCompany("Company")]
[assembly: AssemblyProduct("NotifyUser")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
// Opts into .NET 4.6.2+ path handling (long paths) when no exe.config is present.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace NotifyUser
{
    /// <summary>.NET Framework counterpart of the WinForms ApplicationConfiguration.Initialize().</summary>
    internal static class ApplicationConfiguration
    {
        internal static void Initialize()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
        }
    }

    internal static class Program
    {
        private const string LogoResourceName = "NotifyUser.Assets.logo.png";
        private const int MaxLogoBytes = 10 * 1024 * 1024;

        [STAThread]
        private static int Main(string[] args)
        {
            // Started from Explorer, a shortcut or Start-Process, the exe gets a console of
            // its own: hide it at once. A console shared with cmd/PowerShell is left alone.
            HideOwnConsole();

            CommandLineOptions options;
            try
            {
                options = CommandLine.Parse(args);
            }
            catch (CommandLineException ex)
            {
                AppLogger.Initialize("parent", true);
                AppLogger.Error("Ошибка аргументов командной строки: " + ex.Message + " (см. --help)");
                return ChildProtocol.DefaultInvalidConfig;
            }

            if (options.Help)
            {
                try
                {
                    Console.Out.Write(CommandLine.Usage);
                }
                catch (Exception)
                {
                    // No console attached.
                }

                return ChildProtocol.Success;
            }

            try
            {
                return options.Child ? RunChild(options) : RunParent(options);
            }
            finally
            {
                AppLogger.Shutdown();
            }
        }

        // ------------------------------------------------------------------ parent

        private static int RunParent(CommandLineOptions options)
        {
            AppLogger.Initialize("parent", true);
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                uint sessionId;
                NativeMethods.ProcessIdToSessionId(NativeMethods.GetCurrentProcessId(), out sessionId);
                AppLogger.Info("Запуск NotifyUser " + typeof(Program).Assembly.GetName().Version + ": exe=\"" + AppPaths.ExePath +
                               "\", пользователь=" + identity.Name + ", сессия=" + sessionId +
                               ", аргументы: " + string.Join(" ", Environment.GetCommandLineArgs(), 1, Environment.GetCommandLineArgs().Length - 1));
                if (!identity.IsSystem)
                {
                    // Expected for an ordinary user: log only, no stderr noise.
                    AppLogger.WarnLogOnly("Процесс запущен не от SYSTEM (" + identity.Name + "): окно будет показано в собственной сессии; чужая сессия вернёт код 12.");
                }

                string configPath;
                try
                {
                    string raw = options.ConfigPath ?? AppPaths.DefaultConfigPath;
                    configPath = AppPaths.Resolve(raw, Environment.CurrentDirectory, null);
                }
                catch (Exception ex)
                {
                    AppLogger.Error("Некорректный путь --config: " + ex.Message);
                    return ChildProtocol.DefaultInvalidConfig;
                }

                AppLogger.Info("Конфигурация: " + configPath);

                NotifyConfig config;
                TextContent content;
                try
                {
                    config = ConfigLoader.Load(configPath);
                    content = TextContentLoader.Load(config);
                }
                catch (ConfigException ex)
                {
                    AppLogger.Error("Ошибка конфигурации: " + ex.Message + " Код " + ex.ExitCode + ".");
                    return ex.ExitCode;
                }

                AppLogger.Info("Параметры окна: " + ConfigLoader.Describe(config));
                AppLogger.Info("Источник текста: " + content.Source + ", " + content.Text.Length + " символов.");
                LogLogoChoice(config);

                LaunchResult result = SessionLauncher.Run(options, config);
                switch (result.Status)
                {
                    case LaunchStatus.NoSession:
                        AppLogger.Warn("Нет подходящей интерактивной сессии. Код " + config.ReturnCodes.NoActiveSession + ".");
                        return config.ReturnCodes.NoActiveSession;

                    case LaunchStatus.LaunchFailed:
                        AppLogger.Error("Не удалось запустить дочерний процесс. Код " + config.ReturnCodes.ChildProcessFailed + ".");
                        return config.ReturnCodes.ChildProcessFailed;

                    case LaunchStatus.TimedOut:
                        AppLogger.Warn("Жёсткий таймаут. Код " + config.ReturnCodes.UserTimeout + ".");
                        return config.ReturnCodes.UserTimeout;
                }

                ChildOutcome outcome;
                bool fileWriteFailed;
                if (!ChildProtocol.TryDecode(result.ChildExitCode, out outcome, out fileWriteFailed))
                {
                    AppLogger.Error("Дочерний процесс завершился с нештатным кодом " + result.ChildExitCode + " (" +
                                    ChildProtocol.Hex(result.ChildExitCode) + "). Код 1.");
                    return ChildProtocol.Unhandled;
                }

                int code = ChildProtocol.ToPublic(outcome, config.ReturnCodes);
                AppLogger.Info("Результат дочернего процесса: " + outcome + (fileWriteFailed ? " (файл ответа не записан)" : string.Empty) +
                               ", код " + code + ".");

                if (ChildProtocol.IsButton(outcome))
                {
                    ResponseService.WriteFromParent(config, ChildProtocol.ButtonName(outcome), result.ChildProcessId,
                        result.UserName, result.UserEnvironment, fileWriteFailed);
                }

                return code;
            }
            catch (Exception ex)
            {
                AppLogger.Error("Непойманное исключение.", ex);
                return ChildProtocol.Unhandled;
            }
        }

        private static void LogLogoChoice(NotifyConfig config)
        {
            if (!config.ShowLogo)
            {
                AppLogger.Info("Логотип скрыт (showLogo=false).");
            }
            else if (config.LogoPath == null)
            {
                AppLogger.Info("Логотип: встроенный.");
            }
            else
            {
                AppLogger.Info("Логотип: " + config.LogoPath + " (при ошибке чтения будет встроенный).");
            }
        }

        // ------------------------------------------------------------------ child

        private static int RunChild(CommandLineOptions options)
        {
            AppLogger.Initialize("child", false);
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                AppLogger.Error("Необработанное исключение в UI-потоке.", e.Exception);
                AppLogger.Shutdown();
                Environment.Exit(ChildProtocol.Encode(ChildOutcome.UnhandledError, false));
            };

            try
            {
                string userName = WindowsIdentity.GetCurrent().Name;
                AppLogger.Info("Дочерний процесс: пользователь " + userName + ", конфигурация " + options.ConfigPath + ".");

                NotifyConfig config;
                TextContent content;
                try
                {
                    string configPath = AppPaths.Resolve(options.ConfigPath, Environment.CurrentDirectory, null);
                    config = ConfigLoader.Load(configPath);
                    content = TextContentLoader.Load(config);
                }
                catch (ConfigException ex)
                {
                    AppLogger.Error("Ошибка конфигурации в дочернем процессе: " + ex.Message);
                    return ChildProtocol.Encode(ex.BeforeParse ? ChildOutcome.ConfigSyntaxError : ChildOutcome.ConfigValidationError, false);
                }
                catch (ArgumentException ex)
                {
                    AppLogger.Error("Некорректный путь конфигурации: " + ex.Message);
                    return ChildProtocol.Encode(ChildOutcome.ConfigSyntaxError, false);
                }

                ApplicationConfiguration.Initialize();

                ChildOutcome outcome;
                bool builtInLogo;
                using (Image logo = LoadLogo(config, out builtInLogo))
                using (NotifyForm form = new NotifyForm(config, content, logo, builtInLogo))
                {
                    Application.Run(form);
                    outcome = form.Outcome;
                }

                AppLogger.Info("Окно закрыто: " + outcome + ".");

                bool fileOk = true;
                if (ChildProtocol.IsButton(outcome))
                {
                    fileOk = ResponseService.WriteFromChild(config, ChildProtocol.ButtonName(outcome),
                        (int)NativeMethods.GetCurrentProcessId(), userName);
                }

                return ChildProtocol.Encode(outcome, !fileOk);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Непойманное исключение в дочернем процессе.", ex);
                return ChildProtocol.Encode(ChildOutcome.UnhandledError, false);
            }
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            AppLogger.Error("Необработанное исключение.", e.ExceptionObject as Exception);
            AppLogger.Shutdown();
            Environment.Exit(ChildProtocol.Encode(ChildOutcome.UnhandledError, false));
        }

        /// <summary>Hides the console only when this process is its sole owner (CREATE_NEW_CONSOLE).</summary>
        private static void HideOwnConsole()
        {
            IntPtr console = NativeMethods.GetConsoleWindow();
            if (console == IntPtr.Zero)
            {
                return;
            }

            uint[] processes = new uint[4];
            uint count = NativeMethods.GetConsoleProcessList(processes, (uint)processes.Length);
            if (count == 1)
            {
                NativeMethods.ShowWindow(console, NativeMethods.SW_HIDE);
            }
        }

        private static Image LoadLogo(NotifyConfig config, out bool builtIn)
        {
            builtIn = false;
            if (!config.ShowLogo)
            {
                return null;
            }

            if (config.LogoPath != null)
            {
                string path = config.LogoPath;
                try
                {
                    path = AppPaths.Resolve(config.LogoPath, config.ConfigDirectory, null);
                    byte[] bytes = File.Exists(path) ? ConfigLoader.ReadLimited(path, MaxLogoBytes) : null;
                    if (bytes == null)
                    {
                        AppLogger.Warn("Логотип \"" + path + "\" не найден или больше 10 МиБ; используется встроенный.");
                    }
                    else
                    {
                        using (MemoryStream ms = new MemoryStream(bytes))
                        using (Image image = Image.FromStream(ms))
                        {
                            AppLogger.Info("Логотип загружен: " + path);
                            return new Bitmap(image);
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Не удалось загрузить логотип \"" + path + "\": " + ex.Message + "; используется встроенный.");
                }
            }

            try
            {
                using (Stream stream = typeof(Program).Assembly.GetManifestResourceStream(LogoResourceName))
                {
                    if (stream == null)
                    {
                        AppLogger.Warn("Встроенный логотип не найден в ресурсах.");
                        return null;
                    }

                    using (Image image = Image.FromStream(stream))
                    {
                        builtIn = true;
                        return new Bitmap(image);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Не удалось загрузить встроенный логотип: " + ex.Message);
                return null;
            }
        }
    }
}
