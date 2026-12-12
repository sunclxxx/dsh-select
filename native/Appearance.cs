using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace DshSelect
{
    // Shared surface, text and interaction colors for the desktop windows.
    internal sealed class ThemePalette
    {
        public readonly bool Dark;
        public readonly Color Surface;
        public readonly Color SurfaceSubtle;
        public readonly Color Border;
        public readonly Color Separator;
        public readonly Color HoverBg;
        public readonly Color ActivePillBg;
        public readonly Color ActivePillFg;
        public readonly Color TextPrimary;
        public readonly Color TextSecondary;
        public readonly Color TextMuted;
        public readonly Color PixelInk;
        public readonly Color PixelMid;
        public readonly Color PixelMuted;
        public readonly Color SuccessFg;
        public readonly Color ErrorFg;
        public readonly Color CodeFg;
        public readonly Color TooltipBg;
        public readonly Color TooltipFg;
        public readonly Color AccentBlue;
        public readonly Color AccentTrackFill;
        public readonly Color SliderTrackBg;
        public readonly Color SliderDotUnfilled;
        public readonly Color AccentSoft;

        public ThemePalette(bool dark)
        {
            Dark = dark;
            Surface = dark ? Color.FromArgb(23, 29, 41) : Color.FromArgb(255, 255, 255);
            SurfaceSubtle = dark ? Color.FromArgb(32, 40, 56) : Color.FromArgb(244, 247, 251);
            Border = dark ? Color.FromArgb(57, 70, 90) : Color.FromArgb(216, 224, 235);
            Separator = dark ? Color.FromArgb(44, 56, 75) : Color.FromArgb(232, 237, 244);
            HoverBg = dark ? Color.FromArgb(48, 60, 80) : Color.FromArgb(233, 239, 248);
            ActivePillBg = dark ? Color.FromArgb(55, 99, 217) : Color.FromArgb(48, 94, 219);
            ActivePillFg = Color.White;
            TextPrimary = dark ? Color.FromArgb(239, 244, 252) : Color.FromArgb(23, 36, 58);
            TextSecondary = dark ? Color.FromArgb(197, 208, 225) : Color.FromArgb(66, 82, 107);
            TextMuted = dark ? Color.FromArgb(166, 181, 203) : Color.FromArgb(89, 106, 131);
            SuccessFg = dark ? Color.FromArgb(102, 223, 188) : Color.FromArgb(5, 119, 85);
            ErrorFg = dark ? Color.FromArgb(255, 150, 165) : Color.FromArgb(186, 50, 72);
            CodeFg = dark ? Color.FromArgb(211, 225, 250) : Color.FromArgb(52, 73, 103);
            TooltipBg = dark ? Color.FromArgb(51, 67, 90) : Color.FromArgb(26, 38, 60);
            TooltipFg = dark ? Color.FromArgb(247, 250, 255) : Color.FromArgb(255, 255, 255);
            AccentBlue = dark ? Color.FromArgb(150, 184, 255) : Color.FromArgb(36, 84, 206);
            AccentSoft = dark ? Color.FromArgb(37, 57, 98) : Color.FromArgb(234, 240, 255);
            AccentTrackFill = dark ? Color.FromArgb(132, 168, 255) : Color.FromArgb(55, 105, 234);
            SliderTrackBg = dark ? Color.FromArgb(67, 82, 108) : Color.FromArgb(220, 228, 239);
            SliderDotUnfilled = dark ? Color.FromArgb(131, 151, 184) : Color.FromArgb(147, 165, 192);
            PixelInk = TextPrimary;
            PixelMid = TextSecondary;
            PixelMuted = TextMuted;
        }

        public static Color Blend(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(255, Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, bl)));
        }
    }

    // Preserve the original pixel logo. Action glyphs use DPI-scaled strokes.
    internal static class PixelIcons
    {
        // 20x20 monochrome pixel-art signature brand icon:
        // DeepSeek whale/fish vertically skewered on a capital "I"-beam text-selection cursor (烤鱼式像素融合图标)
        private static readonly string[] Whale20 = new string[]
        {
            "....############....",
            ".........##.........",
            ".........##.........",
            "........####........",
            "......+######+......",
            ".....###.######.....",
            ".....##########.....",
            ".....##..######.....",
            ".....##...######+...",
            ".....##...#######...",
            ".....##...######....",
            "......##..#####+....",
            "......##..####......",
            ".......######.......",
            "........####........",
            ".....+###..###+.....",
            "....####.##.####....",
            ".........##.........",
            ".........##.........",
            "....############...."
        };

        private static readonly Dictionary<string, Bitmap> SpriteCache = new Dictionary<string, Bitmap>();

        private static Bitmap GetCachedSprite(string key, string[] grid, Color primary, Color secondary)
        {
            string fullKey = key + ":" + primary.ToArgb() + ":" + secondary.ToArgb();
            Bitmap cached;
            if (SpriteCache.TryGetValue(fullKey, out cached)) return cached;

            if (SpriteCache.Count >= 48)
            {
                foreach (var old in SpriteCache.Values) { try { old.Dispose(); } catch { } }
                SpriteCache.Clear();
            }

            int h = grid.Length;
            int w = grid[0].Length;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++)
            {
                string row = grid[y];
                for (int x = 0; x < w; x++)
                {
                    char c = row[x];
                    if (c == '#') bmp.SetPixel(x, y, primary);
                    else if (c == '+') bmp.SetPixel(x, y, secondary);
                }
            }
            SpriteCache[fullKey] = bmp;
            return bmp;
        }

        private static void DrawGrid(Graphics g, string key, string[] grid, Rectangle destRect, Color primary, Color secondary)
        {
            var sprite = GetCachedSprite(key, grid, primary, secondary);
            var prevInterp = g.InterpolationMode;
            var prevOffset = g.PixelOffsetMode;
            var prevSmooth = g.SmoothingMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(sprite, destRect);
            g.InterpolationMode = prevInterp;
            g.PixelOffsetMode = prevOffset;
            g.SmoothingMode = prevSmooth;
        }

        public static void DrawWhale(Graphics g, Rectangle rect, Color primary, Color secondary)
        {
            DrawGrid(g, "whale", Whale20, rect, primary, secondary);
        }

        public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color line)
        {
            if (r.Width < 2 || r.Height < 2) return;
            r.Width--; r.Height--;
            using (var path = CreateRoundedRect(r, radius))
            {
                if (!fill.IsEmpty) using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (!line.IsEmpty) using (var pen = new Pen(line)) g.DrawPath(pen, path);
            }
        }

        public static void DrawAction(Graphics g, string id, Rectangle rect, Color color)
        {
            Glyph(g, id == "translate" || id == "explain" ? id : "optimize", rect, color);
        }

        public static void Glyph(Graphics g, string name, Rectangle rect, Color ink)
        {
            if (rect.Width < 1 || rect.Height < 1 || string.IsNullOrEmpty(name)) return;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.TranslateTransform(rect.Left, rect.Top);
            g.ScaleTransform(rect.Width / 20f, rect.Height / 20f);
            using (var p = new Pen(ink, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(ink))
            {
                switch (name)
                {
                    case "translate":
                        g.DrawLine(p, 2, 5, 12, 5); g.DrawLine(p, 7, 2, 7, 5);
                        g.DrawBezier(p, 10, 5, 10, 9, 6, 13, 2, 14);
                        g.DrawBezier(p, 4, 8, 5, 10, 7, 12, 9, 13);
                        g.DrawLines(p, new[] { new Point(10, 17), new Point(14, 8), new Point(18, 17) });
                        g.DrawLine(p, 12, 14, 16, 14);
                        break;
                    case "explain":
                        g.DrawArc(p, 4, 2, 12, 12, 135, 270);
                        g.DrawLine(p, 6, 12, 7, 14); g.DrawLine(p, 14, 12, 13, 14);
                        g.DrawLine(p, 7, 14, 13, 14); g.DrawLine(p, 8, 17, 12, 17);
                        g.DrawArc(p, 7, 5, 6, 6, 180, 70); break;
                    case "optimize":
                        using (var star = new GraphicsPath())
                        {
                            star.AddBezier(8, 3, 9, 8, 10, 9, 15, 10);
                            star.AddBezier(15, 10, 10, 11, 9, 12, 8, 17);
                            star.AddBezier(8, 17, 7, 12, 6, 11, 1, 10);
                            star.AddBezier(1, 10, 6, 9, 7, 8, 8, 3);
                            g.DrawPath(p, star);
                        }
                        g.DrawLine(p, 16, 2, 16, 6); g.DrawLine(p, 14, 4, 18, 4);
                        g.FillEllipse(b, 14, 14, 3, 3); break;
                    case "settings":
                        g.DrawEllipse(p, 4, 4, 12, 12); g.DrawEllipse(p, 8, 8, 4, 4);
                        g.TranslateTransform(10, 10);
                        for (int i = 0; i < 8; ++i) { g.DrawLine(p, 0, 6, 0, 8); g.RotateTransform(45); }
                        break;
                    case "copy":
                        using (var box = CreateRoundedRect(new RectangleF(7, 7, 10, 11), 2)) g.DrawPath(p, box);
                        g.DrawLines(p, new[] { new Point(3, 13), new Point(3, 3), new Point(12, 3) }); break;
                    case "pin": case "pinned":
                        var pin = new[] { new Point(5, 3), new Point(15, 3), new Point(14, 4), new Point(14, 9),
                            new Point(17, 12), new Point(3, 12), new Point(6, 9), new Point(6, 4) };
                        if (name == "pinned") g.FillPolygon(b, pin);
                        g.DrawPolygon(p, pin); g.DrawLine(p, 10, 12, 10, 18); break;
                    case "refresh":
                        g.DrawArc(p, 3, 3, 14, 14, 25, 311);
                        g.DrawLines(p, new[] { new Point(12, 7), new Point(17, 7), new Point(17, 2) }); break;
                    case "close": g.DrawLine(p, 5, 5, 15, 15); g.DrawLine(p, 15, 5, 5, 15); break;
                    case "check": g.DrawLines(p, new[] { new Point(3, 10), new Point(8, 15), new Point(17, 5) }); break;
                    case "right": g.DrawLines(p, new[] { new Point(8, 5), new Point(13, 10), new Point(8, 15) }); break;
                    case "down": g.DrawLines(p, new[] { new Point(5, 8), new Point(10, 13), new Point(15, 8) }); break;
                    case "more": for (int x = 4; x <= 16; x += 6) g.FillEllipse(b, x - 1.5f, 8.5f, 3, 3); break;
                    case "chat":
                        g.DrawPolygon(p, new[] { new Point(3, 3), new Point(17, 3), new Point(17, 14), new Point(9, 14),
                            new Point(4, 18), new Point(4, 14), new Point(3, 14) });
                        g.DrawLine(p, 7, 8, 13, 8); break;
                    case "save":
                        g.DrawPolygon(p, new[] { new Point(4, 3), new Point(16, 3), new Point(16, 17), new Point(10, 13), new Point(4, 17) }); break;
                    case "compare":
                        using (var box = CreateRoundedRect(new RectangleF(2, 3, 16, 14), 2)) g.DrawPath(p, box);
                        g.DrawLine(p, 10, 3, 10, 17); break;
                    case "send":
                        g.DrawLine(p, 10, 17, 10, 3);
                        g.DrawLines(p, new[] { new Point(4, 9), new Point(10, 3), new Point(16, 9) }); break;
                }
            }
            g.Restore(state);
        }

        public static void DrawChevronRight(Graphics g, Rectangle r, Color c) { Glyph(g, "right", r, c); }
        public static void DrawChevronDown(Graphics g, Rectangle r, Color c) { Glyph(g, "down", r, c); }
        public static void DrawChevronDown16(Graphics g, Rectangle r, Color c) { Glyph(g, "down", r, c); }
        public static void DrawSettings(Graphics g, Rectangle r, Color c) { Glyph(g, "settings", r, c); }
        public static void DrawClose(Graphics g, Rectangle r, Color c) { Glyph(g, "close", r, c); }
        public static void DrawCheck(Graphics g, Rectangle r, Color c) { Glyph(g, "check", r, c); }
        public static void DrawRefresh(Graphics g, Rectangle r, Color c) { Glyph(g, "refresh", r, c); }
        public static void DrawCopy(Graphics g, Rectangle r, Color c, bool on) { Glyph(g, on ? "check" : "copy", r, c); }
        public static void DrawPin(Graphics g, Rectangle r, Color c, bool on) { Glyph(g, on ? "pinned" : "pin", r, c); }

        public static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
        {
            var gp = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                gp.AddRectangle(r);
                return gp;
            }
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }
}
