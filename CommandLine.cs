using System;
using System.Globalization;
using System.Text;

namespace NotifyUser
{
    internal enum SessionMode
    {
        Auto,
        Current,
        Explicit
    }

    internal sealed class CommandLineOptions
    {
        internal const int DefaultTimeoutMinutes = 1440;
        internal const int MaxTimeoutMinutes = 10080;

        internal string ConfigPath;
        internal SessionMode Session = SessionMode.Auto;
        internal int SessionId;
        internal bool SessionSpecified;
        internal int TimeoutMinutes = DefaultTimeoutMinutes;
        internal bool Help;
        internal bool Child;
    }

    internal sealed class CommandLineException : Exception
    {
        internal CommandLineException(string message) : base(message)
        {
        }
    }

    /// <summary>Command line parsing and quoting.</summary>
    internal static class CommandLine
    {
        internal const string Usage =
            "NotifyUser.exe — окно уведомления в сессии активного пользователя.\r\n" +
            "\r\n" +
            "Использование:\r\n" +
            "  NotifyUser.exe [--config <path>] [--session auto|current|<id>]\r\n" +
            "                 [--timeout-minutes <1..10080>]\r\n" +
            "\r\n" +
            "  --config <path>          JSON-конфигурация (по умолчанию NotifyUser.json рядом с exe).\r\n" +
            "                           Относительный путь — от текущего каталога; %VAR% раскрываются.\r\n" +
            "  --session auto           Автовыбор сессии (по умолчанию), учитывает targetSessionId.\r\n" +
            "                           Не от SYSTEM: окно в собственной сессии вызывающего.\r\n" +
            "  --session current        Текущая сессия (отладка); игнорирует targetSessionId.\r\n" +
            "  --session <id>           Явный SessionId 1..65535.\r\n" +
            "  --timeout-minutes <n>    Жёсткий таймаут ожидания окна, по умолчанию 1440.\r\n" +
            "  --help, -h, -?           Эта справка.\r\n" +
            "\r\n" +
            "Коды: 0 OK/Yes/автозакрытие, 10 нет сессии, 11 конфигурация, 12 запуск,\r\n" +
            "      13 таймаут, 14 закрыто пользователем, 15 Cancel, 16 No, 1 сбой.\r\n";

        internal static CommandLineOptions Parse(string[] args)
        {
            CommandLineOptions options = new CommandLineOptions();
            bool configSeen = false;
            bool timeoutSeen = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string name = arg;
                string inlineValue = null;

                if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    int eq = arg.IndexOf('=');
                    if (eq > 2)
                    {
                        name = arg.Substring(0, eq);
                        inlineValue = arg.Substring(eq + 1);
                    }
                }

                switch (name.ToLowerInvariant())
                {
                    case "--help":
                    case "-h":
                    case "-?":
                    case "/?":
                        NoValue(name, inlineValue);
                        options.Help = true;
                        break;

                    case "--child":
                        NoValue(name, inlineValue);
                        if (options.Child)
                        {
                            throw new CommandLineException("Параметр --child указан повторно.");
                        }

                        options.Child = true;
                        break;

                    case "--config":
                        if (configSeen)
                        {
                            throw new CommandLineException("Параметр --config указан повторно.");
                        }

                        configSeen = true;
                        options.ConfigPath = TakeValue(args, ref i, name, inlineValue);
                        if (options.ConfigPath.Trim().Length == 0)
                        {
                            throw new CommandLineException("Пустое значение --config.");
                        }

                        break;

                    case "--session":
                        if (options.SessionSpecified)
                        {
                            throw new CommandLineException("Параметр --session указан повторно.");
                        }

                        options.SessionSpecified = true;
                        ParseSession(TakeValue(args, ref i, name, inlineValue), options);
                        break;

                    case "--timeout-minutes":
                        if (timeoutSeen)
                        {
                            throw new CommandLineException("Параметр --timeout-minutes указан повторно.");
                        }

                        timeoutSeen = true;
                        string text = TakeValue(args, ref i, name, inlineValue);
                        int minutes;
                        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out minutes) ||
                            minutes < 1 || minutes > CommandLineOptions.MaxTimeoutMinutes)
                        {
                            throw new CommandLineException("--timeout-minutes должен быть целым числом 1..10080.");
                        }

                        options.TimeoutMinutes = minutes;
                        break;

                    default:
                        throw new CommandLineException("Неизвестный аргумент: " + arg);
                }
            }

            if (options.Child && options.SessionSpecified)
            {
                throw new CommandLineException("--child не сочетается с --session.");
            }

            if (options.Child && options.ConfigPath == null)
            {
                throw new CommandLineException("--child требует --config.");
            }

            return options;
        }

        private static void ParseSession(string value, CommandLineOptions options)
        {
            string v = value.Trim();
            if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
            {
                options.Session = SessionMode.Auto;
                return;
            }

            if (string.Equals(v, "current", StringComparison.OrdinalIgnoreCase))
            {
                options.Session = SessionMode.Current;
                return;
            }

            int id;
            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id < 1 || id > 65535)
            {
                throw new CommandLineException("--session: ожидается auto, current или число 1..65535.");
            }

            options.Session = SessionMode.Explicit;
            options.SessionId = id;
        }

        private static void NoValue(string name, string inlineValue)
        {
            if (inlineValue != null)
            {
                throw new CommandLineException("Параметр " + name + " не принимает значение.");
            }
        }

        private static string TakeValue(string[] args, ref int i, string name, string inlineValue)
        {
            if (inlineValue != null)
            {
                return inlineValue;
            }

            if (i + 1 >= args.Length)
            {
                throw new CommandLineException("Для " + name + " не указано значение.");
            }

            i++;
            return args[i];
        }

        /// <summary>Quotes one argument for CreateProcess (CommandLineToArgvW rules).</summary>
        internal static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new char[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return arg;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append('\\', backslashes);
                    sb.Append(c);
                }

                backslashes = 0;
            }

            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
