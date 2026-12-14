using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NotifyUser
{
    /// <summary>
    /// Notification window. Fixed size, always on top, cannot be moved. Buttons
    /// stay locked until the countdown ends. The window never exceeds the working
    /// area of the primary screen, so the buttons are always reachable.
    /// </summary>
    internal sealed class NotifyForm : Form
    {
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_MOVING = 0x0216;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WM_DPICHANGED = 0x02E0;
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int HTCAPTION = 2;
        private const int SC_SIZE = 0xF000;
        private const int SC_MOVE = 0xF010;
        private const int SC_MINIMIZE = 0xF020;
        private const int SC_MAXIMIZE = 0xF030;
        private const int SC_CLOSE = 0xF060;
        private const int SC_RESTORE = 0xF120;
        private const int VK_F4 = 0x73;

        private const int Pad = 24;
        private const int ButtonHeight = 36;
        private const int ButtonMinWidth = 120;
        private const int ButtonGap = 8;
        private const int ButtonBarPad = 12;
        private const int MinAutoClientHeight = 240;
        private const double MaxAutoHeightShare = 0.85;

        private readonly NotifyConfig config;
        private readonly TextContent content;
        private readonly Image logo;
        private readonly Bitmap themedLogo;
        private readonly Theme theme;
        private readonly RichTextRenderer renderer;
        private readonly Font titleFont;
        private readonly Font buttonFont;

        private HeaderPanel header;
        private TextHostPanel textHost;
        private RichTextBox textBox;
        private FooterPanel buttonBar;
        private ThemedButton primaryButton;
        private ThemedButton secondaryButton;
        private Timer timer;
        private readonly Stopwatch clock = new Stopwatch();

        private List<LinkRange> links = new List<LinkRange>();
        private Size desiredSize;
        private bool buttonsUnlocked;
        private int shownCountdown = -1;
        private bool closingByCode;
        private ChildOutcome outcome = ChildOutcome.SystemClose;

        internal NotifyForm(NotifyConfig config, TextContent content, Image logo, bool builtInLogo)
        {
            this.config = config;
            this.content = content;
            theme = Theme.Create(config.Theme);
            if (logo != null && builtInLogo && theme.LightWordmark)
            {
                themedLogo = Theme.WithLightWordmark(logo);
            }

            this.logo = themedLogo ?? logo;
            AppLogger.Info("Дизайн окна: " + theme.Name + (config.Theme == ThemeMode.Auto ? " (auto)" : string.Empty) + ".");
            renderer = new RichTextRenderer("Segoe UI", 10.5f);
            titleFont = new Font("Segoe UI Semibold", theme.TitleSize, FontStyle.Regular, GraphicsUnit.Point);
            buttonFont = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point);
            BuildUi();
        }

        /// <summary>How the window was closed.</summary>
        internal ChildOutcome Outcome
        {
            get { return outcome; }
        }

        private void BuildUi()
        {
            SuspendLayout();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = renderer.BaseFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = config.AllowUserClose;
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = theme.Window;
            Text = config.ShowTitle ? config.Title : NotifyConfig.HiddenTitleWindowText;
            ClientSize = new Size(config.Width, config.Height);
            KeyPreview = false;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(AppPaths.ExePath);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Не удалось загрузить иконку окна: " + ex.Message);
            }

            // Text area (Dock = Fill) is added first so it is docked last.
            textHost = new TextHostPanel(theme, config.TextStyle);
            textHost.Dock = DockStyle.Fill;

            textBox = new CaretlessRichTextBox();
            textBox.ReadOnly = true;
            textBox.BorderStyle = BorderStyle.None;
            textBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            textBox.WordWrap = true;
            textBox.DetectUrls = false;
            textBox.Dock = DockStyle.Fill;
            textBox.BackColor = textHost.TextBackColor;
            textBox.ForeColor = theme.Text;
            textBox.Font = renderer.BaseFont;
            textBox.ShortcutsEnabled = true;
            textBox.MouseUp += OnTextMouseUp;
            textBox.ContentsResized += delegate(object sender, ContentsResizedEventArgs e) { textHost.ContentHeight = e.NewRectangle.Height; };
            textBox.MouseMove += OnTextMouseMove;
            textHost.Controls.Add(textBox);
            textHost.Visible = config.ShowText;
            Controls.Add(textHost);

            // Buttons.
            buttonBar = new FooterPanel(theme);
            buttonBar.Dock = DockStyle.Bottom;
            buttonBar.Height = ButtonHeight + 2 * ButtonBarPad;
            buttonBar.Visible = config.ShowButton;

            primaryButton = CreateButton(config.PrimaryButtonText, true);
            primaryButton.Click += OnPrimaryClick;
            buttonBar.Controls.Add(primaryButton);

            if (config.SecondaryButtonText != null)
            {
                secondaryButton = CreateButton(config.SecondaryButtonText, false);
                secondaryButton.Click += OnSecondaryClick;
                buttonBar.Controls.Add(secondaryButton);
            }

            Controls.Add(buttonBar);

            // Header: logo above the title (painted).
            header = new HeaderPanel(theme, config.ShowLogo ? logo : null, config.ShowTitle ? config.Title : null, titleFont);
            header.Dock = DockStyle.Top;
            header.Visible = header.HasContent;
            Controls.Add(header);

            timer = new Timer();
            timer.Interval = 200;
            timer.Tick += OnTimerTick;

            ResumeLayout(false);
            PerformLayout();
        }

        private ThemedButton CreateButton(string text, bool primary)
        {
            ThemedButton b = new ThemedButton(theme, primary);
            b.Text = text;
            b.Font = buttonFont;
            b.UseMnemonic = false;
            b.Height = ButtonHeight;
            b.Width = ButtonMinWidth;
            b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            theme.ApplyWindowChrome(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            // Auto scaling has been applied at this point: remember the scaled size.
            desiredSize = Size;
            theme.ApplyControlTheme(textBox);
            RenderText();
            FitToScreen();

            if (config.ShowButton && config.CountdownSeconds > 0)
            {
                SetButtonsLocked(true);
            }
            else
            {
                SetButtonsLocked(false);
            }

            clock.Start();
            UpdateTimers();
            if (config.CountdownSeconds > 0 || config.AutoCloseAfterSeconds > 0)
            {
                timer.Interval = 100;
                timer.Start();
            }

            AppLogger.Info("Окно показано: " + Width + "x" + Height + " px, клиентская область " +
                           ClientSize.Width + "x" + ClientSize.Height + ", DPI " + CurrentDpi() + ".");
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            // The parent passes SW_HIDE in STARTUPINFO to hide the child's console.
            // Windows applies it to the first ShowWindow call of the process, which
            // may be this form: make sure the window really is visible.
            if (!NativeMethods.IsWindowVisible(Handle))
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNORMAL);
            }

            Activate();
            if (!NativeMethods.SetForegroundWindow(Handle))
            {
                NativeMethods.FlashWindow(Handle, true);
            }

            if (buttonsUnlocked && config.ShowButton)
            {
                primaryButton.Focus();
            }
            else if (config.ShowText)
            {
                textBox.Focus();
            }
        }

        private void RenderText()
        {
            if (!config.ShowText)
            {
                return;
            }

            try
            {
                textBox.SuspendLayout();
                if (content.IsMarkdown)
                {
                    links = renderer.RenderMarkdown(textBox, MarkdownParser.Parse(content.Text), Palette());
                }
                else
                {
                    links = renderer.RenderPlain(textBox, content.Text, Palette());
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Ошибка отрисовки текста, показан обычный текст.", ex);
                links = renderer.RenderPlain(textBox, content.Text, Palette());
            }
            finally
            {
                textBox.ResumeLayout();
            }
        }

        private TextPalette Palette()
        {
            TextPalette palette = new TextPalette();
            palette.Link = theme.Link;
            palette.Heading = theme.Heading;
            palette.Strong = theme.Strong;
            palette.Marker = theme.Marker;
            return palette;
        }

        private int CurrentDpi()
        {
            try
            {
                if (IsHandleCreated)
                {
                    uint dpi = NativeMethods.GetDpiForWindow(Handle);
                    if (dpi > 0)
                    {
                        return (int)dpi;
                    }
                }
            }
            catch (EntryPointNotFoundException)
            {
                // Windows older than 10 1607.
            }

            using (Graphics g = CreateGraphics())
            {
                return (int)Math.Round(g.DpiX);
            }
        }

        /// <summary>Shrinks the window to the primary working area and centers it there.</summary>
        private void FitToScreen()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int width = Math.Min(desiredSize.Width, area.Width);
            int height = Math.Min(desiredSize.Height, area.Height);
            if (config.AutoHeight)
            {
                height = AutoHeight(width, area);
            }
            else if (width != desiredSize.Width || height != desiredSize.Height)
            {
                AppLogger.Warn("Окно " + desiredSize.Width + "x" + desiredSize.Height + " не помещается в рабочую область " +
                               area.Width + "x" + area.Height + "; размер уменьшен до " + width + "x" + height + ".");
            }

            Bounds = new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
            LayoutChrome();
        }

        /// <summary>
        /// Window height that shows the whole text without a scroll bar: header + text +
        /// buttons, at least 240 logical pixels and at most 85% of the working area
        /// (a longer text scrolls inside the window).
        /// </summary>
        private int AutoHeight(int windowWidth, Rectangle area)
        {
            float scale = CurrentDpi() / 96f;
            int frameWidth = Width - ClientSize.Width;
            int frameHeight = Height - ClientSize.Height;
            int maxClient = Math.Max(1, (int)(area.Height * MaxAutoHeightShare) - frameHeight);
            int minClient = Math.Min(maxClient, (int)Math.Round(MinAutoClientHeight * scale));

            // Lay out at the final width with the largest height, so the text gets its
            // real wrapping width and no scroll bar, then ask RichEdit for its height.
            ClientSize = new Size(Math.Max(1, windowWidth - frameWidth), maxClient);
            LayoutChrome();
            PerformLayout();
            textHost.PerformLayout();

            int needed = config.ShowButton ? buttonBar.Height : 0;
            if (header.HasContent)
            {
                needed += header.Height;
            }

            if (config.ShowText)
            {
                NativeMethods.SendMessage(textBox.Handle, NativeMethods.EM_REQUESTRESIZE, IntPtr.Zero, IntPtr.Zero);
                needed += textHost.Padding.Vertical + textHost.ContentHeight + (int)Math.Round(6 * scale);
            }

            int client = Math.Max(minClient, Math.Min(needed, maxClient));
            AppLogger.Info("Автовысота: нужно " + needed + " px, клиентская высота " + client + " px" +
                           (needed > maxClient ? " (текст прокручивается)." : "."));
            return client + frameHeight;
        }

        /// <summary>Sizes the painted header, the text padding and the buttons for the current DPI.</summary>
        private void LayoutChrome()
        {
            if (buttonBar == null)
            {
                return;
            }

            float scale = CurrentDpi() / 96f;
            int pad = (int)Math.Round(Pad * scale);
            header.UiScale = scale;
            buttonBar.UiScale = scale;
            if (header.HasContent)
            {
                header.Height = header.MeasureHeight(ClientSize.Width);
                header.Invalidate();
            }

            int topPad = (int)Math.Round((theme.HasBand || !header.HasContent ? 16 : 8) * scale);
            textHost.UiScale = scale;
            textHost.Padding = textHost.TextPadding(pad, topPad);
            textHost.Invalidate();

            int gap = (int)Math.Round(ButtonGap * scale);
            int height = (int)Math.Round(ButtonHeight * scale);
            int minWidth = (int)Math.Round(ButtonMinWidth * scale);
            int barPad = (int)Math.Round(ButtonBarPad * scale);

            buttonBar.Height = height + 2 * barPad;
            List<ThemedButton> buttons = new List<ThemedButton>();
            buttons.Add(primaryButton);
            if (secondaryButton != null)
            {
                buttons.Add(secondaryButton);
            }

            int available = Math.Max(0, buttonBar.ClientSize.Width - 2 * pad - gap * (buttons.Count - 1));
            int maxEach = Math.Max(1, available / buttons.Count);

            int[] widths = new int[buttons.Count];
            for (int i = 0; i < buttons.Count; i++)
            {
                string longest = buttons[i] == primaryButton && config.ShowOkTimerOnButton && config.CountdownSeconds > 0
                    ? config.PrimaryButtonText + " (" + config.CountdownSeconds + ")"
                    : buttons[i].Text;
                int textWidth = TextRenderer.MeasureText(longest, buttons[i].Font).Width + (int)Math.Round((theme.ButtonRadius < 0 ? 48 : 36) * scale);
                widths[i] = Math.Min(maxEach, Math.Max(minWidth, textWidth));
            }

            int x = buttonBar.ClientSize.Width - pad;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                x -= widths[i];
                buttons[i].UiScale = scale;
                buttons[i].SetBounds(x, barPad, widths[i], height);
                x -= gap;
            }
        }

        private void SetButtonsLocked(bool locked)
        {
            buttonsUnlocked = !locked;
            primaryButton.Enabled = !locked;
            if (secondaryButton != null)
            {
                secondaryButton.Enabled = !locked;
            }

            // While locked Enter must not reach any button.
            AcceptButton = locked || !config.ShowButton ? null : primaryButton;
            if (!locked)
            {
                primaryButton.Text = config.PrimaryButtonText;
            }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            UpdateTimers();
        }

        private void UpdateTimers()
        {
            long elapsedMs = clock.ElapsedMilliseconds;
            int elapsed = (int)(elapsedMs / 1000);

            if (!buttonsUnlocked && config.ShowButton)
            {
                int left = config.CountdownSeconds - elapsed;
                if (left <= 0)
                {
                    SetButtonsLocked(false);
                    AppLogger.Info("Обратный отсчёт завершён, кнопки разблокированы.");
                    if (ContainsFocus || Form.ActiveForm == this)
                    {
                        primaryButton.Focus();
                    }
                }
                else if (left != shownCountdown)
                {
                    shownCountdown = left;
                    primaryButton.Text = config.ShowOkTimerOnButton
                        ? config.PrimaryButtonText + " (" + left + ")"
                        : config.PrimaryButtonText;
                }
            }

            if (config.AutoCloseAfterSeconds > 0 && elapsed >= config.AutoCloseAfterSeconds)
            {
                AppLogger.Info("Автозакрытие через " + config.AutoCloseAfterSeconds + " с.");
                CloseWith(ChildOutcome.AutoClose);
                return;
            }

            // Thin line above the buttons: time left of the lock, then of the auto close.
            if (!buttonsUnlocked && config.CountdownSeconds > 0)
            {
                buttonBar.Progress = 1f - elapsedMs / (config.CountdownSeconds * 1000f);
            }
            else if (config.AutoCloseAfterSeconds > 0)
            {
                buttonBar.Progress = 1f - elapsedMs / (config.AutoCloseAfterSeconds * 1000f);
            }
            else
            {
                buttonBar.Progress = -1f;
            }

            if (buttonsUnlocked && config.AutoCloseAfterSeconds <= 0)
            {
                timer.Stop();
            }
        }

        private void OnPrimaryClick(object sender, EventArgs e)
        {
            if (!buttonsUnlocked)
            {
                return;
            }

            AppLogger.Info("Нажата основная кнопка.");
            CloseWith(config.Buttons == ButtonsMode.YesNo ? ChildOutcome.Yes : ChildOutcome.Ok);
        }

        private void OnSecondaryClick(object sender, EventArgs e)
        {
            if (!buttonsUnlocked)
            {
                return;
            }

            AppLogger.Info("Нажата вторичная кнопка.");
            CloseWith(config.Buttons == ButtonsMode.YesNo ? ChildOutcome.No : ChildOutcome.Cancel);
        }

        private void CloseWith(ChildOutcome result)
        {
            if (closingByCode)
            {
                return;
            }

            timer.Stop();
            outcome = result;
            closingByCode = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!closingByCode)
            {
                switch (e.CloseReason)
                {
                    case CloseReason.WindowsShutDown:
                    case CloseReason.ApplicationExitCall:
                        outcome = ChildOutcome.SystemClose;
                        AppLogger.Info("Окно закрыто системой (" + e.CloseReason + ").");
                        break;

                    default:
                        // UserClosing (X, Alt+F4, WM_CLOSE from outside), TaskManagerClosing, None...
                        if (!config.AllowUserClose)
                        {
                            e.Cancel = true;
                            return;
                        }

                        outcome = ChildOutcome.UserClosed;
                        AppLogger.Info("Окно закрыто пользователем (" + e.CloseReason + ").");
                        break;
                }
            }

            timer.Stop();
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!config.AllowUserClose && msg.Msg == WM_SYSKEYDOWN && msg.WParam.ToInt64() == VK_F4)
            {
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_NCLBUTTONDOWN:
                case WM_NCLBUTTONDBLCLK:
                    if (m.WParam.ToInt64() == HTCAPTION)
                    {
                        Activate();
                        return;
                    }

                    break;

                case WM_SYSCOMMAND:
                    int command = (int)(m.WParam.ToInt64() & 0xFFF0);
                    if (command == SC_MOVE || command == SC_SIZE || command == SC_MAXIMIZE ||
                        command == SC_MINIMIZE || command == SC_RESTORE)
                    {
                        return;
                    }

                    if (command == SC_CLOSE && !config.AllowUserClose)
                    {
                        return;
                    }

                    break;

                case WM_MOVING:
                    // Keep the proposed rectangle equal to the current one.
                    NativeMethods.RECT current;
                    if (NativeMethods.GetWindowRect(Handle, out current))
                    {
                        Marshal.StructureToPtr(current, m.LParam, false);
                    }

                    m.Result = new IntPtr(1);
                    return;

                case WM_DISPLAYCHANGE:
                case WM_DPICHANGED:
                case WM_SETTINGCHANGE:
                    base.WndProc(ref m);
                    if (IsHandleCreated && desiredSize.Width > 0)
                    {
                        BeginInvoke(new MethodInvoker(FitToScreen));
                    }

                    return;
            }

            base.WndProc(ref m);
        }

        private LinkRange LinkAt(Point point)
        {
            if (links.Count == 0)
            {
                return null;
            }

            int index = textBox.GetCharIndexFromPosition(point);
            if (index < 0)
            {
                return null;
            }

            Point charPos = textBox.GetPositionFromCharIndex(index);
            int lineHeight = textBox.Font.Height * 2;
            if (point.Y < charPos.Y || point.Y > charPos.Y + lineHeight || point.X < charPos.X - 1)
            {
                return null;
            }

            if (index + 1 < textBox.TextLength)
            {
                Point next = textBox.GetPositionFromCharIndex(index + 1);
                if (next.Y == charPos.Y && point.X > next.X + 1)
                {
                    return null;
                }
            }

            foreach (LinkRange link in links)
            {
                if (index >= link.Start && index < link.Start + link.Length)
                {
                    return link;
                }
            }

            return null;
        }

        private void OnTextMouseMove(object sender, MouseEventArgs e)
        {
            Cursor wanted = LinkAt(e.Location) != null ? Cursors.Hand : Cursors.IBeam;
            if (textBox.Cursor != wanted)
            {
                textBox.Cursor = wanted;
            }
        }

        private void OnTextMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || textBox.SelectionLength > 0)
            {
                return;
            }

            LinkRange link = LinkAt(e.Location);
            if (link == null || !MarkdownParser.IsAllowedUrl(link.Url))
            {
                return;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(link.Url);
                psi.UseShellExecute = true;
                using (Process.Start(psi))
                {
                }

                AppLogger.Info("Открыта ссылка: " + link.Url);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Не удалось открыть ссылку " + link.Url + ": " + ex.Message);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (timer != null)
                {
                    timer.Dispose();
                }

                renderer.Dispose();
                titleFont.Dispose();
                buttonFont.Dispose();
                if (themedLogo != null)
                {
                    themedLogo.Dispose();
                }
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>Read-only rich text without a blinking caret (selection and copy still work).</summary>
    internal sealed class CaretlessRichTextBox : RichTextBox
    {
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            // RichEdit shows the caret again on focus, clicks and selection changes.
            // The hide count is reset when the caret is destroyed on focus loss.
            if (m.Msg != 0x0008 /* WM_KILLFOCUS */ && IsHandleCreated && Focused)
            {
                NativeMethods.HideCaret(Handle);
            }
        }
    }
}
