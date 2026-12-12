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
    /// <summary>
    /// Crisp non-activating layered mini tooltip pill.
    /// Strictly uses SetWindowPos(SWP_NOACTIVATE) without touching Form.Visible so it NEVER deactivates owner/result windows.
    /// </summary>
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
            float fontPt = Math.Max(7.5f, 8.2f * _scale);
            int w, h;
            using (var font = new Font(NativeMethods.UiFontName, fontPt, FontStyle.Regular, GraphicsUnit.Point))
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

                using (var font = new Font(NativeMethods.UiFontName, fontPt, FontStyle.Regular, GraphicsUnit.Point))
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
    /// Shared 图3 discrete capsule pill reasoning slider geometry, hit-testing, and GDI+ renderer.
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
            string modelSubtitle,
            ThemePalette palette,
            float scale,
            float pressAmount = 0f)
        {
            int count = stops != null ? stops.Count : 0;
            int topLineH = NativeMethods.Scale(17, scale);
            int subLineH = Math.Max(NativeMethods.Scale(13, scale), readoutRect.Height - topLineH);
            // Full-width optically centered tier header (no top-left lightning icon)
            var topLineRect = new RectangleF(readoutRect.X, readoutRect.Y, readoutRect.Width, topLineH);
            var subLineRect = new RectangleF(readoutRect.X, readoutRect.Y + topLineH, readoutRect.Width, subLineH);

            using (var tierFont = new Font(NativeMethods.UiFontName, 9.5f, FontStyle.Bold, GraphicsUnit.Point))
            using (var subFont = new Font(NativeMethods.UiFontName, 7.8f, FontStyle.Regular, GraphicsUnit.Point))
            {
                if (count == 0)
                {
                    DrawCenteredText(g, "不支持调节", tierFont, palette.TextMuted, topLineRect, scale);
                    string emptySub = string.IsNullOrEmpty(modelSubtitle)
                        ? "当前模型直接输出"
                        : (modelSubtitle + " · 当前模型直接输出");
                    DrawCenteredText(g, emptySub, subFont, palette.TextMuted, subLineRect, scale);
                    return;
                }

                if (count == 1)
                {
                    var only = stops[0];
                    bool isOff = EffortLabels.IsOffLike(only.Id);
                    DrawCenteredText(g, only.Label, tierFont, palette.TextMuted, topLineRect, scale);
                    string lockedSub = (string.IsNullOrEmpty(modelSubtitle) ? "当前模型" : modelSubtitle) + " · 固定单一档位（不可切换）";
                    DrawCenteredText(g, lockedSub, subFont, palette.TextMuted, subLineRect, scale);

                    if (!trackRect.IsEmpty)
                    {
                        float rad = trackRect.Height / 2f;
                        float lockedCy = trackRect.Y + rad;
                        float minX = trackRect.X + rad;
                        float maxX = trackRect.Right - rad;
                        float lockedX = isOff ? minX : maxX;

                        using (var tp = PixelIcons.CreateRoundedRect(trackRect, rad))
                        using (var tb = new SolidBrush(isOff ? palette.SliderTrackBg : ThemePalette.Blend(palette.SliderTrackBg, palette.TextMuted, 0.28f)))
                        using (var tpen = new Pen(Color.FromArgb(palette.Dark ? 42 : 34, palette.TextMuted), 1f))
                        {
                            g.FillPath(tb, tp);
                            g.DrawPath(tpen, tp);
                        }

                        float cDotD = 4.0f * scale;
                        float cDotR = cDotD / 2f;
                        float centerX = trackRect.X + trackRect.Width / 2f;
                        if (Math.Abs(centerX - lockedX) > rad * 0.7f)
                        {
                            using (var cdb = new SolidBrush(Color.FromArgb(palette.Dark ? 85 : 70, palette.TextMuted)))
                            {
                                g.FillEllipse(cdb, centerX - cDotR, lockedCy - cDotR, cDotD, cDotD);
                            }
                        }

                        float borderW = Math.Max(1.3f, 1.5f * scale);
                        float inset = borderW * 0.5f;
                        var thumbRect = new RectangleF(lockedX - rad + inset, trackRect.Y + inset, trackRect.Height - inset * 2f, trackRect.Height - inset * 2f);
                        var shRect = new RectangleF(thumbRect.X, thumbRect.Y + 1.0f * scale, thumbRect.Width, thumbRect.Height);
                        using (var sb = new SolidBrush(Color.FromArgb(palette.Dark ? 48 : 20, 0, 0, 0)))
                        {
                            g.FillEllipse(sb, shRect);
                        }
                        using (var kb = new SolidBrush(palette.SliderThumbBg))
                        using (var kp = new Pen(palette.SliderThumbBorder, borderW))
                        {
                            g.FillEllipse(kb, thumbRect);
                            g.DrawEllipse(kp, thumbRect);
                        }
                    }
                    return;
                }

                if (activeIdx < 0) activeIdx = 0;
                if (activeIdx >= count) activeIdx = count - 1;

                // Clean centered blue active tier + centered model subtitle
                DrawCenteredText(g, stops[activeIdx].Label, tierFont, palette.AccentBlue, topLineRect, scale);
                if (!string.IsNullOrEmpty(modelSubtitle))
                {
                    DrawCenteredText(g, modelSubtitle, subFont, palette.TextSecondary, subLineRect, scale);
                }

                if (trackRect.IsEmpty) return;

                float trackRad = trackRect.Height / 2f;
                float trackCy = trackRect.Y + trackRad;
                float leftStopX = trackRect.X + trackRad;
                float rightStopX = trackRect.Right - trackRad;
                float targetX = GetStopX(trackRect, count, activeIdx);
                float clampedAnim = animThumbX;
                if (clampedAnim >= leftStopX - 6f * scale && clampedAnim <= rightStopX + 6f * scale)
                {
                    if (clampedAnim < leftStopX) clampedAnim = leftStopX;
                    if (clampedAnim > rightStopX) clampedAnim = rightStopX;
                }
                else
                {
                    clampedAnim = targetX;
                }
                float thumbX = clampedAnim;

                float pAmt = pressAmount;
                if (dragging && pAmt < 1f) pAmt = 1f;
                if (pAmt < 0f) pAmt = 0f;
                if (pAmt > 1f) pAmt = 1f;

                // 1. Thick capsule pill unfilled background
                using (var trackPath = PixelIcons.CreateRoundedRect(trackRect, trackRad))
                {
                    using (var tb = new SolidBrush(palette.SliderTrackBg))
                    {
                        g.FillPath(tb, trackPath);
                    }

                    // 2. Left blue fill (strictly SKIP when thumb rests at leftmost stop to prevent left-edge bleed)
                    if (thumbX > leftStopX + 0.35f)
                    {
                        float fillRight = Math.Min(trackRect.Right, thumbX + trackRad);
                        float fillW = Math.Max(0f, fillRight - trackRect.X);
                        if (fillW > 0.5f)
                        {
                            var clipState = g.Save();
                            g.SetClip(trackPath);
                            try
                            {
                                var fillRect = new RectangleF(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                                using (var fillPath = PixelIcons.CreateRoundedRect(fillRect, trackRad))
                                using (var fb = new SolidBrush(palette.AccentTrackFill))
                                {
                                    g.FillPath(fb, fillPath);
                                }
                            }
                            finally
                            {
                                g.Restore(clipState);
                            }
                        }
                    }
                }

                // 3. Embedded discrete stop dots with silky proximity fade as the sliding thumb glides past
                float dotD = 4.5f * scale;
                float dotR = dotD / 2f;
                float fadeInner = trackRad * 0.58f;
                float fadeOuter = trackRad * 1.12f;
                for (int i = 0; i < count; i++)
                {
                    float sx = GetStopX(trackRect, count, i);
                    float dist = Math.Abs(sx - thumbX);
                    if (dist <= fadeInner) continue;

                    float alphaFactor = dist >= fadeOuter ? 1f : (dist - fadeInner) / Math.Max(0.1f, fadeOuter - fadeInner);
                    bool insideFill = sx < thumbX;
                    Color baseDotCol = insideFill ? palette.SliderDotFilled : palette.SliderDotUnfilled;
                    int dotAlpha = Math.Max(0, Math.Min(255, (int)Math.Round(baseDotCol.A * alphaFactor)));
                    Color dotCol = Color.FromArgb(dotAlpha, baseDotCol.R, baseDotCol.G, baseDotCol.B);

                    if (!dragging && hoverIdx == i && alphaFactor > 0.4f)
                    {
                        float hr = 4.5f * scale;
                        int ha = (int)Math.Round((palette.Dark ? 58 : 42) * alphaFactor);
                        using (var hdb = new SolidBrush(Color.FromArgb(ha, palette.AccentBlue)))
                        {
                            g.FillEllipse(hdb, sx - hr, trackCy - hr, hr * 2f, hr * 2f);
                        }
                    }
                    float curR = (!dragging && hoverIdx == i) ? dotR * 1.18f : dotR;
                    using (var db = new SolidBrush(dotCol))
                    {
                        g.FillEllipse(db, sx - curR, trackCy - curR, curR * 2f, curR * 2f);
                    }
                }

                // 4. Smooth hover / drag halo ring around thumb
                if (pAmt > 0.02f || hoverIdx >= 0)
                {
                    float baseHalo = (hoverIdx >= 0 ? 1.8f : 0f) * scale;
                    float haloExpand = Math.Max(baseHalo, pAmt * 3.4f * scale);
                    int haloAlpha = Math.Max(
                        hoverIdx >= 0 ? (palette.Dark ? 34 : 22) : 0,
                        (int)Math.Round((palette.Dark ? 48 : 34) * pAmt)
                    );
                    float haloR = trackRad + haloExpand;
                    using (var hb = new SolidBrush(Color.FromArgb(haloAlpha, palette.AccentBlue)))
                    {
                        g.FillEllipse(hb, thumbX - haloR, trackCy - haloR, haloR * 2f, haloR * 2f);
                    }
                }

                // 5. Large white circular thumb with smooth press scale + elevated 2-layer drop shadow + crisp border
                float strokeW = Math.Max(1.3f, 1.5f * scale);
                float strokeInset = strokeW * 0.5f;
                float extraR = ((hoverIdx >= 0 && pAmt < 0.4f) ? 0.45f : 0f) * scale + pAmt * 1.15f * scale;
                float knobR = trackRad - strokeInset + extraR;
                var knobRect = new RectangleF(
                    thumbX - knobR,
                    trackCy - knobR,
                    knobR * 2f,
                    knobR * 2f
                );
                float shLift = (1.5f + pAmt * 0.9f) * scale;
                var shOuter = new RectangleF(knobRect.X - (0.3f + pAmt * 0.35f) * scale, knobRect.Y + shLift, knobRect.Width + (0.6f + pAmt * 0.7f) * scale, knobRect.Height + 0.6f * scale);
                var shInner = new RectangleF(knobRect.X, knobRect.Y + (0.8f + pAmt * 0.4f) * scale, knobRect.Width, knobRect.Height);
                using (var sb1 = new SolidBrush(Color.FromArgb(palette.Dark ? (int)(45 + 18 * pAmt) : (int)(14 + 10 * pAmt), 0, 0, 0)))
                using (var sb2 = new SolidBrush(Color.FromArgb(palette.Dark ? (int)(65 + 20 * pAmt) : (int)(24 + 10 * pAmt), 0, 0, 0)))
                {
                    g.FillEllipse(sb1, shOuter);
                    g.FillEllipse(sb2, shInner);
                }
                using (var kb = new SolidBrush(palette.SliderThumbBg))
                using (var kp = new Pen(palette.SliderThumbBorder, strokeW))
                {
                    g.FillEllipse(kb, knobRect);
                    g.DrawEllipse(kp, knobRect);
                }
            }
        }
    }
}
