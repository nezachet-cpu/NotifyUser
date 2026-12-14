using System;
using System.IO;

namespace NotifyUser
{
    /// <summary>Text to show and how to render it.</summary>
    internal sealed class TextContent
    {
        internal string Text;
        internal bool IsMarkdown;
        internal string Source;
    }

    /// <summary>
    /// Chooses the message text: explicit textFile, then message.md / message.txt
    /// next to the exe, then inline "text", then the built-in sentence.
    /// </summary>
    internal static class TextContentLoader
    {
        internal const string BuiltInText = "Пожалуйста, ознакомьтесь с уведомлением.";
        private static readonly string[] AutoFiles = { "message.md", "message.txt" };

        internal static TextContent Load(NotifyConfig config)
        {
            if (config.TextFile != null)
            {
                string path;
                try
                {
                    path = AppPaths.Resolve(config.TextFile, config.ConfigDirectory, null);
                }
                catch (Exception ex)
                {
                    throw Invalid(config, "Некорректный путь textFile \"" + config.TextFile + "\": " + ex.Message);
                }

                if (!File.Exists(path))
                {
                    throw Invalid(config, "Файл textFile не найден: " + path);
                }

                try
                {
                    return ReadFile(path, "textFile");
                }
                catch (Exception ex)
                {
                    throw Invalid(config, "Не удалось прочитать textFile \"" + path + "\": " + ex.Message);
                }
            }

            foreach (string name in AutoFiles)
            {
                string path = Path.Combine(AppPaths.ExeDirectory, name);
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    return ReadFile(path, "auto");
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Автоматический файл текста \"" + path + "\" пропущен: " + ex.Message);
                }
            }

            if (!string.IsNullOrWhiteSpace(config.Text))
            {
                TextContent inline = new TextContent();
                inline.Text = config.Text;
                inline.IsMarkdown = true;
                inline.Source = "inline text (markdown)";
                return inline;
            }

            TextContent builtIn = new TextContent();
            builtIn.Text = BuiltInText;
            builtIn.IsMarkdown = false;
            builtIn.Source = "built-in text";
            return builtIn;
        }

        private static ConfigException Invalid(NotifyConfig config, string message)
        {
            return new ConfigException(message, config.ReturnCodes.InvalidConfig, false);
        }

        private static TextContent ReadFile(string path, string kind)
        {
            byte[] bytes = ConfigLoader.ReadLimited(path, ConfigLoader.MaxFileBytes);
            if (bytes == null)
            {
                throw new IOException("файл больше 1 МиБ");
            }

            string text;
            try
            {
                text = ConfigLoader.DecodeUtf8(bytes);
            }
            catch (System.Text.DecoderFallbackException)
            {
                throw new IOException("файл не является корректным UTF-8");
            }

            if (text.Length > ConfigLoader.MaxTextLength)
            {
                throw new IOException("текст длиннее " + ConfigLoader.MaxTextLength + " символов");
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            TextContent result = new TextContent();
            result.Text = text;
            result.IsMarkdown = extension == ".md" || extension == ".markdown";
            result.Source = kind + " file " + path + (result.IsMarkdown ? " (markdown)" : " (plain text)");
            return result;
        }
    }
}
