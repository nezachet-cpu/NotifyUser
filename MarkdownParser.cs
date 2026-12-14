using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace NotifyUser
{
    internal enum MdBlockKind
    {
        Blank,
        Paragraph,
        Heading,
        Bullet,
        Numbered
    }

    internal sealed class MdRun
    {
        internal string Text;
        internal bool Bold;
        internal bool Italic;
        internal string Url;
    }

    internal sealed class MdBlock
    {
        internal MdBlockKind Kind;
        internal int Level;
        internal string Number;
        internal List<MdRun> Runs = new List<MdRun>();
    }

    internal sealed class LinkRange
    {
        internal int Start;
        internal int Length;
        internal string Url;
    }

    /// <summary>
    /// Lightweight markdown: headings (# .. ######), **bold**, *italic*, "- " / "* "
    /// bullets, "1. " numbered items, [text](url) links and backslash escapes.
    /// Every source line is one output line. Emphasis nesting is bounded
    /// (bold inside italic inside bold is not reopened), so recursion depth is
    /// constant regardless of input.
    /// </summary>
    internal static class MarkdownParser
    {
        private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

        internal static List<MdBlock> Parse(string text)
        {
            List<MdBlock> blocks = new List<MdBlock>();
            string normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            foreach (string rawLine in normalized.Split('\n'))
            {
                blocks.Add(ParseLine(rawLine));
            }

            return blocks;
        }

        private static MdBlock ParseLine(string line)
        {
            MdBlock block = new MdBlock();
            if (line.Trim().Length == 0)
            {
                block.Kind = MdBlockKind.Blank;
                return block;
            }

            int indent = 0;
            int pos = 0;
            while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t'))
            {
                indent += line[pos] == '\t' ? 4 : 1;
                pos++;
            }

            string body = line.Substring(pos);

            // Heading: 1..6 '#' followed by a space (or nothing).
            if (indent <= 3 && body.Length > 0 && body[0] == '#')
            {
                int level = 0;
                while (level < body.Length && body[level] == '#')
                {
                    level++;
                }

                if (level <= 6 && (level == body.Length || body[level] == ' ' || body[level] == '\t'))
                {
                    string content = body.Substring(level).Trim();
                    int end = content.Length;
                    while (end > 0 && content[end - 1] == '#')
                    {
                        end--;
                    }

                    if (end < content.Length && (end == 0 || content[end - 1] == ' ' || content[end - 1] == '\t') &&
                        (end == 0 || content[end - 1] != '\\'))
                    {
                        content = content.Substring(0, end).TrimEnd();
                    }

                    block.Kind = MdBlockKind.Heading;
                    block.Level = level;
                    ParseInline(content, false, false, block.Runs);
                    return block;
                }
            }

            // Bullet list item.
            if (body.Length >= 2 && (body[0] == '-' || body[0] == '*') && (body[1] == ' ' || body[1] == '\t'))
            {
                block.Kind = MdBlockKind.Bullet;
                block.Level = Math.Min(indent / 2, 4);
                ParseInline(body.Substring(2).Trim(), false, false, block.Runs);
                return block;
            }

            // Numbered list item: up to 9 digits, '.' or ')', whitespace.
            int digits = 0;
            while (digits < body.Length && digits < 10 && body[digits] >= '0' && body[digits] <= '9')
            {
                digits++;
            }

            if (digits >= 1 && digits <= 9 && digits + 1 < body.Length &&
                (body[digits] == '.' || body[digits] == ')') &&
                (body[digits + 1] == ' ' || body[digits + 1] == '\t'))
            {
                block.Kind = MdBlockKind.Numbered;
                block.Level = Math.Min(indent / 2, 4);
                block.Number = body.Substring(0, digits + 1);
                ParseInline(body.Substring(digits + 2).Trim(), false, false, block.Runs);
                return block;
            }

            block.Kind = MdBlockKind.Paragraph;
            ParseInline(body.TrimEnd(), false, false, block.Runs);
            return block;
        }

        private static void ParseInline(string s, bool bold, bool italic, List<MdRun> output)
        {
            StringBuilder buffer = new StringBuilder();

            // Once a search for a closing delimiter fails from position p, it also
            // fails from any later position: remember that to keep parsing linear.
            int noDoubleFrom = int.MaxValue;
            int noSingleFrom = int.MaxValue;
            bool noMoreLinks = false;

            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];

                if (c == '\\' && i + 1 < s.Length && Punctuation.IndexOf(s[i + 1]) >= 0)
                {
                    buffer.Append(s[i + 1]);
                    i += 2;
                    continue;
                }

                if (c == '[' && !noMoreLinks)
                {
                    string linkText;
                    string url;
                    int next;
                    bool exhausted;
                    bool parsed = TryParseLink(s, i, out linkText, out url, out next, out exhausted);
                    if (exhausted)
                    {
                        noMoreLinks = true;
                    }

                    if (parsed)
                    {
                        Flush(buffer, bold, italic, null, output);
                        string plain = Unescape(linkText);
                        if (IsAllowedUrl(url))
                        {
                            AddRun(output, plain, bold, italic, url);
                        }
                        else
                        {
                            AppLogger.Warn("Ссылка с недопустимой схемой показана как текст: " + url);
                            AddRun(output, plain, bold, italic, null);
                        }

                        i = next;
                        continue;
                    }
                }

                if (c == '*')
                {
                    bool doubleStar = i + 1 < s.Length && s[i + 1] == '*';
                    if (doubleStar && !bold && i + 2 < noDoubleFrom)
                    {
                        int close = FindClosingDouble(s, i + 2);
                        if (close < 0)
                        {
                            noDoubleFrom = i + 2;
                        }

                        if (close > i + 2)
                        {
                            Flush(buffer, bold, italic, null, output);
                            ParseInline(s.Substring(i + 2, close - i - 2), true, italic, output);
                            i = close + 2;
                            continue;
                        }
                    }

                    if (!italic && (!doubleStar || bold) && i + 1 < noSingleFrom)
                    {
                        int close = FindClosingSingle(s, i + 1);
                        if (close < 0 && i + 1 < s.Length && !char.IsWhiteSpace(s[i + 1]) && s[i + 1] != '*')
                        {
                            noSingleFrom = i + 1;
                        }

                        if (close > i + 1)
                        {
                            Flush(buffer, bold, italic, null, output);
                            ParseInline(s.Substring(i + 1, close - i - 1), bold, true, output);
                            i = close + 1;
                            continue;
                        }
                    }

                    if (doubleStar)
                    {
                        buffer.Append("**");
                        i += 2;
                        continue;
                    }
                }

                buffer.Append(c);
                i++;
            }

            Flush(buffer, bold, italic, null, output);
        }

        /// <summary>Index of the closing "**" for content starting at start, or -1.</summary>
        private static int FindClosingDouble(string s, int start)
        {
            if (start >= s.Length || char.IsWhiteSpace(s[start]))
            {
                return -1;
            }

            int k = start;
            while (k + 1 < s.Length)
            {
                if (s[k] == '\\' && Punctuation.IndexOf(s[k + 1]) >= 0)
                {
                    k += 2;
                    continue;
                }

                if (s[k] == '*' && s[k + 1] == '*' && k > start && !char.IsWhiteSpace(s[k - 1]))
                {
                    // For a run like "***", close on the last two stars so the inner '*' pairs up.
                    if (k + 2 < s.Length && s[k + 2] == '*')
                    {
                        return k + 1;
                    }

                    return k;
                }

                k++;
            }

            return -1;
        }

        /// <summary>Index of the closing single '*' (not part of "**"), or -1.</summary>
        private static int FindClosingSingle(string s, int start)
        {
            if (start >= s.Length || char.IsWhiteSpace(s[start]) || s[start] == '*')
            {
                return -1;
            }

            int k = start;
            while (k < s.Length)
            {
                if (s[k] == '\\' && k + 1 < s.Length && Punctuation.IndexOf(s[k + 1]) >= 0)
                {
                    k += 2;
                    continue;
                }

                if (s[k] == '*')
                {
                    if (k + 1 < s.Length && s[k + 1] == '*')
                    {
                        // "**" inside italic belongs to bold; skip the pair.
                        k += 2;
                        continue;
                    }

                    if (!char.IsWhiteSpace(s[k - 1]))
                    {
                        return k;
                    }
                }

                k++;
            }

            return -1;
        }

        private static bool TryParseLink(string s, int start, out string text, out string url, out int next, out bool exhausted)
        {
            text = null;
            url = null;
            next = start;
            exhausted = false;

            int k = start + 1;
            while (k < s.Length && s[k] != ']')
            {
                if (s[k] == '\\' && k + 1 < s.Length)
                {
                    k += 2;
                    continue;
                }

                if (s[k] == '[')
                {
                    return false;
                }

                k++;
            }

            if (k >= s.Length || k + 1 >= s.Length || s[k + 1] != '(' || k == start + 1)
            {
                return false;
            }

            int closeText = k;
            int depth = 1;
            int u = k + 2;
            while (u < s.Length)
            {
                char c = s[u];
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        break;
                    }
                }
                else if (c == ' ' || c == '\t')
                {
                    return false;
                }

                u++;
            }

            if (u >= s.Length)
            {
                exhausted = true;
                return false;
            }

            string target = s.Substring(closeText + 2, u - closeText - 2).Trim();
            if (target.StartsWith("<", StringComparison.Ordinal) && target.EndsWith(">", StringComparison.Ordinal) && target.Length >= 2)
            {
                target = target.Substring(1, target.Length - 2);
            }

            if (target.Length == 0)
            {
                return false;
            }

            text = s.Substring(start + 1, closeText - start - 1);
            url = target;
            next = u + 1;
            return true;
        }

        internal static bool IsAllowedUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }

            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto;
        }

        private static string Unescape(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length && Punctuation.IndexOf(s[i + 1]) >= 0)
                {
                    i++;
                }

                sb.Append(s[i]);
            }

            return sb.ToString();
        }

        private static void Flush(StringBuilder buffer, bool bold, bool italic, string url, List<MdRun> output)
        {
            if (buffer.Length > 0)
            {
                AddRun(output, buffer.ToString(), bold, italic, url);
                buffer.Length = 0;
            }
        }

        private static void AddRun(List<MdRun> output, string text, bool bold, bool italic, string url)
        {
            if (text.Length == 0)
            {
                return;
            }

            MdRun run = new MdRun();
            run.Text = text;
            run.Bold = bold;
            run.Italic = italic;
            run.Url = url;
            output.Add(run);
        }
    }

    /// <summary>Renders parsed markdown (or plain text) into a RichTextBox.</summary>
    /// <summary>Colours of the rendered text; Empty keeps the box colour.</summary>
    internal sealed class TextPalette
    {
        internal Color Link;
        internal Color Heading;
        internal Color Strong;
        internal Color Marker;
    }

    internal sealed class RichTextRenderer : IDisposable
    {
        private static readonly float[] HeadingSizes = { 13.5f, 12.5f, 11.5f, 11f, 10.5f, 10.5f };
        private readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        private readonly string familyName;
        private readonly float baseSize;

        internal RichTextRenderer(string familyName, float baseSize)
        {
            this.familyName = familyName;
            this.baseSize = baseSize;
        }

        internal Font BaseFont
        {
            get { return GetFont(baseSize, FontStyle.Regular); }
        }

        internal List<LinkRange> RenderPlain(RichTextBox box, string text, TextPalette palette)
        {
            box.Clear();
            box.Font = BaseFont;
            box.Text = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            box.SelectAll();
            SetParagraph(box, 0, 0, 0, 0, LineSpacing, null);
            box.Select(0, 0);
            return new List<LinkRange>();
        }

        // Paragraph metrics in twips (1/20 pt); RichEdit scales them with the DPI itself.
        private const int LineSpacing = 25;          // 1.25 lines (rule 5: value / 20 lines)
        private const int BlankHeight = 150;         // an empty source line = 7.5 pt gap
        private const int HeadingBefore = 140;
        private const int HeadingAfter = 60;
        private const int ItemAfter = 50;
        private const int ListIndent = 300;          // per nesting level
        private const int MarkerWidth = 280;         // minimum bullet/number column
        private const int MarkerGap = 110;           // space between a number and its text

        /// <summary>
        /// Width of the marker column in twips: wide enough for the widest bold number
        /// ("10.", "125."), so the text after the tab never jumps to the next tab stop.
        /// </summary>
        private int MarkerColumn(RichTextBox box, List<MdBlock> blocks)
        {
            string widest = null;
            foreach (MdBlock block in blocks)
            {
                if (block.Kind == MdBlockKind.Numbered && block.Number != null &&
                    (widest == null || block.Number.Length > widest.Length))
                {
                    widest = block.Number;
                }
            }

            if (widest == null)
            {
                return MarkerWidth;
            }

            using (Font bold = new Font(familyName, baseSize, FontStyle.Bold))
            using (Graphics g = box.CreateGraphics())
            {
                // Measure with 0 in place of every digit: the widest digit in most fonts.
                string sample = new string('0', widest.Length - 1) + ".";
                int px = TextRenderer.MeasureText(g, sample, bold, new Size(10000, 1000), TextFormatFlags.NoPadding).Width;
                int twips = (int)Math.Ceiling(px * 1440.0 / Math.Max(1f, g.DpiX));
                return Math.Max(MarkerWidth, twips + MarkerGap);
            }
        }

        /// <summary>
        /// Renders markdown by building one RTF document and assigning it at once:
        /// fast even for 200 000 characters. Paragraph metrics are in twips.
        /// </summary>
        internal List<LinkRange> RenderMarkdown(RichTextBox box, List<MdBlock> blocks, TextPalette palette)
        {
            Color text = box.ForeColor;
            Color[] colors =
            {
                text,
                palette.Link.IsEmpty ? text : palette.Link,
                palette.Heading.IsEmpty ? text : palette.Heading,
                palette.Strong.IsEmpty ? text : palette.Strong,
                palette.Marker.IsEmpty ? text : palette.Marker
            };

            StringBuilder rtf = new StringBuilder(4096);
            rtf.Append(@"{\rtf1\ansi\ansicpg1252\deff0\uc1{\fonttbl{\f0\fnil ");
            AppendEscaped(rtf, familyName);
            rtf.Append(@";}}{\colortbl ;");
            foreach (Color c in colors)
            {
                rtf.Append(@"\red").Append(c.R.ToString(CultureInfo.InvariantCulture))
                   .Append(@"\green").Append(c.G.ToString(CultureInfo.InvariantCulture))
                   .Append(@"\blue").Append(c.B.ToString(CultureInfo.InvariantCulture)).Append(';');
            }

            rtf.Append('}');

            int markerWidth = MarkerColumn(box, blocks);
            List<LinkRange> links = new List<LinkRange>();
            int offset = 0; // position in the plain text of the box
            int baseHalfPoints = HalfPoints(baseSize);

            for (int b = 0; b < blocks.Count; b++)
            {
                MdBlock block = blocks[b];
                MdBlock next = b + 1 < blocks.Count ? blocks[b + 1] : null;
                if (b > 0)
                {
                    rtf.Append("\\par\r\n");
                    offset++;
                }

                rtf.Append(@"\pard");
                int halfPoints = baseHalfPoints;
                bool heading = block.Kind == MdBlockKind.Heading;
                switch (block.Kind)
                {
                    case MdBlockKind.Blank:
                        // Exact height: blank lines become even gaps instead of full text lines.
                        rtf.Append(@"\sl-").Append(BlankHeight).Append(@"\slmult0");
                        break;

                    case MdBlockKind.Heading:
                        halfPoints = HalfPoints(HeadingSizes[Math.Max(1, Math.Min(6, block.Level)) - 1]);
                        rtf.Append(@"\sb").Append(b == 0 ? 0 : HeadingBefore).Append(@"\sa").Append(HeadingAfter);
                        AppendLineSpacing(rtf);
                        break;

                    case MdBlockKind.Bullet:
                    case MdBlockKind.Numbered:
                        int indent = ListIndent * block.Level + markerWidth;
                        bool lastItem = next == null || (next.Kind != MdBlockKind.Bullet && next.Kind != MdBlockKind.Numbered);
                        rtf.Append(@"\li").Append(indent).Append(@"\fi-").Append(markerWidth).Append(@"\tx").Append(indent);
                        rtf.Append(@"\sa").Append(lastItem ? 0 : ItemAfter);
                        AppendLineSpacing(rtf);
                        break;

                    default:
                        AppendLineSpacing(rtf);
                        break;
                }

                rtf.Append(@"\f0\fs").Append(halfPoints).Append(@"\cf1 ");

                if (block.Kind == MdBlockKind.Bullet || block.Kind == MdBlockKind.Numbered)
                {
                    string marker = block.Kind == MdBlockKind.Bullet ? ((char)0x2022).ToString() : block.Number;
                    rtf.Append(@"{\b\cf5 ");
                    AppendEscaped(rtf, marker);
                    rtf.Append(@"}\tab ");
                    offset += marker.Length + 1;
                }

                foreach (MdRun run in block.Runs)
                {
                    string runText = run.Text.Replace('\n', ' ');
                    int color = 1;
                    if (run.Url != null)
                    {
                        color = 2;
                        LinkRange link = new LinkRange();
                        link.Start = offset;
                        link.Length = runText.Length;
                        link.Url = run.Url;
                        links.Add(link);
                    }
                    else if (heading)
                    {
                        color = 3;
                    }
                    else if (run.Bold)
                    {
                        color = 4;
                    }

                    rtf.Append('{');
                    if (heading || run.Bold) rtf.Append(@"\b");
                    if (run.Italic) rtf.Append(@"\i");
                    if (run.Url != null) rtf.Append(@"\ul");
                    rtf.Append(@"\cf").Append(color).Append(' ');
                    AppendEscaped(rtf, runText);
                    rtf.Append('}');
                    offset += runText.Length;
                }
            }

            // RichEdit drops the tab stops of a final paragraph that has no \par, so a
            // list item at the very end lost its marker column. Closing it with \par
            // keeps them; RichEdit swallows that last mark, adding no empty line.
            rtf.Append("\\par}");

            box.Clear();
            box.Font = BaseFont;
            box.Rtf = rtf.ToString();
            box.Select(0, 0);
            return links;
        }

        private static int HalfPoints(float points)
        {
            return (int)Math.Round(points * 2);
        }

        private static void AppendLineSpacing(StringBuilder rtf)
        {
            // \slN\slmult1: N/240 lines.
            rtf.Append(@"\sl").Append(LineSpacing * 12).Append(@"\slmult1");
        }

        private static void AppendEscaped(StringBuilder rtf, string value)
        {
            foreach (char ch in value)
            {
                if (ch == '\\' || ch == '{' || ch == '}')
                {
                    rtf.Append('\\').Append(ch);
                }
                else if (ch == '\t')
                {
                    rtf.Append(@"\tab ");
                }
                else if (ch < 0x20)
                {
                    rtf.Append(' ');
                }
                else if (ch < 0x80)
                {
                    rtf.Append(ch);
                }
                else
                {
                    rtf.Append(@"\u").Append(((short)ch).ToString(CultureInfo.InvariantCulture)).Append('?');
                }
            }
        }

        /// <summary>
        /// EM_SETPARAFORMAT for the selection. lineSpacing &gt; 0: multiple of 1/20 line;
        /// lineSpacing &lt; 0: exact height in twips. Hanging indent: the first line
        /// starts at startIndent, the next ones at startIndent + hanging.
        /// </summary>
        private static void SetParagraph(RichTextBox box, int startIndent, int hanging, int spaceBefore, int spaceAfter,
            int lineSpacing, int[] tabs)
        {
            NativeMethods.PARAFORMAT2 pf = new NativeMethods.PARAFORMAT2();
            pf.cbSize = Marshal.SizeOf(typeof(NativeMethods.PARAFORMAT2));
            pf.rgxTabs = new int[32];
            pf.dwMask = NativeMethods.PFM_STARTINDENT | NativeMethods.PFM_OFFSET | NativeMethods.PFM_SPACEBEFORE |
                        NativeMethods.PFM_SPACEAFTER | NativeMethods.PFM_LINESPACING | NativeMethods.PFM_TABSTOPS;
            pf.dxStartIndent = startIndent;
            pf.dxOffset = hanging;
            pf.dySpaceBefore = spaceBefore;
            pf.dySpaceAfter = spaceAfter;
            if (lineSpacing > 0)
            {
                pf.bLineSpacingRule = 5;
                pf.dyLineSpacing = lineSpacing;
            }
            else
            {
                pf.bLineSpacingRule = 4;
                pf.dyLineSpacing = -lineSpacing;
            }

            if (tabs != null)
            {
                pf.cTabCount = (short)Math.Min(tabs.Length, 32);
                Array.Copy(tabs, pf.rgxTabs, pf.cTabCount);
            }

            NativeMethods.SendMessage(box.Handle, NativeMethods.EM_SETPARAFORMAT, IntPtr.Zero, ref pf);
        }

        private Font GetFont(float size, FontStyle style)
        {
            string key = size.ToString(CultureInfo.InvariantCulture) + "|" + ((int)style).ToString(CultureInfo.InvariantCulture);
            Font font;
            if (!fonts.TryGetValue(key, out font))
            {
                font = new Font(familyName, size, style, GraphicsUnit.Point);
                fonts.Add(key, font);
            }

            return font;
        }

        public void Dispose()
        {
            foreach (Font f in fonts.Values)
            {
                f.Dispose();
            }

            fonts.Clear();
        }
    }
}
