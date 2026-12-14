using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace NotifyUser
{
    /// <summary>Reads, binds and validates NotifyUser.json.</summary>
    internal static class ConfigLoader
    {
        internal const int MaxFileBytes = 1024 * 1024;
        internal const int MaxTitleLength = 200;
        internal const int MaxTextLength = 200000;
        internal const int MaxButtonTextLength = 100;
        internal const int MaxRegistryValueNameLength = 255;
        internal const int MaxSeconds = 7 * 24 * 60 * 60;

        private static readonly string[] RootFields =
        {
            "title", "text", "textFile", "logoPath", "showLogo", "showTitle", "showText", "showButton",
            "buttons", "buttonText", "cancelButtonText", "yesButtonText", "noButtonText",
            "buttonCountdownSeconds", "autoCloseSeconds", "showOkTimerOnButton", "width", "height",
            "allowUserClose", "theme", "textStyle", "autoHeight", "targetSessionId", "response", "returnCodes"
        };

        private static readonly string[] ResponseFields =
        {
            "enabled", "destination", "filePath", "registryKey", "registryValueName"
        };

        private static readonly string[] ReturnCodeFields =
        {
            "noActiveSession", "invalidConfig", "childProcessFailed", "userTimeout", "userClosed", "cancel", "no"
        };

        /// <summary>Loads the file. Throws ConfigException with the exit code to use.</summary>
        internal static NotifyConfig Load(string configPath)
        {
            string text = ReadConfigText(configPath);

            JsonValue root;
            try
            {
                root = Json.Parse(text);
            }
            catch (JsonException ex)
            {
                throw Fatal(ex.Message);
            }

            if (root.Kind != JsonKind.Object)
            {
                throw Fatal("Корень JSON должен быть объектом.");
            }

            JsonObject rootObject = root.AsObject;
            CheckUnknownFields(rootObject, RootFields, string.Empty);

            JsonValue responseValue;
            if (rootObject.TryGet("response", out responseValue) && responseValue.Kind == JsonKind.Object)
            {
                CheckUnknownFields(responseValue.AsObject, ResponseFields, "response.");
            }

            NotifyConfig config = new NotifyConfig();
            config.ConfigPath = configPath;
            config.ConfigDirectory = Path.GetDirectoryName(configPath);

            // returnCodes are bound first: until they are valid, invalidConfig cannot be used.
            JsonValue codesValue;
            if (rootObject.TryGet("returnCodes", out codesValue))
            {
                if (codesValue.Kind != JsonKind.Object)
                {
                    throw Fatal("Поле \"returnCodes\" должно быть объектом (" + codesValue.Position + ").");
                }

                CheckUnknownFields(codesValue.AsObject, ReturnCodeFields, "returnCodes.");
                try
                {
                    BindReturnCodes(codesValue.AsObject, config.ReturnCodes);
                }
                catch (FormatException ex)
                {
                    throw Fatal(ex.Message);
                }
            }

            try
            {
                Bind(rootObject, config);
                Validate(config);
            }
            catch (FormatException ex)
            {
                throw new ConfigException(ex.Message, config.ReturnCodes.InvalidConfig, false);
            }

            return config;
        }

        private static ConfigException Fatal(string message)
        {
            return new ConfigException(message, ChildProtocol.DefaultInvalidConfig, true);
        }

        private static string ReadConfigText(string configPath)
        {
            byte[] bytes;
            try
            {
                if (!File.Exists(configPath))
                {
                    throw Fatal("Файл конфигурации не найден: " + configPath);
                }

                bytes = ReadLimited(configPath, MaxFileBytes);
            }
            catch (ConfigException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Fatal("Не удалось прочитать файл конфигурации \"" + configPath + "\": " + ex.Message);
            }

            if (bytes == null)
            {
                throw Fatal("Файл конфигурации больше 1 МиБ: " + configPath);
            }

            try
            {
                return DecodeUtf8(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw Fatal("Файл конфигурации не является корректным UTF-8: " + configPath);
            }
        }

        /// <summary>Reads at most maxBytes; returns null when the file is larger.</summary>
        internal static byte[] ReadLimited(string path, int maxBytes)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > maxBytes)
                {
                    return null;
                }

                MemoryStream buffer = new MemoryStream((int)stream.Length);
                byte[] chunk = new byte[81920];
                int read;
                while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffer.Length + read > maxBytes)
                    {
                        return null;
                    }

                    buffer.Write(chunk, 0, read);
                }

                return buffer.ToArray();
            }
        }

        /// <summary>Strict UTF-8 decoding; the BOM is optional and removed.</summary>
        internal static string DecodeUtf8(byte[] bytes)
        {
            int offset = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                offset = 3;
            }

            UTF8Encoding strict = new UTF8Encoding(false, true);
            return strict.GetString(bytes, offset, bytes.Length - offset);
        }

        private static void CheckUnknownFields(JsonObject obj, string[] known, string prefix)
        {
            foreach (KeyValuePair<string, JsonValue> item in obj.Items)
            {
                bool found = false;
                foreach (string name in known)
                {
                    if (string.Equals(name, item.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    throw Fatal("Неизвестное поле \"" + prefix + item.Key + "\" (" + item.Value.Position + ").");
                }
            }
        }

        private static void BindReturnCodes(JsonObject obj, ReturnCodesConfig codes)
        {
            codes.NoActiveSession = GetCode(obj, "noActiveSession", codes.NoActiveSession);
            codes.InvalidConfig = GetCode(obj, "invalidConfig", codes.InvalidConfig);
            codes.ChildProcessFailed = GetCode(obj, "childProcessFailed", codes.ChildProcessFailed);
            codes.UserTimeout = GetCode(obj, "userTimeout", codes.UserTimeout);
            codes.UserClosed = GetCode(obj, "userClosed", codes.UserClosed);
            codes.Cancel = GetCode(obj, "cancel", codes.Cancel);
            codes.No = GetCode(obj, "no", codes.No);

            if (codes.UserClosed == codes.Cancel || codes.UserClosed == codes.No || codes.Cancel == codes.No)
            {
                throw new FormatException("Коды returnCodes.userClosed, returnCodes.cancel и returnCodes.no должны быть разными.");
            }
        }

        private static int GetCode(JsonObject obj, string name, int defaultValue)
        {
            JsonValue value;
            if (!obj.TryGet(name, out value))
            {
                return defaultValue;
            }

            int result;
            if (!value.TryGetInt32(out result) || result < 2 || result > 255)
            {
                throw new FormatException("Поле \"returnCodes." + name + "\" должно быть целым числом 2..255 (" + value.Position + ").");
            }

            return result;
        }

        private static void Bind(JsonObject obj, NotifyConfig c)
        {
            c.Title = GetString(obj, "title", c.Title, false);
            c.Text = GetString(obj, "text", c.Text, false);
            c.TextFile = GetString(obj, "textFile", c.TextFile, true);
            c.LogoPath = GetString(obj, "logoPath", c.LogoPath, true);
            c.ShowLogo = GetBool(obj, "showLogo", c.ShowLogo);
            c.ShowTitle = GetBool(obj, "showTitle", c.ShowTitle);
            c.ShowText = GetBool(obj, "showText", c.ShowText);
            c.ShowButton = GetBool(obj, "showButton", c.ShowButton);
            c.Buttons = ParseButtons(GetString(obj, "buttons", "ok", false));
            c.ButtonText = GetString(obj, "buttonText", c.ButtonText, false);
            c.CancelButtonText = GetString(obj, "cancelButtonText", c.CancelButtonText, false);
            c.YesButtonText = GetString(obj, "yesButtonText", c.YesButtonText, false);
            c.NoButtonText = GetString(obj, "noButtonText", c.NoButtonText, false);
            c.ButtonCountdownSeconds = GetNullableInt(obj, "buttonCountdownSeconds", c.ButtonCountdownSeconds, 0, MaxSeconds);
            c.AutoCloseSeconds = GetNullableInt(obj, "autoCloseSeconds", c.AutoCloseSeconds, 0, MaxSeconds);
            c.ShowOkTimerOnButton = GetBool(obj, "showOkTimerOnButton", c.ShowOkTimerOnButton);
            c.Width = GetInt(obj, "width", c.Width, 320, 3840);
            c.Height = GetInt(obj, "height", c.Height, 240, 2160);
            c.AllowUserClose = GetBool(obj, "allowUserClose", c.AllowUserClose);
            c.Theme = ParseTheme(GetString(obj, "theme", "fluent", false));
            c.TextStyle = ParseTextStyle(GetString(obj, "textStyle", "card", false));
            c.AutoHeight = GetBool(obj, "autoHeight", c.AutoHeight);
            c.TargetSessionId = GetNullableInt(obj, "targetSessionId", c.TargetSessionId, 1, 65535);

            JsonValue responseValue;
            if (obj.TryGet("response", out responseValue))
            {
                if (responseValue.Kind != JsonKind.Object)
                {
                    throw new FormatException("Поле \"response\" должно быть объектом (" + responseValue.Position + ").");
                }

                JsonObject r = responseValue.AsObject;
                ResponseConfig rc = c.Response;
                rc.Enabled = GetBool(r, "enabled", rc.Enabled, "response.");
                rc.Destination = ParseDestination(GetString(r, "destination", "file", false, "response."));
                rc.FilePath = GetString(r, "filePath", rc.FilePath, false, "response.");
                rc.RegistryKey = GetString(r, "registryKey", rc.RegistryKey, false, "response.");
                rc.RegistryValueName = GetString(r, "registryValueName", rc.RegistryValueName, false, "response.");
            }
        }

        private static void Validate(NotifyConfig c)
        {
            if (c.Title.Length > MaxTitleLength)
            {
                throw new FormatException("Поле \"title\" длиннее " + MaxTitleLength + " символов.");
            }

            if (c.ShowTitle && c.Title.Trim().Length == 0)
            {
                throw new FormatException("Поле \"title\" не может быть пустым при showTitle=true.");
            }

            if (c.Text.Length > MaxTextLength)
            {
                throw new FormatException("Поле \"text\" длиннее " + MaxTextLength + " символов.");
            }

            ValidatePath(c.TextFile, "textFile", true);
            ValidatePath(c.LogoPath, "logoPath", true);

            if (c.ShowButton)
            {
                ValidateCaption(c.PrimaryButtonText, c.Buttons == ButtonsMode.YesNo ? "yesButtonText" : "buttonText");
                if (c.Buttons == ButtonsMode.OkCancel)
                {
                    ValidateCaption(c.CancelButtonText, "cancelButtonText");
                }
                else if (c.Buttons == ButtonsMode.YesNo)
                {
                    ValidateCaption(c.NoButtonText, "noButtonText");
                }
            }

            // Unused captions may be empty but still must respect the length limit.
            CheckLength(c.ButtonText, "buttonText");
            CheckLength(c.CancelButtonText, "cancelButtonText");
            CheckLength(c.YesButtonText, "yesButtonText");
            CheckLength(c.NoButtonText, "noButtonText");

            if (!c.ShowButton && c.AutoCloseAfterSeconds <= 0 && !c.AllowUserClose)
            {
                throw new FormatException("При showButton=false нужно autoCloseSeconds > 0 или allowUserClose=true: иначе окно нельзя закрыть.");
            }

            if (!c.ShowButton && c.CountdownSeconds > 0)
            {
                throw new FormatException("buttonCountdownSeconds требует showButton=true.");
            }

            if (c.CountdownSeconds > 0 && c.AutoCloseAfterSeconds > 0 && c.AutoCloseAfterSeconds < c.CountdownSeconds)
            {
                throw new FormatException("autoCloseSeconds должен быть не меньше buttonCountdownSeconds.");
            }

            ResponseConfig r = c.Response;
            ValidatePath(r.FilePath, "response.filePath", false);

            RegistryHive hive;
            string subKey;
            if (!ResponseService.TryParseRegistryKey(r.RegistryKey, out hive, out subKey))
            {
                throw new FormatException("Поле \"response.registryKey\" должно иметь вид КОРЕНЬ\\подключ (HKCU, HKLM, HKCR, HKU, HKCC или полные имена HKEY_*).");
            }

            if (r.RegistryValueName.Trim().Length == 0 ||
                r.RegistryValueName.Length > MaxRegistryValueNameLength ||
                r.RegistryValueName.IndexOf('\\') >= 0)
            {
                throw new FormatException("Поле \"response.registryValueName\" должно быть непустым, до 255 символов, без '\\'.");
            }
        }

        private static void ValidatePath(string value, string name, bool nullable)
        {
            if (value == null)
            {
                if (!nullable)
                {
                    throw new FormatException("Поле \"" + name + "\" не может быть null.");
                }

                return;
            }

            if (value.Trim().Length == 0)
            {
                throw new FormatException("Поле \"" + name + "\" не может быть пустой строкой (используйте null).");
            }

            if (value.Length > AppPaths.MaxPathLength)
            {
                throw new FormatException("Поле \"" + name + "\" длиннее " + AppPaths.MaxPathLength + " символов.");
            }

            if (value.IndexOf('\0') >= 0)
            {
                throw new FormatException("Поле \"" + name + "\" содержит недопустимый символ.");
            }
        }

        private static void ValidateCaption(string value, string name)
        {
            if (value.Trim().Length == 0)
            {
                throw new FormatException("Подпись \"" + name + "\" используемой кнопки не может быть пустой.");
            }
        }

        private static void CheckLength(string value, string name)
        {
            if (value.Length > MaxButtonTextLength)
            {
                throw new FormatException("Подпись \"" + name + "\" длиннее " + MaxButtonTextLength + " символов.");
            }
        }

        private static ButtonsMode ParseButtons(string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "ok": return ButtonsMode.Ok;
                case "okcancel": return ButtonsMode.OkCancel;
                case "yesno": return ButtonsMode.YesNo;
                default:
                    throw new FormatException("Поле \"buttons\" должно быть \"ok\", \"okCancel\" или \"yesNo\".");
            }
        }

        private static ThemeMode ParseTheme(string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "fluent": return ThemeMode.Fluent;
                case "midnight": return ThemeMode.Midnight;
                case "aurora": return ThemeMode.Aurora;
                case "auto": return ThemeMode.Auto;
                default:
                    throw new FormatException("Поле \"theme\" должно быть \"fluent\", \"midnight\", \"aurora\" или \"auto\".");
            }
        }

        private static TextStyleMode ParseTextStyle(string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "plain": return TextStyleMode.Plain;
                case "card": return TextStyleMode.Card;
                case "accent": return TextStyleMode.Accent;
                default:
                    throw new FormatException("Поле \"textStyle\" должно быть \"plain\", \"card\" или \"accent\".");
            }
        }

        private static ResponseDestination ParseDestination(string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "file": return ResponseDestination.File;
                case "registry": return ResponseDestination.Registry;
                default:
                    throw new FormatException("Поле \"response.destination\" должно быть \"file\" или \"registry\".");
            }
        }

        private static string GetString(JsonObject obj, string name, string defaultValue, bool nullable)
        {
            return GetString(obj, name, defaultValue, nullable, string.Empty);
        }

        private static string GetString(JsonObject obj, string name, string defaultValue, bool nullable, string prefix)
        {
            JsonValue value;
            if (!obj.TryGet(name, out value))
            {
                return defaultValue;
            }

            if (value.Kind == JsonKind.Null && nullable)
            {
                return null;
            }

            if (value.Kind != JsonKind.String)
            {
                throw new FormatException("Поле \"" + prefix + name + "\" должно быть строкой" + (nullable ? " или null" : string.Empty) + " (" + value.Position + ").");
            }

            return value.AsString;
        }

        private static bool GetBool(JsonObject obj, string name, bool defaultValue)
        {
            return GetBool(obj, name, defaultValue, string.Empty);
        }

        private static bool GetBool(JsonObject obj, string name, bool defaultValue, string prefix)
        {
            JsonValue value;
            if (!obj.TryGet(name, out value))
            {
                return defaultValue;
            }

            if (value.Kind != JsonKind.Boolean)
            {
                throw new FormatException("Поле \"" + prefix + name + "\" должно быть true или false (" + value.Position + ").");
            }

            return value.AsBoolean;
        }

        private static int GetInt(JsonObject obj, string name, int defaultValue, int min, int max)
        {
            JsonValue value;
            if (!obj.TryGet(name, out value))
            {
                return defaultValue;
            }

            int result;
            if (!value.TryGetInt32(out result) || result < min || result > max)
            {
                throw new FormatException("Поле \"" + name + "\" должно быть целым числом " + Range(min, max) + " (" + value.Position + ").");
            }

            return result;
        }

        private static int? GetNullableInt(JsonObject obj, string name, int? defaultValue, int min, int max)
        {
            JsonValue value;
            if (!obj.TryGet(name, out value))
            {
                return defaultValue;
            }

            if (value.Kind == JsonKind.Null)
            {
                return null;
            }

            int result;
            if (!value.TryGetInt32(out result) || result < min || result > max)
            {
                throw new FormatException("Поле \"" + name + "\" должно быть null или целым числом " + Range(min, max) + " (" + value.Position + ").");
            }

            return result;
        }

        private static string Range(int min, int max)
        {
            return min.ToString(CultureInfo.InvariantCulture) + ".." + max.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>One-line summary of the window parameters for the log.</summary>
        internal static string Describe(NotifyConfig c)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("title=").Append(Json.Quote(c.Title));
            sb.Append(", size=").Append(c.Width).Append('x').Append(c.Height);
            sb.Append(", buttons=").Append(NotifyConfig.ButtonsModeName(c.Buttons));
            sb.Append(", showLogo=").Append(c.ShowLogo ? "true" : "false");
            sb.Append(", showTitle=").Append(c.ShowTitle ? "true" : "false");
            sb.Append(", showText=").Append(c.ShowText ? "true" : "false");
            sb.Append(", showButton=").Append(c.ShowButton ? "true" : "false");
            sb.Append(", countdown=").Append(c.CountdownSeconds);
            sb.Append(", autoClose=").Append(c.AutoCloseAfterSeconds);
            sb.Append(", theme=").Append(c.Theme.ToString().ToLowerInvariant());
            sb.Append(", textStyle=").Append(c.TextStyle.ToString().ToLowerInvariant());
            sb.Append(", autoHeight=").Append(c.AutoHeight ? "true" : "false");
            sb.Append(", allowUserClose=").Append(c.AllowUserClose ? "true" : "false");
            sb.Append(", targetSessionId=").Append(c.TargetSessionId.HasValue ? c.TargetSessionId.Value.ToString(CultureInfo.InvariantCulture) : "null");
            sb.Append(", response=");
            if (!c.Response.Enabled)
            {
                sb.Append("off");
            }
            else if (c.Response.Destination == ResponseDestination.File)
            {
                sb.Append("file:").Append(c.Response.FilePath);
            }
            else
            {
                sb.Append("registry:").Append(c.Response.RegistryKey).Append('\\').Append(c.Response.RegistryValueName);
            }

            return sb.ToString();
        }
    }
}
