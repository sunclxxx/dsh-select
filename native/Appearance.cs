using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace DshSelect
{
    // Codex monochrome neutral palette matching dsh-lite exact dark/light tones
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
        public readonly Color SliderThumbBg;
        public readonly Color SliderThumbBorder;
        public readonly Color SliderDotFilled;
        public readonly Color SliderDotUnfilled;

        public ThemePalette(bool dark)
        {
            Dark = dark;
            if (dark)
            {
                Surface = Color.FromArgb(24, 24, 28);           // #18181C
                SurfaceSubtle = Color.FromArgb(32, 32, 38);     // #202026
                Border = Color.FromArgb(50, 50, 58);            // #32323A
                Separator = Color.FromArgb(40, 40, 47);         // #28282F
                HoverBg = Color.FromArgb(43, 43, 51);           // #2B2B33
                ActivePillBg = Color.FromArgb(240, 242, 246);   // Inverted crisp off-white
                ActivePillFg = Color.FromArgb(18, 18, 22);      // Deep ink
                TextPrimary = Color.FromArgb(242, 242, 246);    // #F2F2F6
                TextSecondary = Color.FromArgb(170, 170, 182);  // #AAAAB6
                TextMuted = Color.FromArgb(124, 124, 138);      // #7C7C8A
                PixelInk = Color.FromArgb(240, 242, 246);       // Exact dsh-lite dark whaleDark
                PixelMid = Color.FromArgb(198, 204, 216);       // Exact dsh-lite dark whaleMid
                PixelMuted = Color.FromArgb(150, 152, 164);     // Muted dark icon
                SuccessFg = Color.FromArgb(74, 222, 128);       // #4ADE80
                ErrorFg = Color.FromArgb(248, 113, 113);        // #F87171
                CodeFg = Color.FromArgb(212, 216, 226);         // Clean monochrome code tint
                TooltipBg = Color.FromArgb(38, 38, 45);
                TooltipFg = Color.FromArgb(240, 242, 246);
                AccentBlue = Color.FromArgb(79, 156, 249);      // #4F9CF9
                AccentTrackFill = Color.FromArgb(47, 129, 247); // #2F81F7
                SliderTrackBg = Color.FromArgb(43, 44, 53);     // #2B2C35
                SliderThumbBg = Color.FromArgb(248, 250, 252);  // #F8FAFC
                SliderThumbBorder = Color.FromArgb(71, 75, 89); // #474B59
                SliderDotFilled = Color.FromArgb(160, 255, 255, 255);
                SliderDotUnfilled = Color.FromArgb(107, 109, 124); // #6B6D7C
            }
            else
            {
                Surface = Color.FromArgb(255, 255, 255);        // #FFFFFF
                SurfaceSubtle = Color.FromArgb(245, 245, 248);  // #F5F5F8
                Border = Color.FromArgb(222, 222, 230);         // #DEDEE6
                Separator = Color.FromArgb(236, 236, 241);      // #ECECF1
                HoverBg = Color.FromArgb(240, 240, 244);        // #F0F0F4
                ActivePillBg = Color.FromArgb(28, 32, 41);      // Exact dsh-lite ink pill
                ActivePillFg = Color.FromArgb(255, 255, 255);   // Pure white
                TextPrimary = Color.FromArgb(24, 24, 28);       // #18181C
                TextSecondary = Color.FromArgb(92, 92, 104);    // #5C5C68
                TextMuted = Color.FromArgb(110, 112, 126);      // #6E707E (>= 4.5:1 contrast on light surfaces)
                PixelInk = Color.FromArgb(28, 32, 41);          // Exact dsh-lite light whaleDark
                PixelMid = Color.FromArgb(62, 70, 86);          // Exact dsh-lite light whaleMid
                PixelMuted = Color.FromArgb(88, 94, 108);       // Subtle dark gray icon
                SuccessFg = Color.FromArgb(22, 163, 74);        // #16A34A
                ErrorFg = Color.FromArgb(220, 38, 38);          // #DC2626
                CodeFg = Color.FromArgb(52, 58, 72);            // Clean monochrome code ink
                TooltipBg = Color.FromArgb(24, 26, 32);
                TooltipFg = Color.FromArgb(250, 250, 252);
                AccentBlue = Color.FromArgb(25, 118, 210);      // #1976D2
                AccentTrackFill = Color.FromArgb(25, 118, 210); // #1976D2
                SliderTrackBg = Color.FromArgb(229, 231, 235);  // #E5E7EB
                SliderThumbBg = Color.FromArgb(255, 255, 255);  // #FFFFFF
                SliderThumbBorder = Color.FromArgb(209, 213, 219); // #D1D5DB
                SliderDotFilled = Color.FromArgb(110, 12, 45, 95);
                SliderDotUnfilled = Color.FromArgb(156, 163, 175); // #9CA3AF
            }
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

    /// <summary>
    /// Unified black/monochrome pixel-art icon set matching dsh-lite's exact pixel whale aesthetic.
    /// Every glyph is rendered with NearestNeighbor crisp pixel blocks (zero blur).
    /// </summary>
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

        // 16x16 pixel-art Translate (文 / A)
        private static readonly string[] Translate16 = new string[]
        {
            "................",
            "....##..........",
            ".########.......",
            "....##..........",
            "..##..##........",
            "..##..##........",
            "...####.........",
            "..##..##...##...",
            ".##....#..####..",
            ".........##..##.",
            ".........##..##.",
            ".........######.",
            ".........##..##.",
            ".........##..##.",
            "................",
            "................"
        };

        // 16x16 pixel-art Explain (Lightbulb with rays)
        private static readonly string[] Explain16 = new string[]
        {
            ".......##.......",
            "..#..........#..",
            ".....######.....",
            "....##....##....",
            "...##......##...",
            "...##......##...",
            "...##......##...",
            "....##....##....",
            ".....##..##.....",
            ".....######.....",
            "................",
            ".....######.....",
            ".....######.....",
            "......####......",
            "................",
            "................"
        };

        // 16x16 pixel-art Optimize Prompt (AI Sparkles)
        private static readonly string[] Optimize16 = new string[]
        {
            "................",
            "......##........",
            "......##....#...",
            ".....####..###..",
            ".....####...#...",
            "....######......",
            ".############...",
            ".############...",
            "....######......",
            ".....####.......",
            ".....####..#....",
            "......##..###...",
            "......##...#....",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Right Chevron (>)
        private static readonly string[] ChevronRight16 = new string[]
        {
            "................",
            "................",
            "................",
            ".....##.........",
            "......##........",
            ".......##.......",
            "........##......",
            ".........##.....",
            ".........##.....",
            "........##......",
            ".......##.......",
            "......##........",
            ".....##.........",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Left Chevron (<)
        private static readonly string[] ChevronLeft16 = new string[]
        {
            "................",
            "................",
            "................",
            ".........##.....",
            "........##......",
            ".......##.......",
            "......##........",
            ".....##.........",
            ".....##.........",
            "......##........",
            ".......##.......",
            "........##......",
            ".........##.....",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Down Chevron (v) — exact 90-degree clockwise rotation of ChevronRight16
        private static readonly string[] ChevronDown16 = new string[]
        {
            "................",
            "................",
            "................",
            "................",
            "................",
            "...#........#...",
            "...##......##...",
            "....##....##....",
            ".....##..##.....",
            "......####......",
            ".......##.......",
            "................",
            "................",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Settings Gear (classic 8-tooth symmetric monochrome matching dsh-lite)
        private static readonly string[] Settings16 = new string[]
        {
            "................",
            ".......##.......",
            "..##...##...##..",
            "..###.####.###..",
            "...##########...",
            "...####..####...",
            "...###....###...",
            ".#####....#####.",
            ".#####....#####.",
            "...###....###...",
            "...####..####...",
            "...##########...",
            "..###.####.###..",
            "..##...##...##..",
            ".......##.......",
            "................"
        };

        // 16x16 pixel-art Close (x)
        private static readonly string[] Close16 = new string[]
        {
            "................",
            "................",
            "................",
            "...##......##...",
            "....##....##....",
            ".....##..##.....",
            "......####......",
            ".......##.......",
            ".......##.......",
            "......####......",
            ".....##..##.....",
            "....##....##....",
            "...##......##...",
            "................",
            "................",
            "................"
        };

        // 12x12 pixel-art Down Chevron (v)
        private static readonly string[] ChevronDown12 = new string[]
        {
            "............",
            "............",
            "............",
            ".##......##.",
            "..##....##..",
            "...##..##...",
            "....####....",
            ".....##.....",
            "............",
            "............",
            "............",
            "............"
        };

        // 16x16 pixel-art Copy (overlapping documents)
        private static readonly string[] Copy16 = new string[]
        {
            "................",
            "..########......",
            "..##....##......",
            "..##............",
            "..##..########..",
            "..##..##....##..",
            "..##..##....##..",
            "..##..##....##..",
            "..##..##....##..",
            "..##..##....##..",
            "......##....##..",
            "......##....##..",
            "......########..",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Checkmark (✓)
        private static readonly string[] Check16 = new string[]
        {
            "................",
            "................",
            "................",
            ".............##.",
            "............##..",
            "...........##...",
            "..........##....",
            "..##.....##.....",
            "...##...##......",
            "....##.##.......",
            ".....###........",
            "......#.........",
            "................",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Refresh (circular reload arrow)
        private static readonly string[] Refresh16 = new string[]
        {
            "................",
            ".....######.....",
            "...###....###...",
            "..##.......###..",
            "..##.......####.",
            "..##......#####.",
            "..##............",
            "..##............",
            "..##............",
            "..##........##..",
            "..##........##..",
            "...###....###...",
            ".....######.....",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Pin (unpinned outline)
        private static readonly string[] PinOutline16 = new string[]
        {
            "................",
            "....########....",
            "....##....##....",
            ".....##..##.....",
            ".....##..##.....",
            ".....##..##.....",
            "....##....##....",
            "...##......##...",
            "...##########...",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            "................",
            "................"
        };

        // 16x16 pixel-art Pin (pinned solid filled)
        private static readonly string[] PinFilled16 = new string[]
        {
            "................",
            "....########....",
            "....########....",
            ".....######.....",
            ".....######.....",
            ".....######.....",
            "....########....",
            "...##########...",
            "...##########...",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            "................",
            "................"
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

        public static void DrawAction(Graphics g, string actionId, Rectangle rect, Color color)
        {
            string key = actionId == "translate" ? "tr" : (actionId == "explain" ? "ex" : "op");
            string[] grid = actionId == "translate"
                ? Translate16
                : (actionId == "explain" ? Explain16 : Optimize16);
            DrawGrid(g, key, grid, rect, color, color);
        }

        public static void DrawChevronRight(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cr", ChevronRight16, rect, color, color);
        }

        public static void DrawChevronLeft(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cl", ChevronLeft16, rect, color, color);
        }

        public static void DrawChevronDown(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cd", ChevronDown12, rect, color, color);
        }

        public static void DrawChevronDown16(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cd16", ChevronDown16, rect, color, color);
        }

        public static void DrawSettings(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cfg", Settings16, rect, color, color);
        }

        public static void DrawClose(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cls", Close16, rect, color, color);
        }

        public static void DrawCopy(Graphics g, Rectangle rect, Color color, bool copied)
        {
            DrawGrid(g, copied ? "chk" : "cp", copied ? Check16 : Copy16, rect, color, color);
        }

        public static void DrawCheck(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "chk", Check16, rect, color, color);
        }

        public static void DrawRefresh(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "rf", Refresh16, rect, color, color);
        }

        public static void DrawPin(Graphics g, Rectangle rect, Color color, bool pinned)
        {
            DrawGrid(g, pinned ? "pin1" : "pin0", pinned ? PinFilled16 : PinOutline16, rect, color, color);
        }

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
