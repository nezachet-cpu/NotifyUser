using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NotifyUser
{
    /// <summary>
    /// Colours and shapes of one window design. Three designs are built in:
    /// Fluent (light, Windows 11 dialog style), Midnight (dark, brand navy with
    /// gradient accents) and Aurora (gradient header band, pill buttons).
    /// </summary>
    internal sealed class Theme
    {
        internal string Name;
        internal bool Dark;

        internal Color Window;
        internal Color Text;
        internal Color Link;
        internal Color Title;

        /// <summary>Markdown headings and bold text, list markers.</summary>
        internal Color Heading;
        internal Color Strong;
        internal Color Marker;

        /// <summary>Background and border of the text card (textStyle=card).</summary>
        internal Color Surface;
        internal Color SurfaceBorder;

        /// <summary>Header band gradient; Empty for a header in the window colour.</summary>
        internal Color BandStart = Color.Empty;
        internal Color BandEnd = Color.Empty;

        internal Color Footer;
        internal Color FooterLine;

        internal Color AccentStart;
        internal Color AccentEnd;
        internal Color AccentText;

        internal Color SecondaryBack;
        internal Color SecondaryHover;
        internal Color SecondaryBorder;
        internal Color SecondaryText;

        internal Color DisabledBack;
        internal Color DisabledBorder;
        internal Color DisabledText;

        internal Color Track;
        internal Color Focus;

        /// <summary>Title bar colours (Windows 11); Empty keeps the system colour.</summary>
        internal Color Caption = Color.Empty;
        internal Color CaptionText = Color.Empty;
        internal Color Border = Color.Empty;

        /// <summary>Corner radius at 96 DPI; negative means a pill (half the height).</summary>
        internal float ButtonRadius;

        /// <summary>Draw the logo on a white rounded plate (for the gradient band).</summary>
        internal bool LogoPlate;

        /// <summary>Repaint the dark wordmark of the built-in logo in white.</summary>
        internal bool LightWordmark;

        internal float TitleSize;

        internal bool HasBand
        {
            get { return !BandStart.IsEmpty; }
        }

        internal static Theme Create(ThemeMode mode)
        {
            if (mode == ThemeMode.Auto)
            {
                mode = SystemUsesDarkApps() ? ThemeMode.Midnight : ThemeMode.Fluent;
            }

            switch (mode)
            {
                case ThemeMode.Midnight: return Midnight();
                case ThemeMode.Aurora: return Aurora();
                default: return Fluent();
            }
        }

        private static Color Brand1
        {
            get { return Color.FromArgb(0, 150, 255); }
        }

        private static Color Brand2
        {
            get { return Color.FromArgb(124, 58, 237); }
        }

        private static Theme Fluent()
        {
            Theme t = new Theme();
            t.Name = "fluent";
            t.Window = Color.White;
            t.Text = Color.FromArgb(58, 58, 68);
            t.Heading = Color.FromArgb(22, 22, 28);
            t.Strong = Color.FromArgb(22, 22, 28);
            t.Marker = Color.FromArgb(62, 104, 246);
            t.Surface = Color.FromArgb(247, 248, 250);
            t.SurfaceBorder = Color.FromArgb(230, 231, 236);
            t.Link = Color.FromArgb(0, 95, 184);
            t.Title = Color.FromArgb(22, 22, 28);
            t.Footer = Color.FromArgb(243, 243, 246);
            t.FooterLine = Color.FromArgb(229, 229, 234);
            t.AccentStart = Brand1;
            t.AccentEnd = Brand2;
            t.AccentText = Color.White;
            t.SecondaryBack = Color.FromArgb(253, 253, 253);
            t.SecondaryHover = Color.FromArgb(246, 246, 248);
            t.SecondaryBorder = Color.FromArgb(208, 208, 214);
            t.SecondaryText = Color.FromArgb(28, 28, 32);
            t.DisabledBack = Color.FromArgb(228, 228, 233);
            t.DisabledBorder = Color.FromArgb(218, 218, 224);
            t.DisabledText = Color.FromArgb(140, 140, 150);
            t.Track = Color.FromArgb(225, 225, 232);
            t.Focus = Color.FromArgb(22, 22, 28);
            t.Caption = Color.White;
            t.ButtonRadius = 5f;
            t.TitleSize = 15f;
            return t;
        }

        private static Theme Midnight()
        {
            Theme t = new Theme();
            t.Name = "midnight";
            t.Dark = true;
            t.Window = Color.FromArgb(13, 19, 46);
            t.Text = Color.FromArgb(196, 204, 230);
            t.Heading = Color.White;
            t.Strong = Color.White;
            t.Marker = Color.FromArgb(110, 170, 255);
            t.Surface = Color.FromArgb(20, 28, 62);
            t.SurfaceBorder = Color.FromArgb(38, 50, 96);
            t.Link = Color.FromArgb(110, 186, 255);
            t.Title = Color.White;
            t.Footer = Color.FromArgb(9, 13, 33);
            t.FooterLine = Color.FromArgb(32, 42, 82);
            t.AccentStart = Brand1;
            t.AccentEnd = Brand2;
            t.AccentText = Color.White;
            t.SecondaryBack = Color.FromArgb(24, 33, 66);
            t.SecondaryHover = Color.FromArgb(32, 43, 84);
            t.SecondaryBorder = Color.FromArgb(52, 64, 112);
            t.SecondaryText = Color.FromArgb(214, 220, 240);
            t.DisabledBack = Color.FromArgb(26, 33, 62);
            t.DisabledBorder = Color.FromArgb(38, 47, 84);
            t.DisabledText = Color.FromArgb(96, 106, 142);
            t.Track = Color.FromArgb(28, 36, 70);
            t.Focus = Color.White;
            t.Caption = Color.FromArgb(9, 13, 33);
            t.CaptionText = Color.FromArgb(214, 220, 240);
            t.Border = Color.FromArgb(44, 56, 104);
            t.ButtonRadius = 8f;
            t.LightWordmark = true;
            t.TitleSize = 15f;
            return t;
        }

        private static Theme Aurora()
        {
            Theme t = new Theme();
            t.Name = "aurora";
            t.Window = Color.White;
            t.Text = Color.FromArgb(62, 64, 80);
            t.Heading = Color.FromArgb(28, 28, 44);
            t.Strong = Color.FromArgb(28, 28, 44);
            t.Marker = Color.FromArgb(124, 58, 237);
            t.Surface = Color.FromArgb(248, 246, 255);
            t.SurfaceBorder = Color.FromArgb(232, 226, 252);
            t.Link = Color.FromArgb(96, 52, 224);
            t.Title = Color.White;
            t.BandStart = Color.FromArgb(0, 132, 255);
            t.BandEnd = Color.FromArgb(124, 58, 237);
            t.Footer = Color.White;
            t.FooterLine = Color.FromArgb(236, 236, 244);
            t.AccentStart = Brand1;
            t.AccentEnd = Brand2;
            t.AccentText = Color.White;
            t.SecondaryBack = Color.White;
            t.SecondaryHover = Color.FromArgb(246, 244, 255);
            t.SecondaryBorder = Color.FromArgb(200, 190, 240);
            t.SecondaryText = Color.FromArgb(76, 48, 180);
            t.DisabledBack = Color.FromArgb(236, 236, 242);
            t.DisabledBorder = Color.FromArgb(226, 226, 234);
            t.DisabledText = Color.FromArgb(150, 150, 164);
            t.Track = Color.FromArgb(236, 236, 244);
            t.Focus = Color.FromArgb(76, 48, 180);
            t.Caption = Color.FromArgb(0, 132, 255);
            t.CaptionText = Color.White;
            t.ButtonRadius = -1f;
            t.LogoPlate = true;
            t.TitleSize = 16f;
            return t;
        }

        /// <summary>Windows "app mode" setting of the current user (HKCU).</summary>
        internal static bool SystemUsesDarkApps()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    return value is int && (int)value == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Applies the title bar colours and rounded corners; unsupported attributes are ignored.</summary>
        internal void ApplyWindowChrome(IntPtr hwnd)
        {
            try
            {
                int dark = Dark ? 1 : 0;
                if (NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4) != 0)
                {
                    NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, 4);
                }

                int round = NativeMethods.DWMWCP_ROUND;
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
                SetColor(hwnd, NativeMethods.DWMWA_CAPTION_COLOR, Caption);
                SetColor(hwnd, NativeMethods.DWMWA_TEXT_COLOR, CaptionText);
                SetColor(hwnd, NativeMethods.DWMWA_BORDER_COLOR, Border);
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        private static void SetColor(IntPtr hwnd, int attribute, Color color)
        {
            if (color.IsEmpty)
            {
                return;
            }

            int colorRef = color.R | (color.G << 8) | (color.B << 16);
            NativeMethods.DwmSetWindowAttribute(hwnd, attribute, ref colorRef, 4);
        }

        /// <summary>Dark scroll bars for a control (Windows 10 1809+).</summary>
        internal void ApplyControlTheme(Control control)
        {
            if (!Dark)
            {
                return;
            }

            try
            {
                NativeMethods.SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        /// <summary>Copy of the built-in logo whose dark navy wordmark is painted white.</summary>
        internal static Bitmap WithLightWordmark(Image logo)
        {
            Bitmap copy = new Bitmap(logo.Width, logo.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(copy))
            {
                g.DrawImage(logo, 0, 0, logo.Width, logo.Height);
            }

            Rectangle all = new Rectangle(0, 0, copy.Width, copy.Height);
            BitmapData data = copy.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                byte[] pixels = new byte[data.Stride * copy.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                for (int i = 0; i + 3 < pixels.Length; i += 4)
                {
                    // BGRA: the wordmark is near (0, 25, 65); the emblem is bright blue/violet/white.
                    if (pixels[i + 3] != 0 && pixels[i + 2] < 60 && pixels[i + 1] < 80 && pixels[i] < 120)
                    {
                        pixels[i] = 255;
                        pixels[i + 1] = 255;
                        pixels[i + 2] = 255;
                    }
                }

                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            finally
            {
                copy.UnlockBits(data);
            }

            return copy;
        }

        internal static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }

            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static Color Mix(Color a, Color b, float amount)
        {
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * amount),
                (int)Math.Round(a.G + (b.G - a.G) * amount),
                (int)Math.Round(a.B + (b.B - a.B) * amount));
        }
    }

    /// <summary>Owner-drawn button: gradient accent (primary) or outlined (secondary).</summary>
    internal sealed class ThemedButton : Button
    {
        private readonly Theme theme;
        private readonly bool primary;
        private bool hover;
        private bool pressed;

        internal ThemedButton(Theme theme, bool primary)
        {
            this.theme = theme;
            this.primary = primary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            UiScale = 1f;
        }

        internal float UiScale { get; set; }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                pressed = true;
                Invalidate();
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : theme.Footer);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = theme.ButtonRadius < 0 ? r.Height / 2f : theme.ButtonRadius * UiScale;
            Color textColor;

            using (GraphicsPath path = Theme.RoundedRect(r, radius))
            {
                if (!Enabled)
                {
                    using (SolidBrush brush = new SolidBrush(theme.DisabledBack))
                    using (Pen pen = new Pen(theme.DisabledBorder))
                    {
                        g.FillPath(brush, path);
                        g.DrawPath(pen, path);
                    }

                    textColor = theme.DisabledText;
                }
                else if (primary)
                {
                    Color a = theme.AccentStart;
                    Color b = theme.AccentEnd;
                    if (pressed)
                    {
                        a = Theme.Mix(a, Color.Black, 0.15f);
                        b = Theme.Mix(b, Color.Black, 0.15f);
                    }
                    else if (hover)
                    {
                        a = Theme.Mix(a, Color.White, 0.12f);
                        b = Theme.Mix(b, Color.White, 0.12f);
                    }

                    using (LinearGradientBrush brush = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), a, b, LinearGradientMode.Horizontal))
                    {
                        g.FillPath(brush, path);
                    }

                    // Soft top highlight gives the button some depth.
                    using (GraphicsPath top = Theme.RoundedRect(new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height / 2f), Math.Max(0, radius - 1)))
                    using (SolidBrush shine = new SolidBrush(Color.FromArgb(theme.Dark ? 28 : 22, Color.White)))
                    {
                        g.FillPath(shine, top);
                    }

                    textColor = theme.AccentText;
                }
                else
                {
                    Color back = pressed ? Theme.Mix(theme.SecondaryHover, theme.SecondaryBorder, 0.35f)
                        : hover ? theme.SecondaryHover : theme.SecondaryBack;
                    using (SolidBrush brush = new SolidBrush(back))
                    using (Pen pen = new Pen(theme.SecondaryBorder))
                    {
                        g.FillPath(brush, path);
                        g.DrawPath(pen, path);
                    }

                    textColor = theme.SecondaryText;
                }
            }

            if (Focused && ShowFocusCues && Enabled)
            {
                float w = Math.Max(1.5f, 2f * UiScale);
                RectangleF fr = RectangleF.Inflate(r, -w / 2f - 1f, -w / 2f - 1f);
                float fradius = theme.ButtonRadius < 0 ? fr.Height / 2f : Math.Max(0, radius - 1.5f);
                using (GraphicsPath focus = Theme.RoundedRect(fr, fradius))
                using (Pen pen = new Pen(primary ? Color.FromArgb(220, Color.White) : theme.Focus, w))
                {
                    g.DrawPath(pen, focus);
                }
            }

            TextRenderer.DrawText(g, Text, Font, new Rectangle(4, 0, Width - 8, Height), textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Header: logo above the title, on the window colour or on a gradient band.</summary>
    internal sealed class HeaderPanel : Panel
    {
        private const int PadX = 24;
        private const int PadTop = 16;
        private const int LogoHeight = 26;
        private const int PlateLogoHeight = 22;
        private const int Gap = 10;
        private const int PadBottom = 4;
        private const int BandPadBottom = 16;

        private readonly Theme theme;
        private readonly Image logo;
        private readonly string title;
        private readonly Font titleFont;

        internal HeaderPanel(Theme theme, Image logo, string title, Font titleFont)
        {
            this.theme = theme;
            this.logo = logo;
            this.title = title;
            this.titleFont = titleFont;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = theme.Window;
            UiScale = 1f;
        }

        internal float UiScale { get; set; }

        internal bool HasContent
        {
            get { return logo != null || title != null; }
        }

        private int S(int value)
        {
            return (int)Math.Round(value * UiScale);
        }

        private Size LogoSize(int maxWidth)
        {
            if (logo == null)
            {
                return Size.Empty;
            }

            int h = S(theme.LogoPlate ? PlateLogoHeight : LogoHeight);
            int w = (int)Math.Round(logo.Width * (double)h / Math.Max(1, logo.Height));
            if (w > maxWidth && maxWidth > 0)
            {
                h = (int)Math.Round(h * (double)maxWidth / w);
                w = maxWidth;
            }

            return new Size(w, h);
        }

        private Size PlateSize(Size logoSize)
        {
            return theme.LogoPlate ? new Size(logoSize.Width + S(24), logoSize.Height + S(14)) : logoSize;
        }

        private int TitleHeight(int width)
        {
            if (title == null)
            {
                return 0;
            }

            Size measured = TextRenderer.MeasureText(title, titleFont, new Size(Math.Max(1, width), 10000),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
            int line = TextRenderer.MeasureText("Ag", titleFont, new Size(10000, 10000), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height;
            return Math.Min(measured.Height, line * 2);
        }

        internal int MeasureHeight(int width)
        {
            if (!HasContent)
            {
                return 0;
            }

            int inner = width - 2 * S(PadX);
            int h = S(PadTop);
            if (logo != null)
            {
                h += PlateSize(LogoSize(inner)).Height;
                if (title != null)
                {
                    h += S(Gap);
                }
            }

            h += TitleHeight(inner);
            h += S(theme.HasBand ? BandPadBottom : PadBottom);
            return h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Rectangle all = ClientRectangle;
            if (theme.HasBand && all.Width > 0 && all.Height > 0)
            {
                using (LinearGradientBrush band = new LinearGradientBrush(all, theme.BandStart, theme.BandEnd, 15f))
                {
                    g.FillRectangle(band, all);
                }

                // A soft light spot in the top right corner.
                using (GraphicsPath spot = new GraphicsPath())
                {
                    RectangleF ellipse = new RectangleF(all.Width * 0.55f, -all.Height * 0.9f, all.Width * 0.8f, all.Height * 1.8f);
                    spot.AddEllipse(ellipse);
                    using (PathGradientBrush glow = new PathGradientBrush(spot))
                    {
                        glow.CenterColor = Color.FromArgb(70, Color.White);
                        glow.SurroundColors = new Color[] { Color.FromArgb(0, Color.White) };
                        g.FillPath(glow, spot);
                    }
                }
            }
            else
            {
                g.Clear(theme.Window);
                if (theme.Dark && all.Width > 0 && all.Height > 0)
                {
                    // Brand glow behind the logo; it fades out before the header ends.
                    using (GraphicsPath spot = new GraphicsPath())
                    {
                        float ry = all.Height * 0.6f;
                        float rx = Math.Min(all.Width * 0.45f, ry * 4f);
                        float cy = all.Height * 0.38f;
                        spot.AddEllipse(S(PadX) + rx * 0.35f - rx, cy - ry, rx * 2, ry * 2);
                        using (PathGradientBrush glow = new PathGradientBrush(spot))
                        {
                            glow.CenterColor = Color.FromArgb(46, theme.AccentStart);
                            glow.SurroundColors = new Color[] { Color.FromArgb(0, theme.Window) };
                            g.FillPath(glow, spot);
                        }
                    }
                }
            }

            int padX = S(PadX);
            int inner = all.Width - 2 * padX;
            int y = S(PadTop);
            if (logo != null)
            {
                Size logoSize = LogoSize(inner);
                Size plate = PlateSize(logoSize);
                if (theme.LogoPlate)
                {
                    using (GraphicsPath path = Theme.RoundedRect(new RectangleF(padX, y, plate.Width, plate.Height), S(10)))
                    using (SolidBrush white = new SolidBrush(Color.White))
                    {
                        g.FillPath(white, path);
                    }
                }

                g.DrawImage(logo, new Rectangle(padX + (plate.Width - logoSize.Width) / 2, y + (plate.Height - logoSize.Height) / 2,
                    logoSize.Width, logoSize.Height));
                y += plate.Height + (title != null ? S(Gap) : 0);
            }

            if (title != null)
            {
                int h = TitleHeight(inner);
                TextRenderer.DrawText(g, title, titleFont, new Rectangle(padX, y, inner, h), theme.Title,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>Button bar with a top divider and a thin countdown progress line.</summary>
    internal sealed class FooterPanel : Panel
    {
        private readonly Theme theme;
        private float progress = -1f;

        internal FooterPanel(Theme theme)
        {
            this.theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = theme.Footer;
            UiScale = 1f;
        }

        internal float UiScale { get; set; }

        /// <summary>0..1 share of the countdown that is left; negative hides the line.</summary>
        internal float Progress
        {
            get { return progress; }
            set
            {
                float v = value < 0 ? -1f : Math.Min(1f, value);
                if (Math.Abs(v - progress) > 0.0005f)
                {
                    progress = v;
                    Invalidate(new Rectangle(0, 0, Width, (int)Math.Ceiling(3 * UiScale) + 1));
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Footer);
            using (Pen line = new Pen(theme.FooterLine))
            {
                g.DrawLine(line, 0, 0, Width, 0);
            }

            if (progress >= 0 && Width > 0)
            {
                int h = Math.Max(2, (int)Math.Round(3 * UiScale));
                using (SolidBrush track = new SolidBrush(theme.Track))
                {
                    g.FillRectangle(track, 0, 0, Width, h);
                }

                int w = (int)Math.Round(Width * progress);
                if (w > 0)
                {
                    using (LinearGradientBrush brush = new LinearGradientBrush(new Rectangle(0, 0, Width, h), theme.AccentStart, theme.AccentEnd, LinearGradientMode.Horizontal))
                    {
                        g.FillRectangle(brush, 0, 0, w, h);
                    }
                }
            }
        }
    }

    /// <summary>Hosts the message text: plain, on a rounded card, or with an accent stripe.</summary>
    internal sealed class TextHostPanel : Panel
    {
        private readonly Theme theme;
        private readonly TextStyleMode style;
        private int contentHeight;

        internal TextHostPanel(Theme theme, TextStyleMode style)
        {
            this.theme = theme;
            this.style = style;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = theme.Window;
            UiScale = 1f;
        }

        internal float UiScale { get; set; }

        internal TextStyleMode Style
        {
            get { return style; }
        }

        /// <summary>Background of the text itself.</summary>
        internal Color TextBackColor
        {
            get { return style == TextStyleMode.Card ? theme.Surface : theme.Window; }
        }

        /// <summary>Height of the rendered text (from RichTextBox.ContentsResized).</summary>
        internal int ContentHeight
        {
            get { return contentHeight; }
            set
            {
                if (value != contentHeight)
                {
                    contentHeight = value;
                    if (style == TextStyleMode.Accent)
                    {
                        Invalidate();
                    }
                }
            }
        }

        private int S(int value)
        {
            return (int)Math.Round(value * UiScale);
        }

        /// <summary>Padding that places the text box for this style.</summary>
        internal Padding TextPadding(int pad, int top)
        {
            switch (style)
            {
                case TextStyleMode.Card:
                    return new Padding(pad + S(16), top + S(12), pad + S(6), S(14) + S(10));
                case TextStyleMode.Accent:
                    return new Padding(pad + S(3) + S(14), top, S(12), S(12));
                default:
                    return new Padding(pad, top, S(12), S(12));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Window);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            int left = Padding.Left;
            if (style == TextStyleMode.Card)
            {
                RectangleF card = new RectangleF(left - S(16) + 0.5f, Padding.Top - S(12) + 0.5f,
                    Width - (left - S(16)) - (Padding.Right - S(6)) - 1f, Height - (Padding.Top - S(12)) - S(14) - 1f);
                if (card.Width > 2 && card.Height > 2)
                {
                    using (GraphicsPath path = Theme.RoundedRect(card, S(10)))
                    using (SolidBrush brush = new SolidBrush(theme.Surface))
                    using (Pen pen = new Pen(theme.SurfaceBorder))
                    {
                        g.FillPath(brush, path);
                        g.DrawPath(pen, path);
                    }
                }
            }
            else if (style == TextStyleMode.Accent)
            {
                int x = left - S(14) - S(3);
                int top = Padding.Top + S(2);
                int available = Height - top - Padding.Bottom;
                int h = Math.Min(available, Math.Max(S(20), contentHeight - S(4)));
                if (h > 0)
                {
                    RectangleF stripe = new RectangleF(x, top, S(3), h);
                    using (GraphicsPath path = Theme.RoundedRect(stripe, S(3) / 2f))
                    using (LinearGradientBrush brush = new LinearGradientBrush(
                        new RectangleF(x, top - 1, S(3), h + 2), theme.AccentStart, theme.AccentEnd, LinearGradientMode.Vertical))
                    {
                        g.FillPath(brush, path);
                    }
                }
            }
        }
    }
}
