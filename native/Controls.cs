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
            Color ink = Primary ? t.ActivePillFg : Soft ? t.AccentBlue : ForeColor;
            if (!Enabled && !Caption) { fill = t.SurfaceSubtle; ink = t.TextMuted; }
            if (hover) fill = Primary ? ThemePalette.Blend(fill, Color.Black, _pressed ? .2f : .11f)
                : Soft ? ThemePalette.Blend(fill, t.AccentBlue, _pressed ? .2f : .1f) : _pressed ? t.AccentSoft : t.HoverBg;
            PixelIcons.Box(g, ClientRectangle, 8 * scale, fill, focus ? t.AccentBlue : Outline ? t.Border : Color.Empty);
            if (focus && Primary)
                PixelIcons.Box(g, Rectangle.Inflate(ClientRectangle, -3, -3), 5 * scale, Color.Empty, ink);

            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            int sz = NativeMethods.Scale(IconOnly ? 19 : 16, scale);
            int gap = NativeMethods.Scale(5, scale);
            int iconW = string.IsNullOrEmpty(Icon) ? 0 : sz + gap;
            int arrowW = Dropdown ? sz : 0;
            int textW = IconOnly ? 0 : Math.Max(0, Math.Min(Width - 2 * gap - iconW - arrowW,
                TextRenderer.MeasureText(g, Text, Font, new Size(32767, 32767), flags & ~TextFormatFlags.EndEllipsis).Width + 2));
            if (LeftAligned) textW = Math.Max(0, Width - arrowW - iconW - 4 * gap);
            int x = IconOnly ? (Width - sz) / 2 : (Width - iconW - arrowW - textW) / 2;
            if (iconW > 0)
                PixelIcons.Glyph(g, Icon, new Rectangle(x, (Height - sz) / 2, sz, sz), ink);
            if (textW > 0)
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x + iconW, 0, textW, Height), ink, flags);
            if (Dropdown)
                PixelIcons.DrawChevronDown(g, new Rectangle(x + iconW + textW, (Height - sz) / 2, sz, sz), ink);
        }
    }

    internal sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly ThemePalette _theme;
        private readonly float _scale;
        public MenuRenderer(ThemePalette theme, float scale) { _theme = theme; _scale = scale; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(_theme.Surface); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(_theme.Border))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            PixelIcons.Box(e.Graphics, new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2),
                7 * _scale, _theme.AccentSoft, Color.Empty);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? _theme.TextMuted : e.Item.Selected ? _theme.AccentBlue : _theme.TextPrimary;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            PixelIcons.DrawCheck(e.Graphics, e.ImageRectangle, _theme.AccentBlue);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = _theme.TextSecondary;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var line = new Pen(_theme.Separator))
                e.Graphics.DrawLine(line, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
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
        public const int ReadoutHeightDip = 32;
        public const int TrackGapDip = 4;

        public static float GetStopX(RectangleF trackRect, int count, int index)
        {
            float r = trackRect.Height / 2f;
            float minX = trackRect.X + r;
            float maxX = trackRect.Right - r;
            if (count <= 1) return minX;
            float span = Math.Max(1f, maxX - minX);
            return minX + ((float)index / (count - 1)) * span;
        }

        public static int MapClientXToStop(RectangleF trackRect, int count, int clientX)
        {
            if (count <= 1 || trackRect.Width <= 1f) return 0;
            float r = trackRect.Height / 2f;
            float minX = trackRect.X + r;
            float maxX = trackRect.Right - r;
            float span = Math.Max(1f, maxX - minX);
            float ratio = (clientX - minX) / span;
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            int idx = (int)Math.Round(ratio * (count - 1));
            if (idx < 0) idx = 0;
            if (idx >= count) idx = count - 1;
            return idx;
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
            float r = trackRect.Height / 2f;
            float minX = trackRect.X + r;
            float maxX = trackRect.Right - r;
            if (count <= 1 || maxX <= minX) return minX;
            float span = maxX - minX;
            float rawRel = (clientX - minX) / span;
            if (rawRel < 0f) rawRel = 0f;
            if (rawRel > 1f) rawRel = 1f;
            float pos = rawRel * (count - 1);
            float nearest = (float)Math.Round(pos);
            float delta = pos - nearest; // [-0.5, 0.5]
            float pulled = pos - 0.24f * (float)Math.Sin(delta * Math.PI);
            float rel = pulled / (count - 1);
            if (rel < 0f) rel = 0f;
            if (rel > 1f) rel = 1f;
            return minX + rel * span;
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
                g.DrawString(text ?? "", font, br, new RectangleF(rect.X, rect.Y + 0.5f * scale, rect.Width, rect.Height), sf);
            }
        }

        public static void Draw(
            Graphics g,
            Rectangle readoutRect,
            RectangleF trackRect,
            IList<SliderStopItem> stops,
            int activeIdx,
            int hoverIdx,
            bool dragging,
            float animThumbX,
            ThemePalette palette,
            float scale,
            float pressAmount = 0f)
        {
            int count = stops != null ? stops.Count : 0;
            bool locked = count <= 1;
            activeIdx = Math.Max(0, Math.Min(count - 1, activeIdx));
            string tier = count == 0 ? "不支持调节" : (locked ? "固定 · " : "") + stops[activeIdx].Label;
            using (var label = new Font(NativeMethods.UiFontName, 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var value = new Font(NativeMethods.UiFontName, 12 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(palette.TextPrimary))
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center })
            {
                g.DrawString("思考强度", label, ink, readoutRect, sf);
                float width = Math.Min(readoutRect.Width / 2f, g.MeasureString(tier, value).Width + 18 * scale);
                var tag = new RectangleF(readoutRect.Right - width, readoutRect.Y + readoutRect.Height / 2f - 12 * scale, width, 24 * scale);
                PixelIcons.Box(g, tag, 7 * scale, locked ? palette.HoverBg : palette.AccentSoft, Color.Empty);
                DrawCenteredText(g, tier, value, locked ? palette.TextSecondary : palette.AccentBlue, tag, scale);
            }
            if (trackRect.IsEmpty || count == 0) return;

            // Preserve the full drag target even though the visible rail is slim.
            float y = trackRect.Y + trackRect.Height / 2f;
            float x0 = trackRect.Left + trackRect.Height / 2f, x1 = trackRect.Right - trackRect.Height / 2f;
            float x = locked ? (EffortLabels.IsOffLike(stops[0].Id) ? x0 : x1)
                : animThumbX >= 0 ? Math.Max(x0, Math.Min(x1, animThumbX)) : GetStopX(trackRect, count, activeIdx);
            Color accent = locked ? palette.SliderDotUnfilled : palette.AccentTrackFill;
            using (var rail = new Pen(palette.SliderTrackBg, 4 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(rail, x0, y, x1, y);
                rail.Color = accent;
                if (x > x0) g.DrawLine(rail, x0, y, x, y);
            }
            for (int i = 0; i < count && !locked; ++i)
            {
                float at = GetStopX(trackRect, count, i);
                float size = (i == hoverIdx ? 4.5f : 3f) * scale;
                using (var brush = new SolidBrush(at <= x || i == hoverIdx ? accent : palette.SliderDotUnfilled))
                    g.FillEllipse(brush, at - size, y - size, size * 2, size * 2);
            }
            float r = (7f + (dragging ? 1f : pressAmount)) * scale;
            var knob = new RectangleF(x - r, y - r, r * 2, r * 2);
            using (var shadow = new SolidBrush(Color.FromArgb(32, accent)))
            using (var fill = new SolidBrush(palette.Surface))
            using (var outline = new Pen(accent, 2.6f * scale))
            {
                g.FillEllipse(shadow, RectangleF.Inflate(knob, 3 * scale, 3 * scale));
                g.FillEllipse(fill, knob);
                g.DrawEllipse(outline, knob);
            }
        }
    }
}
