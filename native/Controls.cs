using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace DshSelect
{
    // Owner drawing keeps native button keyboard, focus and accessibility behavior.
    internal sealed class UiButton : Button
    {
        public ThemePalette Palette;
        public float ScaleFactor;
        public string Icon = "";
        public bool Primary, Soft, Outline, IconOnly, Dropdown, Caption, LeftAligned;
        private bool _hover, _pressed;

        public UiButton(ThemePalette palette, float scale)
        {
            Palette = palette;
            ScaleFactor = scale;
            UseMnemonic = false;
            UseVisualStyleBackColor = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = _pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = Palette;
            float scale = ScaleFactor;
            bool hover = !Caption && _hover && Enabled;
            bool focus = !Caption && Focused && ShowFocusCues;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? t.Surface : Parent.BackColor);
            Color fill = Primary ? t.ActivePillBg : Soft ? t.AccentSoft : t.Surface;
            Color ink = Primary ? t.ActivePillFg : Soft ? t.Accent : ForeColor;
            if (!Enabled && !Caption) { fill = t.SurfaceSubtle; ink = t.TextMuted; }
            if (hover) fill = Primary ? ThemePalette.Blend(fill, t.ActivePillFg, _pressed ? .2f : .11f)
                : Soft ? ThemePalette.Blend(fill, t.Accent, _pressed ? .2f : .1f) : _pressed ? t.AccentSoft : t.HoverBg;
            PixelIcons.Box(g, ClientRectangle, 7 * scale, fill, focus ? t.Accent : Outline ? t.Border : Color.Empty);
            if (focus && Primary)
                PixelIcons.Box(g, Rectangle.Inflate(ClientRectangle, -3, -3), 5 * scale, Color.Empty, ink);

            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int sz = NativeMethods.Scale(IconOnly ? 17 : 15, scale);
            int gap = NativeMethods.Scale(4, scale);
            int iconW = string.IsNullOrEmpty(Icon) ? 0 : sz + gap;
            int arrowW = Dropdown ? sz : 0;
            int textW = IconOnly ? 0 : Math.Max(0, Math.Min(Width - 2 * gap - iconW - arrowW,
                (int)Math.Ceiling(g.MeasureString(Text, Font, int.MaxValue, StringFormat.GenericTypographic).Width) + 2));
            if (LeftAligned) textW = Math.Max(0, Width - arrowW - iconW - 4 * gap);
            int x = IconOnly ? (Width - sz) / 2 : (Width - iconW - arrowW - textW) / 2;
            if (iconW > 0)
                PixelIcons.Glyph(g, Icon, new Rectangle(x, (Height - sz) / 2, sz, sz), ink);
            if (textW > 0)
            {
                using (var brush = new SolidBrush(ink))
                using (var format = new StringFormat(StringFormat.GenericTypographic) {
                    LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(Text, Font, brush, new RectangleF(x + iconW, 0, textW, Height), format);
            }
            if (Dropdown)
                PixelIcons.DrawChevronDown(g, new Rectangle(x + iconW + textW, (Height - sz) / 2, sz, sz), ink);
        }
    }

    // Keep the WinForms menu navigation, focus handling, mnemonics and submenu lifetime.
    // Draw each complete row ourselves so the icon and check use the same leading slot.
    internal sealed class MenuEntry : ToolStripMenuItem
    {
        public readonly string Label, Icon, Detail;
        public bool ReserveIcon;
        public int DetailWidth;

        public MenuEntry(string label, string icon = "", string detail = "")
            : base(label.Replace("&", "&&"))
        {
            Label = label;
            Icon = icon;
            Detail = detail ?? "";
            AccessibleName = label + (Detail.Length == 0 ? "" : " " + Detail);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var renderer = Owner == null ? null : Owner.Renderer as MenuRenderer;
            if (renderer == null) base.OnPaint(e);
            else renderer.DrawRow(e.Graphics, this);
        }
    }

    internal sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly ThemePalette _theme;
        private readonly float _scale;
        private int Px(int dip) { return NativeMethods.Scale(dip, _scale); }

        public MenuRenderer(ThemePalette theme, float scale)
        {
            _theme = theme;
            _scale = scale;
            RoundedEdges = false;
        }

        public void Apply(ToolStripDropDown menu, Font font, int minimum = 0)
        {
            menu.SuspendLayout();
            try
            {
                var previous = menu.Renderer as MenuRenderer;
                if (previous != null) menu.SizeChanged -= previous.RoundMenu;
                menu.Renderer = this;
                menu.Font = font;
                menu.BackColor = _theme.Surface;
                menu.DropShadowEnabled = true;
                menu.ShowItemToolTips = true;
                var list = menu as ToolStripDropDownMenu;
                if (list != null) { list.ShowImageMargin = false; list.ShowCheckMargin = false; }
                int width = Px(178);
                bool icons = minimum > 0;
                foreach (ToolStripItem option in menu.Items)
                {
                    var item = option as MenuEntry;
                    if (item == null) continue;
                    icons |= item.Checked || item.Icon.Length > 0;
                    var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                    var unbounded = new Size(32767, 32767);
                    int text = TextRenderer.MeasureText(item.Label, font, unbounded, flags).Width;
                    int detail = item.Detail.Length == 0 ? 0 : TextRenderer.MeasureText(item.Detail, font, unbounded, flags).Width;
                    item.DetailWidth = Math.Min(Px(96), detail);
                    int right = item.HasDropDownItems ? Px(32) : Px(13);
                    int needed = Px(42) + text + right + (detail > 0 ? item.DetailWidth + Px(6) : 0);
                    if (needed > Px(360) || detail > item.DetailWidth) item.ToolTipText = item.AccessibleName;
                    width = Math.Max(width, needed);
                    if (item.HasDropDownItems) Apply(item.DropDown, font);
                }
                width = Math.Max(minimum, Math.Min(width, Px(360)));
                menu.MinimumSize = Size.Empty;
                menu.MaximumSize = new Size(width, 0);
                menu.MinimumSize = new Size(width, 0);
                foreach (ToolStripItem item in menu.Items)
                {
                    var entry = item as MenuEntry;
                    if (entry != null) entry.ReserveIcon = icons;
                    item.AutoSize = false;
                    item.Padding = Padding.Empty;
                    item.Margin = new Padding(0, item == menu.Items[0] ? Px(3) : 0, 0,
                        item == menu.Items[menu.Items.Count - 1] ? Px(3) : 0);
                    item.Size = new Size(width, Px(item is ToolStripSeparator ? 9 : 28));
                }
                menu.SizeChanged -= RoundMenu;
                menu.SizeChanged += RoundMenu;
            }
            finally { menu.ResumeLayout(true); }
            RoundMenu(menu, EventArgs.Empty);
        }

        private void RoundMenu(object sender, EventArgs args)
        {
            var menu = (ToolStripDropDown)sender;
            if (menu.Width <= 1 || menu.Height <= 1) return;
            using (var path = PixelIcons.CreateRoundedRect(menu.ClientRectangle, Px(11)))
                menu.Region = new Region(path);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(_theme.Surface);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            PixelIcons.Box(e.Graphics, e.ToolStrip.ClientRectangle, Px(11), Color.Empty, _theme.Border);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var line = new Pen(_theme.Separator))
                e.Graphics.DrawLine(line, Px(12), e.Item.Height / 2, e.Item.Width - Px(12), e.Item.Height / 2);
        }

        public void DrawRow(Graphics g, MenuEntry item)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int w = item.Width, h = item.Height;
            bool active = item.Enabled && (item.Selected || item.Pressed);
            var ink = item.Enabled ? _theme.TextPrimary : _theme.TextMuted;
            if (active) PixelIcons.Box(g, new Rectangle(Px(5), 0, w - Px(10), h), Px(7), _theme.HoverBg, Color.Empty);
            int icon = Px(16), left = Px(13), end = w - left;
            string key = item.Checked ? "check" : item.Icon;
            if (item.ReserveIcon || key.Length > 0)
            {
                PixelIcons.Glyph(g, key, new Rectangle(left, (h - icon) / 2, icon, icon),
                    active || item.Checked ? ink : _theme.TextSecondary);
                left += icon + Px(8);
            }
            if (item.HasDropDownItems)
            {
                int arrow = Px(14);
                PixelIcons.DrawChevronRight(g, new Rectangle(end - arrow, (h - arrow) / 2, arrow, arrow), _theme.TextMuted);
                end -= arrow + Px(5);
            }
            using (var format = new StringFormat(StringFormat.GenericTypographic) {
                Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                if (item.Detail.Length > 0)
                {
                    using (var small = new Font(item.Font.FontFamily, 11 * _scale, GraphicsUnit.Pixel))
                    using (var muted = new SolidBrush(_theme.TextMuted))
                    {
                        format.Alignment = StringAlignment.Far;
                        g.DrawString(item.Detail, small, muted, new RectangleF(end - item.DetailWidth, 0, item.DetailWidth, h), format);
                        format.Alignment = StringAlignment.Near;
                        end -= item.DetailWidth + Px(6);
                    }
                }
                using (var text = new SolidBrush(ink))
                    g.DrawString(item.Label, item.Font, text, new RectangleF(left, 0, Math.Max(1, end - left), h), format);
            }
            g.Restore(state);
        }
    }

    internal sealed class MiniTooltipForm : Form
    {
        private ThemePalette _palette;
        private string _text = "";
        private float _scale = 1f;
        private bool _isShown;

        public MiniTooltipForm(ThemePalette palette)
        {
            _palette = palette;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW |
                              NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE |
                              NativeMethods.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(NativeMethods.MA_NOACTIVATE);
                return;
            }
            base.WndProc(ref m);
        }

        public void ShowTip(string text, Point anchorBottomCenter, ThemePalette palette)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                HideTip();
                return;
            }
            _palette = palette;
            _text = text;
            if (!IsHandleCreated) CreateHandle();
            _scale = NativeMethods.GetDpiScale(Handle);

            int padX = NativeMethods.Scale(9, _scale);
            int padY = NativeMethods.Scale(4, _scale);
            int shadow = NativeMethods.Scale(4, _scale);
            float fontSize = 12.5f * _scale;
            int w, h;
            using (var font = new Font(NativeMethods.UiFontName, fontSize, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                var sz = g.MeasureString(_text, font, NativeMethods.Scale(260, _scale), sf);
                w = (int)Math.Ceiling(sz.Width) + padX * 2 + shadow * 2;
                h = (int)Math.Ceiling(sz.Height) + padY * 2 + shadow * 2;
            }

            var area = Screen.FromPoint(anchorBottomCenter).WorkingArea;
            int x = anchorBottomCenter.X - w / 2;
            int y = anchorBottomCenter.Y;
            if (y + h > area.Bottom - 4) y = anchorBottomCenter.Y - h - NativeMethods.Scale(34, _scale);
            if (x < area.Left + 4) x = area.Left + 4;
            if (x + w > area.Right - 4) x = area.Right - w - 4;

            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                var pillRect = new RectangleF(shadow, shadow, w - shadow * 2 - 1, h - shadow * 2 - 1);
                float rad = NativeMethods.Scale(6, _scale);

                using (var shPath = PixelIcons.CreateRoundedRect(new RectangleF(pillRect.X, pillRect.Y + 1, pillRect.Width, pillRect.Height), rad))
                using (var shBrush = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                {
                    g.FillPath(shBrush, shPath);
                }

                using (var path = PixelIcons.CreateRoundedRect(pillRect, rad))
                using (var bg = new SolidBrush(_palette.TooltipBg))
                {
                    g.FillPath(bg, path);
                }

                using (var font = new Font(NativeMethods.UiFontName, fontSize, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(_palette.TooltipFg))
                using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
                {
                    sf.FormatFlags |= StringFormatFlags.NoWrap;
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    var textBox = new RectangleF(pillRect.X, pillRect.Y + 0.5f * _scale, pillRect.Width, pillRect.Height);
                    g.DrawString(_text, font, brush, textBox, sf);
                }

                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    x, y, w, h,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW
                );
                NativeMethods.PresentLayeredBitmap(Handle, bmp, new Point(x, y), 245);
                _isShown = true;
            }
        }

        public void HideTip()
        {
            if (!_isShown) return;
            _isShown = false;
            if (IsHandleCreated)
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_HIDEWINDOW
                );
            }
        }
    }

    internal sealed class SliderStopItem
    {
        public string Id;
        public string Label;
    }

    /// <summary>
    /// Shared reasoning slider geometry, hit-testing, and GDI+ renderer.
    /// Used identically by ModelQuickPanelForm and SettingsWindowForm (Tab 0 & Tab 1).
    /// </summary>
    internal static class ReasoningSliderPainter
    {
        public const int TrackHeightDip = 24;
        public const int ReadoutHeightDip = 44;
        public const int TrackGapDip = 11;
        private const float ThumbRadiusDip = 13f;

        private static float Inset(RectangleF track)
        {
            return Math.Min(track.Width / 2f, track.Height * ThumbRadiusDip / TrackHeightDip);
        }

        private static float PointerFraction(RectangleF track, int clientX)
        {
            float pad = Inset(track);
            float span = track.Width - 2 * pad;
            return span <= 0 ? 0 : Math.Max(0, Math.Min(1, (clientX - track.Left - pad) / span));
        }

        public static float GetStopX(RectangleF trackRect, int count, int index)
        {
            float pad = Inset(trackRect);
            float fraction = count <= 1 ? 0 : Math.Max(0, Math.Min(count - 1, index)) / (float)(count - 1);
            return trackRect.Left + pad + fraction * (trackRect.Width - 2 * pad);
        }

        public static int MapClientXToStop(RectangleF trackRect, int count, int clientX)
        {
            if (count <= 1) return 0;
            return (int)Math.Round(PointerFraction(trackRect, clientX) * (count - 1), MidpointRounding.AwayFromZero);
        }

        public static Point GetStopTipAnchorClient(RectangleF trackRect, int count, int index, float scale)
        {
            float sx = GetStopX(trackRect, count, index);
            return new Point((int)Math.Round(sx), (int)Math.Round(trackRect.Bottom + 5f * scale));
        }

        /// <summary>
        /// Continuous pointer-to-thumb X with gentle magnetic detent pull near each discrete stop.
        /// Gives tactile drag glide between notches before springing cleanly onto the target stop on release.
        /// </summary>
        public static float ComputeMagneticDragX(RectangleF trackRect, int count, int clientX)
        {
            float start = GetStopX(trackRect, count, 0);
            if (count <= 1) return start;
            float pos = PointerFraction(trackRect, clientX) * (count - 1);
            // One full period per stop keeps motion continuous at the midpoint.
            float pulled = pos - 0.06f * (float)Math.Sin(pos * 2 * Math.PI);
            return start + (GetStopX(trackRect, count, count - 1) - start) * (pulled / (count - 1));
        }

        /// <summary>
        /// Frame-rate independent damped spring step for silky thumb glide + press-scale micro-motion.
        /// Returns true while still animating so callers immediately stop their timer once settled (0% idle CPU).
        /// </summary>
        public static bool StepSpring(
            ref float pos,
            ref float velocity,
            float target,
            ref float pressAmount,
            float targetPress,
            ref long lastStamp)
        {
            long now = Stopwatch.GetTimestamp();
            float dt = 0.016f;
            if (lastStamp > 0)
            {
                double secs = (now - lastStamp) / (double)Stopwatch.Frequency;
                if (secs < 0.004) secs = 0.004;
                if (secs > 0.032) secs = 0.032;
                dt = (float)secs;
            }
            lastStamp = now;

            bool moving = false;
            if (target >= 0f)
            {
                if (pos < 0f)
                {
                    pos = target;
                    velocity = 0f;
                }
                else
                {
                    // Slightly underdamped tactile spring (crisp ~170ms settle, whisper of snap without bounce)
                    const float stiffness = 340f;
                    const float damping = 30.5f;
                    float force = (target - pos) * stiffness;
                    velocity += (force - velocity * damping) * dt;
                    pos += velocity * dt;

                    if (Math.Abs(target - pos) < 0.18f && Math.Abs(velocity) < 3.0f)
                    {
                        pos = target;
                        velocity = 0f;
                    }
                    else
                    {
                        moving = true;
                    }
                }
            }

            float pDiff = targetPress - pressAmount;
            if (Math.Abs(pDiff) > 0.015f)
            {
                float alpha = Math.Min(1f, dt * 18f);
                pressAmount += pDiff * alpha;
                moving = true;
            }
            else
            {
                pressAmount = targetPress;
            }

            return moving;
        }

        private static void DrawCenteredText(Graphics g, string text, Font font, Color color, RectangleF rect, float scale)
        {
            using (var br = new SolidBrush(color))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? "", font, br, new RectangleF(rect.X, rect.Y - 0.5f * scale, rect.Width, rect.Height), sf);
            }
        }

        public static Rectangle ModelButton(Rectangle header, float scale)
        {
            int top = header.Top + NativeMethods.Scale(23, scale);
            return Rectangle.FromLTRB(header.Left, top, header.Right, header.Bottom);
        }

        private static void DrawHeader(Graphics g, Rectangle header, string tier, string model, bool locked,
            bool modelHover, bool modelOpen, ThemePalette palette, float scale)
        {
            var ink = locked ? palette.TextMuted : palette.Dark ? Color.FromArgb(126, 194, 255) : Color.FromArgb(0, 79, 153);
            var muted = palette.Dark ? palette.TextMuted : Color.FromArgb(106, 107, 109);
            using (var titleFont = new Font(NativeMethods.UiFontName, 14 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var modelFont = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel))
            {
                var title = new RectangleF(header.X + 26 * scale, header.Y + 4 * scale, header.Width - 52 * scale, 21 * scale);
                DrawCenteredText(g, tier, titleFont, ink, title, scale);
                var button = ModelButton(header, scale);
                float width = Math.Min(button.Width - 24 * scale, g.MeasureString(model, modelFont, int.MaxValue, StringFormat.GenericTypographic).Width + 2 * scale);
                float x = button.Left + (button.Width - width) / 2;
                var text = new RectangleF(x, button.Top, width, button.Height);
                if (modelHover || modelOpen)
                    PixelIcons.Box(g, new RectangleF(x - 6 * scale, button.Top, width + 22 * scale, button.Height), 6 * scale, palette.HoverBg, Color.Empty);
                DrawCenteredText(g, model, modelFont, modelHover ? palette.TextPrimary : muted, text, scale);
                int size = NativeMethods.Scale(11, scale);
                var arrow = new Rectangle((int)Math.Round(text.Right - scale), button.Top + (button.Height - size) / 2 - (int)scale, size, size);
                if (modelOpen) PixelIcons.DrawChevronDown(g, arrow, muted);
                else PixelIcons.DrawChevronRight(g, arrow, Color.FromArgb(155, muted));
            }
        }

        public static void Draw(
            Graphics g, Rectangle readoutRect, RectangleF trackRect, IList<SliderStopItem> stops,
            int activeIdx, int hoverIdx, bool dragging, float animThumbX, ThemePalette palette,
            float scale, float pressAmount, string model, bool modelHover, bool modelOpen)
        {
            int count = stops.Count;
            bool locked = count <= 1;
            activeIdx = Math.Max(0, Math.Min(count - 1, activeIdx));
            string tier = count == 0 ? "不支持调节" : (locked ? "固定 · " : "") + stops[activeIdx].Label;
            DrawHeader(g, readoutRect, tier, model, locked, modelHover, modelOpen, palette, scale);
            if (trackRect.IsEmpty || count == 0) return;

            float x0 = GetStopX(trackRect, 2, 0), x1 = GetStopX(trackRect, 2, 1);
            float x = locked ? (EffortLabels.IsOffLike(stops[0].Id) ? x0 : x1)
                : animThumbX >= 0 ? Math.Max(x0, Math.Min(x1, animThumbX)) : GetStopX(trackRect, count, activeIdx);
            if (animThumbX < 0) x = (float)Math.Round(x);
            float y = trackRect.Top + trackRect.Height / 2;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            var rail = palette.Dark ? Color.FromArgb(66, 66, 68) : Color.FromArgb(233, 233, 233);
            var emptyDot = palette.Dark ? Color.FromArgb(137, 137, 140) : Color.FromArgb(181, 182, 183);
            var fill = locked ? emptyDot : Color.FromArgb(2, 133, 255);
            using (var capsule = PixelIcons.CreateRoundedRect(trackRect, trackRect.Height / 2))
            using (var background = new SolidBrush(rail))
            using (var edge = new SolidBrush(palette.Dark ? palette.Border : Color.FromArgb(225, 225, 225)))
            using (var inner = PixelIcons.CreateRoundedRect(RectangleF.Inflate(trackRect, -scale, -scale), trackRect.Height / 2))
            {
                g.FillPath(edge, capsule);
                g.FillPath(background, inner);
                if (x > x0)
                {
                    var clip = g.Save();
                    g.SetClip(new RectangleF(trackRect.X, trackRect.Y, x - trackRect.X, trackRect.Height), CombineMode.Intersect);
                    using (var color = new SolidBrush(fill)) g.FillPath(color, capsule);
                    g.Restore(clip);
                }
            }
            for (int i = 0; i < count && !locked; ++i)
            {
                float at = (float)Math.Round(GetStopX(trackRect, count, i));
                if (Math.Abs(at - x) < 12 * scale) continue;
                float radius = (i == hoverIdx && !dragging ? 2.5f : 2f) * scale;
                using (var dot = new SolidBrush(at < x ? Color.FromArgb(77, 169, 255) : emptyDot))
                    g.FillEllipse(dot, at - radius, y - radius, radius * 2, radius * 2);
            }
            float r = (ThumbRadiusDip + (dragging ? 1f : pressAmount)) * scale;
            var knob = new RectangleF(x - r, y - r, r * 2, r * 2);
            for (int i = 3; i >= 1; --i)
            {
                var halo = RectangleF.Inflate(knob, i * 0.7f * scale, i * 0.7f * scale);
                halo.Offset(0, 0.25f * scale);
                using (var shadow = new SolidBrush(Color.FromArgb(i == 1 ? 24 : 7, Color.Black))) g.FillEllipse(shadow, halo);
            }
            g.FillEllipse(Brushes.White, knob);
            g.Restore(state);
        }
    }
}
