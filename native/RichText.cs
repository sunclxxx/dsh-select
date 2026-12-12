using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DshSelect
{
    // Compact Markdown rendering for the result window and offline preview.
    internal static class MarkdownRtfConverter
    {
        private static string ColorToRtf(Color c)
        {
            return "\\red" + c.R + "\\green" + c.G + "\\blue" + c.B + ";";
        }

        private static void AppendEscaped(StringBuilder sb, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < text.Length; i++)
            {
                AppendEscapedChar(sb, text[i]);
            }
        }

        private static void AppendEscapedChar(StringBuilder sb, char ch)
        {
            if (ch == '\\' || ch == '{' || ch == '}')
            {
                sb.Append('\\').Append(ch);
            }
            else if (ch == '\t')
            {
                sb.Append("\\tab ");
            }
            else if (ch >= 0x20 && ch <= 0x7E)
            {
                sb.Append(ch);
            }
            else if (ch == '\n')
            {
                sb.Append("\\line ");
            }
            else
            {
                short signedVal = unchecked((short)ch);
                sb.Append("\\u").Append(signedVal).Append('?');
            }
        }

        private static int MapPxToHalfPoints(int fontSizePx)
        {
            // 12px -> 9pt (18), 13px -> 9.5pt (19), 14px -> 10.5pt (21), 15px -> 11pt (22)
            double pt = fontSizePx * 0.75;
            return Math.Max(16, Math.Min(28, (int)Math.Round(pt * 2.0)));
        }

        private static void AppendInline(StringBuilder sb, string line, int baseHalfPts)
        {
            int i = 0;
            int len = line.Length;
            while (i < len)
            {
                // Inline code `...` (clean monospace with crisp contrast, no bulky vertical highlight box)
                if (line[i] == '`')
                {
                    int end = line.IndexOf('`', i + 1);
                    if (end > i + 1)
                    {
                        string code = line.Substring(i + 1, end - i - 1);
                        sb.Append("{\\f1\\fs").Append(Math.Max(15, baseHalfPts - 1)).Append("\\cf3\\b ");
                        AppendEscaped(sb, code);
                        sb.Append('}');
                        i = end + 1;
                        continue;
                    }
                }

                // Bold **...**
                if (i + 1 < len && line[i] == '*' && line[i + 1] == '*')
                {
                    int end = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        sb.Append("{\\b ");
                        AppendInline(sb, line.Substring(i + 2, end - i - 2), baseHalfPts);
                        sb.Append('}');
                        i = end + 2;
                        continue;
                    }
                }

                // Italic *...*
                if (line[i] == '*' && i + 1 < len && line[i + 1] != ' ' && line[i + 1] != '*')
                {
                    int end = line.IndexOf('*', i + 1);
                    if (end > i + 1 && line[end - 1] != ' ')
                    {
                        sb.Append("{\\i ");
                        AppendEscaped(sb, line.Substring(i + 1, end - i - 1));
                        sb.Append('}');
                        i = end + 1;
                        continue;
                    }
                }

                int next = i + 1;
                while (next < len && line[next] != '`' && line[next] != '*')
                {
                    next++;
                }
                AppendEscaped(sb, line.Substring(i, next - i));
                i = next;
            }
        }

        private static void AppendColorTable(StringBuilder sb, ThemePalette palette)
        {
            sb.Append(@"{\colortbl ;");
            sb.Append(ColorToRtf(palette.TextPrimary));                         // \cf1
            sb.Append(ColorToRtf(palette.TextMuted));                           // \cf2
            sb.Append(ColorToRtf(palette.CodeFg));                              // \cf3
            sb.Append(ColorToRtf(palette.ErrorFg));                             // \cf4
            sb.Append(ColorToRtf(palette.TextSecondary));                       // \cf5
            sb.Append("}");
        }

        public static string Convert(
            string markdown,
            ThemePalette palette,
            int fontSizePx,
            bool isError,
            string status = null)
        {
            int baseHalfPts = MapPxToHalfPoints(fontSizePx);
            int codeHalfPts = Math.Max(15, baseHalfPts - 2);
            var sb = new StringBuilder(Math.Max(512, (markdown != null ? markdown.Length * 3 : 256)));

            sb.Append(@"{\rtf1\ansi\ansicpg65001\deff0\nouicompat");
            sb.Append(@"{\fonttbl{\f0\fnil\fcharset134 Microsoft YaHei UI;}{\f1\fmodern\fcharset0 Consolas;}}");
            AppendColorTable(sb, palette);
            // Tight, balanced optical line spacing (\sl212\slmult1 counters YaHei UI's tall built-in leading)
            sb.Append("\\viewkind4\\uc1\\pard\\sl212\\slmult1\\sa36\\f0\\fs").Append(baseHalfPts);

            if (isError)
            {
                sb.Append("\\cf4 ");
                AppendEscaped(sb, markdown ?? "");
                sb.Append("}");
                return sb.ToString();
            }

            string text = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

            sb.Append("\\cf1 ");
            string[] lines = text.Split('\n');
            bool inCodeBlock = false;

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string line = lines[idx];
                string trimmed = line.TrimStart();

                if (trimmed.StartsWith("```"))
                {
                    inCodeBlock = !inCodeBlock;
                    if (!inCodeBlock && idx + 1 < lines.Length)
                    {
                        sb.Append("\\par\\pard\\sl212\\slmult1\\sa36\\f0\\fs").Append(baseHalfPts).Append("\\cf1 ");
                    }
                    continue;
                }

                if (idx > 0 && !lines[idx - 1].TrimStart().StartsWith("```"))
                {
                    sb.Append("\\par");
                }

                if (inCodeBlock)
                {
                    sb.Append("\\pard\\li140\\sl206\\slmult1\\sa8\\f1\\fs").Append(codeHalfPts).Append("\\cf3 ");
                    AppendEscaped(sb, line);
                    continue;
                }

                // Headings (compact scale, tight vertical rhythm)
                if (trimmed.StartsWith("### "))
                {
                    sb.Append("\\pard\\sl208\\slmult1\\sb40\\sa24\\f0\\fs").Append(baseHalfPts + 1).Append("\\cf1{\\b ");
                    AppendInline(sb, trimmed.Substring(4), baseHalfPts + 1);
                    sb.Append("}");
                    continue;
                }
                if (trimmed.StartsWith("## "))
                {
                    sb.Append("\\pard\\sl208\\slmult1\\sb50\\sa26\\f0\\fs").Append(baseHalfPts + 2).Append("\\cf1{\\b ");
                    AppendInline(sb, trimmed.Substring(3), baseHalfPts + 2);
                    sb.Append("}");
                    continue;
                }
                if (trimmed.StartsWith("# "))
                {
                    sb.Append("\\pard\\sl208\\slmult1\\sb50\\sa30\\f0\\fs").Append(baseHalfPts + 3).Append("\\cf1{\\b ");
                    AppendInline(sb, trimmed.Substring(2), baseHalfPts + 3);
                    sb.Append("}");
                    continue;
                }

                // Blockquote
                if (trimmed.StartsWith("> "))
                {
                    sb.Append("\\pard\\li150\\sl210\\slmult1\\sa30\\f0\\fs").Append(baseHalfPts).Append("\\cf5 ");
                    AppendInline(sb, trimmed.Substring(2), baseHalfPts);
                    continue;
                }

                // Bullet item
                if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• "))
                {
                    sb.Append("\\pard\\li180\\fi-130\\sl210\\slmult1\\sa22\\f0\\fs").Append(baseHalfPts).Append("\\cf1 ");
                    sb.Append("\\u8226?  ");
                    AppendInline(sb, trimmed.Substring(2), baseHalfPts);
                    continue;
                }

                // Empty line (compact visual break)
                if (trimmed.Length == 0)
                {
                    sb.Append("\\pard\\sl90\\slmult1\\sa16\\f0\\fs").Append(Math.Max(10, baseHalfPts - 10)).Append(" ");
                    continue;
                }

                // Regular paragraph
                sb.Append("\\pard\\sl212\\slmult1\\sa36\\f0\\fs").Append(baseHalfPts).Append("\\cf1 ");
                AppendInline(sb, line, baseHalfPts);
            }

            if (!string.IsNullOrEmpty(status))
            {
                sb.Append("\\par\\pard\\sb80\\f0\\fs").Append(baseHalfPts).Append("\\cf4 ");
                AppendEscaped(sb, status);
            }
            sb.Append("}");
            return sb.ToString();
        }

    }

    internal sealed class ModernRichTextBox : RichTextBox
    {
        private static bool _msftEditLoaded;

        protected override CreateParams CreateParams
        {
            get
            {
                if (!_msftEditLoaded)
                {
                    try { NativeMethods.LoadLibrary("Msftedit.dll"); } catch { }
                    _msftEditLoaded = true;
                }
                var cp = base.CreateParams;
                cp.ClassName = "RICHEDIT50W";
                return cp;
            }
        }

        public Action OnEphemeralCopyCompleted;
        public Func<Point, bool> ShouldPassThroughHitTest;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_NCHITTEST && ShouldPassThroughHitTest != null)
            {
                long lp = m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                if (ShouldPassThroughHitTest(new Point(x, y)))
                {
                    m.Result = new IntPtr(NativeMethods.HTTRANSPARENT);
                    return;
                }
            }
            if (m.Msg == NativeMethods.WM_COPY)
            {
                string sel = SelectedText;
                if (!string.IsNullOrEmpty(sel))
                {
                    if (ClipboardHelper.SetEphemeralText(Handle, sel) && OnEphemeralCopyCompleted != null)
                    {
                        OnEphemeralCopyCompleted();
                    }
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = palette.Surface;
            ForeColor = palette.TextPrimary;
            if (IsHandleCreated)
            {
                try
                {
                    NativeMethods.SetWindowTheme(Handle, palette.Dark ? "DarkMode_Explorer" : "Explorer", null);
                }
                catch { }
            }
        }

        public NativeMethods.POINT GetScrollPosPoint()
        {
            var pt = new NativeMethods.POINT();
            if (IsHandleCreated)
            {
                NativeMethods.SendMessage(Handle, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref pt);
            }
            return pt;
        }

        public void SetScrollPosPoint(NativeMethods.POINT pt)
        {
            if (IsHandleCreated)
            {
                NativeMethods.SendMessage(Handle, NativeMethods.EM_SETSCROLLPOS, IntPtr.Zero, ref pt);
            }
        }

        public void SetRedraw(bool enabled)
        {
            if (IsHandleCreated)
            {
                NativeMethods.SendMessage(Handle, NativeMethods.WM_SETREDRAW, new IntPtr(enabled ? 1 : 0), IntPtr.Zero);
                if (enabled) Invalidate(); // Coalesce with pending layout and scroll changes.
            }
        }

        /// <summary>
        /// Synchronously measures full wrapped RTF content height in pixels via EM_FORMATRANGE (measure-only).
        /// Immune to scroll offset, current viewport clipping, and RICHEDIT50W deferred background layout.
        /// </summary>
        public int MeasureContentHeightPx(int fallbackWidthPx, int fallbackLineExtraPx)
        {
            if (!IsHandleCreated) return -1;
            int textLen = TextLength;
            if (textLen <= 0) return 0;

            int formatWidthPx = 0;
            var editRect = new NativeMethods.RECT();
            NativeMethods.SendMessage(Handle, NativeMethods.EM_GETRECT, IntPtr.Zero, ref editRect);
            if (editRect.Right - editRect.Left >= 40)
            {
                formatWidthPx = editRect.Right - editRect.Left;
            }
            if (formatWidthPx < 40)
            {
                formatWidthPx = ClientSize.Width >= 40 ? ClientSize.Width : fallbackWidthPx;
            }
            if (formatWidthPx < 40) return -1;

            int measuredPx = -1;
            IntPtr hdc = NativeMethods.GetDC(Handle);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    int dpiX = NativeMethods.GetDeviceCaps(hdc, NativeMethods.LOGPIXELSX);
                    int dpiY = NativeMethods.GetDeviceCaps(hdc, NativeMethods.LOGPIXELSY);
                    if (dpiX <= 0) dpiX = 96;
                    if (dpiY <= 0) dpiY = 96;

                    int widthTwips = Math.Max(720, (int)Math.Floor((formatWidthPx - 2) * 1440.0 / dpiX));
                    int maxHeightTwips = 1440 * 40; // 40 inches ceiling (~3840px at 96 DPI)

                    var fmt = new NativeMethods.FORMATRANGE();
                    fmt.hdc = hdc;
                    fmt.hdcTarget = hdc;
                    fmt.rc = new NativeMethods.RECT { Left = 0, Top = 0, Right = widthTwips, Bottom = maxHeightTwips };
                    fmt.rcPage = fmt.rc;
                    fmt.chrg = new NativeMethods.CHARRANGE { cpMin = 0, cpMax = -1 };

                    NativeMethods.SendMessage(Handle, NativeMethods.EM_FORMATRANGE, IntPtr.Zero, ref fmt);
                    if (fmt.rc.Bottom > fmt.rc.Top)
                    {
                        measuredPx = (int)Math.Ceiling((fmt.rc.Bottom - fmt.rc.Top) * (dpiY / 1440.0));
                    }
                }
                catch { }
                finally
                {
                    try { NativeMethods.SendMessage(Handle, NativeMethods.EM_FORMATRANGE, IntPtr.Zero, IntPtr.Zero); } catch { }
                    NativeMethods.ReleaseDC(Handle, hdc);
                }
            }

            if (measuredPx <= 0)
            {
                try
                {
                    Point firstPos = GetPositionFromCharIndex(0);
                    Point lastPos = GetPositionFromCharIndex(Math.Max(0, textLen - 1));
                    int diffPx = (lastPos.Y - firstPos.Y) + fallbackLineExtraPx;
                    if (diffPx > 0) measuredPx = diffPx;
                }
                catch { }
            }

            return measuredPx;
        }
    }
}
