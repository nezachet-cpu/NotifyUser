using System;

namespace NotifyUser
{
    internal enum ButtonsMode
    {
        Ok,
        OkCancel,
        YesNo
    }

    /// <summary>How the message text block is framed.</summary>
    internal enum TextStyleMode
    {
        Plain,
        Card,
        Accent
    }

    /// <summary>Window design. Auto follows the Windows light/dark app setting.</summary>
    internal enum ThemeMode
    {
        Fluent,
        Midnight,
        Aurora,
        Auto
    }

    internal enum ResponseDestination
    {
        File,
        Registry
    }

    /// <summary>Settings for writing the user's answer.</summary>
    internal sealed class ResponseConfig
    {
        internal const string DefaultFilePath = "%LOCALAPPDATA%\\Company\\NotifyUser\\response.json";
        internal const string DefaultRegistryKey = "HKCU\\Software\\Company\\NotifyUser";
        internal const string DefaultRegistryValueName = "Response";

        internal bool Enabled;
        internal ResponseDestination Destination;
        internal string FilePath;
        internal string RegistryKey;
        internal string RegistryValueName;

        internal ResponseConfig()
        {
            Enabled = false;
            Destination = ResponseDestination.File;
            FilePath = DefaultFilePath;
            RegistryKey = DefaultRegistryKey;
            RegistryValueName = DefaultRegistryValueName;
        }
    }

    /// <summary>Public exit codes that the configuration may override (2..255).</summary>
    internal sealed class ReturnCodesConfig
    {
        internal int NoActiveSession = 10;
        internal int InvalidConfig = 11;
        internal int ChildProcessFailed = 12;
        internal int UserTimeout = 13;
        internal int UserClosed = 14;
        internal int Cancel = 15;
        internal int No = 16;
    }

    /// <summary>Complete NotifyUser.json configuration with defaults.</summary>
    internal sealed class NotifyConfig
    {
        internal const string DefaultTitle = "Внимание";
        internal const string HiddenTitleWindowText = "NotifyUser";

        internal string Title = DefaultTitle;
        internal string Text = string.Empty;
        internal string TextFile;
        internal string LogoPath;
        internal bool ShowLogo = true;
        internal bool ShowTitle = true;
        internal bool ShowText = true;
        internal bool ShowButton = true;
        internal ButtonsMode Buttons = ButtonsMode.Ok;
        internal string ButtonText = "ОК";
        internal string CancelButtonText = "Отмена";
        internal string YesButtonText = "Да";
        internal string NoButtonText = "Нет";
        internal int? ButtonCountdownSeconds;
        internal int? AutoCloseSeconds;
        internal bool ShowOkTimerOnButton = true;
        internal int Width = 600;
        internal int Height = 400;
        internal bool AllowUserClose;
        internal ThemeMode Theme = ThemeMode.Fluent;
        internal TextStyleMode TextStyle = TextStyleMode.Card;
        internal bool AutoHeight = true;
        internal int? TargetSessionId;
        internal ResponseConfig Response = new ResponseConfig();
        internal ReturnCodesConfig ReturnCodes = new ReturnCodesConfig();

        /// <summary>Absolute path of the JSON file.</summary>
        internal string ConfigPath;

        /// <summary>Directory of the JSON file; base for relative paths.</summary>
        internal string ConfigDirectory;

        internal int CountdownSeconds
        {
            get { return ButtonCountdownSeconds.HasValue ? ButtonCountdownSeconds.Value : 0; }
        }

        internal int AutoCloseAfterSeconds
        {
            get { return AutoCloseSeconds.HasValue ? AutoCloseSeconds.Value : 0; }
        }

        internal string PrimaryButtonText
        {
            get { return Buttons == ButtonsMode.YesNo ? YesButtonText : ButtonText; }
        }

        /// <summary>Secondary caption, or null when the mode has a single button.</summary>
        internal string SecondaryButtonText
        {
            get
            {
                switch (Buttons)
                {
                    case ButtonsMode.OkCancel: return CancelButtonText;
                    case ButtonsMode.YesNo: return NoButtonText;
                    default: return null;
                }
            }
        }

        internal static string ButtonsModeName(ButtonsMode mode)
        {
            switch (mode)
            {
                case ButtonsMode.OkCancel: return "okCancel";
                case ButtonsMode.YesNo: return "yesNo";
                default: return "ok";
            }
        }
    }

    /// <summary>Configuration error with the exit code it maps to.</summary>
    internal sealed class ConfigException : Exception
    {
        private readonly int exitCode;
        private readonly bool beforeParse;

        /// <param name="beforeParse">
        /// True for syntax errors, unknown fields and broken returnCodes: the
        /// configured invalidConfig code cannot be trusted, so 11 is used.
        /// </param>
        internal ConfigException(string message, int exitCode, bool beforeParse)
            : base(message)
        {
            this.exitCode = exitCode;
            this.beforeParse = beforeParse;
        }

        internal int ExitCode { get { return exitCode; } }
        internal bool BeforeParse { get { return beforeParse; } }
    }
}
