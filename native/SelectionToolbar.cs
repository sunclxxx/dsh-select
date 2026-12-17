using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace DshSelect
{
    /// <summary>
    /// Compact selection toolbar with a pixel logo and DPI-scaled action icons
    /// and a right-side ">" chevron that opens ModelQuickPanelForm.
    /// Rendered via per-pixel alpha UpdateLayeredWindow for silky semicircular ends and soft drop shadow.
    /// </summary>
    internal sealed class SelectionToolbarForm : Form
    {
        private readonly Action<string, string, Point, RunModelOverride, bool> _onActionSelected;
        private readonly Action _onRequestFreshModels;
        private readonly Action<RunModelOverride> _onWarmRoute;
        public string HoverAction { get { return _hoverSlot >= 0 && _hoverSlot < _config.Actions.Count ? _config.Actions[_hoverSlot].Id : ""; } }
        private readonly ModelQuickPanelForm _drawer;
        private readonly MiniTooltipForm _miniTip;
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private readonly System.Windows.Forms.Timer _tipTimer;
        private const int WarmDelay = 45;
        private const int TipDelay = 220;
        private bool _warmPending;

        private HelperConfig _config;
        private ModelCatalogCache _catalog;
        private ThemePalette _palette;
        private string _selectedText;
        private bool _selectionTruncated;
        private Point _anchorScreenPoint;
        private float _scale = 1f;

        private int _shadowPad;
        private Rectangle _pillRect; // Local coords inside layered bitmap
        private readonly List<Rectangle> _actionRects = new List<Rectangle>();
        private Rectangle _expandRect;
        private int _hoverSlot = -1; // 0..N-1 = actions, 100 = expand ">"
        private byte _currentAlpha = 255;
        private float _fadeProgress = 1f;
        private bool _drawerOpen;
        private Bitmap _fadeBitmap;

        public ModelQuickPanelForm Drawer { get { return _drawer; } }
        public int SelectionLength { get { return _selectedText == null ? 0 : _selectedText.Length; } }

        public void SetDrawerOpenForPreview(bool open)
        {
            _drawerOpen = open;
        }

        public SelectionToolbarForm(
            HelperConfig config,
            ModelCatalogCache catalog,
            Action<string, string, Point, RunModelOverride, bool> onActionSelected,
            Action onRequestFreshModels,
            Action<string, string, string> onPersistModel,
            Action onOpenSettings,
            Action<RunModelOverride> onWarmRoute)
        {
            _config = config;
            _catalog = catalog;
            _onActionSelected = onActionSelected;
            _onRequestFreshModels = onRequestFreshModels;
            _onWarmRoute = onWarmRoute;
            _palette = new ThemePalette(config.ResolveDarkMode());

            _miniTip = new MiniTooltipForm();
            _drawer = new ModelQuickPanelForm(_palette, catalog, () => RenderLayered(), onPersistModel, onOpenSettings, onWarmRoute);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;

            _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _fadeTimer.Tick += (s, e) =>
            {
                if (!Visible) { _fadeTimer.Stop(); InvalidateFadeCache(); return; }
                _fadeProgress = Math.Min(1f, _fadeProgress + 0.24f);
                float inv = 1f - _fadeProgress;
                float eased = 1f - inv * inv * inv;
                int next = (int)Math.Round(36f + (255f - 36f) * eased);
                if (_fadeProgress >= 1f || next >= 255)
                {
                    _currentAlpha = 255;
                    _fadeTimer.Stop();
                }
                else
                {
                    _currentAlpha = (byte)next;
                }
                PresentFadeFrame();
            };

            _tipTimer = new System.Windows.Forms.Timer { Interval = TipDelay };
            _tipTimer.Tick += (s, e) =>
            {
                _tipTimer.Stop();
                if (_warmPending && Visible && HoverAction.Length > 0)
                {
                    _warmPending = false;
                    _onWarmRoute(_drawer.BuildRunOverrideIfNeeded());
                    _tipTimer.Interval = TipDelay - WarmDelay;
                    _tipTimer.Start();
                    return;
                }
                ShowTooltipForHoveredSlot();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW |
                              NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE;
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
            if (m.Msg == NativeMethods.WM_NCHITTEST)
            {
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                Point local = PointToClient(new Point(x, y));
                if (!_pillRect.Contains(local))
                {
                    m.Result = new IntPtr(NativeMethods.HTTRANSPARENT);
                    return;
                }
                m.Result = new IntPtr(NativeMethods.HTCLIENT);
                return;
            }
            base.WndProc(ref m);
        }

        public void RefreshThemeAndModels(HelperConfig config, ModelCatalogCache catalog)
        {
            _config = config;
            _catalog = catalog;
            _palette = new ThemePalette(config.ResolveDarkMode());
            _drawer.SyncFromHost(config, catalog, _palette);
            if (Visible)
            {
                RecalculateLayout();
                RenderLayered();
            }
        }

        private void RecalculateLayout()
        {
            _scale = NativeMethods.GetDpiScale(IsHandleCreated ? Handle : IntPtr.Zero);
            _shadowPad = NativeMethods.Scale(10, _scale);

            int pillH = NativeMethods.Scale(35, _scale);
            int padLeft = NativeMethods.Scale(9, _scale);
            int padRight = NativeMethods.Scale(5, _scale);
            int whaleW = NativeMethods.Scale(20, _scale);
            int divGap = NativeMethods.Scale(9, _scale);
            int btnW = NativeMethods.Scale(28, _scale);
            int btnH = NativeMethods.Scale(28, _scale);
            int btnGap = NativeMethods.Scale(3, _scale);
            int expandW = NativeMethods.Scale(26, _scale);

            _actionRects.Clear();
            int curX = _shadowPad + padLeft + whaleW + divGap;
            int btnY = _shadowPad + (pillH - btnH) / 2;

            for (int i = 0; i < _config.Actions.Count; i++)
            {
                _actionRects.Add(new Rectangle(curX, btnY, btnW, btnH));
                curX += btnW + btnGap;
            }

            // Right hairline divider + ">" expand button
            curX += NativeMethods.Scale(4, _scale);
            _expandRect = new Rectangle(curX, btnY, expandW, btnH);
            curX += expandW + padRight;

            int pillW = curX - _shadowPad;
            _pillRect = new Rectangle(_shadowPad, _shadowPad, pillW, pillH);
            Size = new Size(pillW + _shadowPad * 2, pillH + _shadowPad * 2);
        }

        public Rectangle GetPillScreenBounds()
        {
            if (IsHandleCreated)
            {
                NativeMethods.RECT r;
                if (NativeMethods.GetWindowRect(Handle, out r))
                {
                    return new Rectangle(r.Left + _pillRect.X, r.Top + _pillRect.Y, _pillRect.Width, _pillRect.Height);
                }
            }
            return new Rectangle(Left + _pillRect.X, Top + _pillRect.Y, _pillRect.Width, _pillRect.Height);
        }

        internal void PreparePreview()
        {
            if (!IsHandleCreated) CreateHandle();
            RecalculateLayout();
        }

        public void ShowForSelection(string text, Point cursorScreenPt, bool preferAbove, bool truncated = false)
        {
            if (string.IsNullOrEmpty(text) || _config.Actions.Count == 0) return;

            _selectedText = text;
            _selectionTruncated = truncated;
            _hoverSlot = -1;
            _drawerOpen = false;
            _drawer.Hide();
            _miniTip.HideTip();
            _drawer.ResetForNewSelection(_config);
            _palette = new ThemePalette(_config.ResolveDarkMode());

            if (!IsHandleCreated) CreateHandle();
            RecalculateLayout();

            var screen = Screen.FromPoint(cursorScreenPt).WorkingArea;
            int clearance = NativeMethods.Scale(14, _scale);
            int pillCenterOffset = _shadowPad + _pillRect.Width / 2;

            int x = cursorScreenPt.X - pillCenterOffset;
            int y = preferAbove
                ? (cursorScreenPt.Y - _pillRect.Height - clearance - _shadowPad)
                : (cursorScreenPt.Y + clearance - _shadowPad);

            if (y + _shadowPad + _pillRect.Height > screen.Bottom - 8)
            {
                y = cursorScreenPt.Y - _pillRect.Height - clearance - _shadowPad;
            }
            if (y + _shadowPad < screen.Top + 8)
            {
                y = cursorScreenPt.Y + clearance - _shadowPad;
            }
            if (x + _shadowPad < screen.Left + 8) x = screen.Left + 8 - _shadowPad;
            if (x + _shadowPad + _pillRect.Width > screen.Right - 8) x = screen.Right - 8 - _pillRect.Width - _shadowPad;

            Location = new Point(x, y);
            _anchorScreenPoint = new Point(x + _shadowPad, y + _shadowPad);

            _fadeProgress = 0.18f;
            _currentAlpha = 146;
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                x, y, Width, Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW
            );
            Visible = true;
            RenderLayered();
            _fadeTimer.Start();
            if (_onWarmRoute != null) _onWarmRoute(null);
        }

        public void HideAndWipe()
        {
            _fadeTimer.Stop();
            _tipTimer.Stop();
            InvalidateFadeCache();
            _miniTip.HideTip();
            _drawerOpen = false;
            _drawer.Hide();
            _drawer.ResetForNewSelection(_config);
            _selectedText = null;
            _selectionTruncated = false;
            _hoverSlot = -1;
            if (Visible) Hide();
        }

        public bool ContainsScreenPoint(Point pt)
        {
            if (_drawerOpen && _drawer.ContainsScreenPoint(pt)) return true;
            return Visible && GetPillScreenBounds().Contains(pt);
        }

        private void ShowTooltipForHoveredSlot()
        {
            if (!Visible || _hoverSlot < 0) return;
            string tip = "";
            Rectangle target = Rectangle.Empty;

            if (_hoverSlot == 100)
            {
                tip = _drawerOpen ? "收起模型设置" : "模型与思考强度";
                target = _expandRect;
            }
            else if (_hoverSlot >= 0 && _hoverSlot < _config.Actions.Count && _hoverSlot < _actionRects.Count)
            {
                tip = _config.Actions[_hoverSlot].Label;
                if (_selectionTruncated) tip = "仅处理开头 · " + tip;
                target = _actionRects[_hoverSlot];
            }

            if (!string.IsNullOrEmpty(tip) && !target.IsEmpty)
            {
                var slot = new Rectangle(Left + target.X, Top + _pillRect.Top, target.Width, _pillRect.Height);
                _miniTip.ShowTip(tip, slot, _drawer.Visible ? _drawer.Bounds : Rectangle.Empty, _palette, _scale);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = -1;
            for (int i = 0; i < _actionRects.Count; i++)
            {
                if (_actionRects[i].Contains(e.Location)) { next = i; break; }
            }
            if (next == -1 && _expandRect.Contains(e.Location)) next = 100;

            if (next != _hoverSlot)
            {
                _hoverSlot = next;
                Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
                _miniTip.HideTip();
                _tipTimer.Stop();
                if (next >= 0)
                {
                    _warmPending = _onWarmRoute != null && HoverAction.Length > 0;
                    _tipTimer.Interval = _warmPending ? WarmDelay : TipDelay;
                    _tipTimer.Start();
                }
                RenderLayered();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _tipTimer.Stop();
            _miniTip.HideTip();
            if (_hoverSlot != -1)
            {
                _hoverSlot = -1;
                Cursor = Cursors.Default;
                RenderLayered();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            _tipTimer.Stop();
            _miniTip.HideTip();

            if (_expandRect.Contains(e.Location))
            {
                _drawerOpen = !_drawerOpen;
                if (_drawerOpen)
                {
                    _onRequestFreshModels();
                    _drawer.ShowAttachedTo(GetPillScreenBounds(), _palette, _config, _catalog);
                }
                else
                {
                    _drawer.Hide();
                }
                RenderLayered();
                return;
            }

            for (int i = 0; i < _actionRects.Count && i < _config.Actions.Count; i++)
            {
                if (_actionRects[i].Contains(e.Location))
                {
                    string actionId = _config.Actions[i].Id;
                    string textCopy = _selectedText;
                    bool truncated = _selectionTruncated;
                    Point anchor = _anchorScreenPoint;
                    RunModelOverride runOverride = _drawer.BuildRunOverrideIfNeeded();
                    HideAndWipe();
                    if (!string.IsNullOrEmpty(textCopy))
                    {
                        _onActionSelected(actionId, textCopy, anchor, runOverride, truncated);
                    }
                    return;
                }
            }
        }

        public Bitmap RenderCapsuleBitmap()
        {
            var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float radius = _pillRect.Height / 2f;

                // Soft multi-layer translucent shadow around true capsule silhouette
                int[] shadowAlpha = _palette.Dark ? new[] { 22, 16, 11, 6 } : new[] { 11, 9, 5, 3 };
                for (int s = shadowAlpha.Length - 1; s >= 0; s--)
                {
                    float spread = (s + 1) * 1.4f * _scale;
                    var sr = new RectangleF(
                        _pillRect.X - spread * 0.5f,
                        _pillRect.Y + (s + 1) * 0.62f * _scale,
                        _pillRect.Width + spread,
                        _pillRect.Height + spread * 0.6f
                    );
                    using (var sp = PixelIcons.CreateRoundedRect(sr, sr.Height / 2f))
                    using (var sb = new SolidBrush(Color.FromArgb(shadowAlpha[s], 0, 0, 0)))
                    {
                        g.FillPath(sb, sp);
                    }
                }

                // Capsule fill & hairline border
                var pf = new RectangleF(_pillRect.X, _pillRect.Y, _pillRect.Width - 1, _pillRect.Height - 1);
                using (var pillPath = PixelIcons.CreateRoundedRect(pf, radius))
                using (var bgBrush = new SolidBrush(_palette.Surface))
                using (var borderPen = new Pen(_palette.Border, 1f))
                {
                    g.FillPath(bgBrush, pillPath);
                    g.DrawPath(borderPen, pillPath);
                }

                // Keep the plugin mark distinct from the clickable actions.
                int whaleSize = NativeMethods.Scale(20, _scale);
                var whaleRect = new Rectangle(
                    _pillRect.X + NativeMethods.Scale(8, _scale),
                    _pillRect.Y + (_pillRect.Height - whaleSize) / 2,
                    whaleSize,
                    whaleSize
                );
                PixelIcons.DrawWhale(g, whaleRect, _palette.Accent, _palette.AccentTrackFill);

                // Subtle vertical hairline divider after whale
                int div1X = whaleRect.Right + NativeMethods.Scale(5, _scale);
                int divPad = NativeMethods.Scale(9, _scale);
                using (var sepPen = new Pen(_palette.Separator, 1f))
                {
                    g.DrawLine(sepPen, div1X, _pillRect.Y + divPad, div1X, _pillRect.Bottom - divPad);
                }

                // Custom icons keep the same hit area as built-in actions.
                int iconSz = NativeMethods.Scale(18, _scale);
                for (int i = 0; i < _actionRects.Count && i < _config.Actions.Count; i++)
                {
                    var r = _actionRects[i];
                    bool hovered = (_hoverSlot == i);
                    if (hovered)
                    {
                        using (var hp = PixelIcons.CreateRoundedRect(r, r.Height / 2f))
                        using (var hb = new SolidBrush(_palette.AccentSoft))
                        {
                            g.FillPath(hb, hp);
                        }
                    }

                    var ir = new Rectangle(r.X + (r.Width - iconSz) / 2, r.Y + (r.Height - iconSz) / 2, iconSz, iconSz);
                    var item = _config.Actions[i];
                    Color ink = hovered ? _palette.Accent : _palette.TextSecondary;
                    if (!string.IsNullOrEmpty(item.Icon))
                    {
                        using (var brush = new SolidBrush(ink))
                        using (var font = new Font("Microsoft YaHei UI", 12f * _scale, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(item.Icon, font, brush, r, center);
                    }
                    else PixelIcons.DrawAction(g, item.Id, ir, ink);
                }

                // Right vertical hairline divider before ">"
                int div2X = _expandRect.X - NativeMethods.Scale(4, _scale);
                using (var sepPen = new Pen(_palette.Separator, 1f))
                {
                    g.DrawLine(sepPen, div2X, _pillRect.Y + divPad, div2X, _pillRect.Bottom - divPad);
                }

                // Right ">" (or downward "v" when expanded) chevron
                bool expHover = (_hoverSlot == 100);
                if (_drawerOpen || expHover)
                {
                    using (var hp = PixelIcons.CreateRoundedRect(_expandRect, _expandRect.Height / 2f))
                    using (var hb = new SolidBrush(_drawerOpen ? _palette.ActivePillBg : _palette.HoverBg))
                    {
                        g.FillPath(hb, hp);
                    }
                }
                int chevSz = NativeMethods.Scale(15, _scale);
                var chevRect = new Rectangle(
                    _expandRect.X + (_expandRect.Width - chevSz) / 2,
                    _expandRect.Y + (_expandRect.Height - chevSz) / 2,
                    chevSz,
                    chevSz
                );
                Color chevColor = _drawerOpen ? _palette.ActivePillFg : (expHover ? _palette.PixelInk : _palette.PixelMuted);
                if (_drawerOpen) PixelIcons.DrawChevronDown16(g, chevRect, chevColor);
                else PixelIcons.DrawChevronRight(g, chevRect, chevColor);

                // Subtle pixel indicator dot if a one-time override is staged while drawer is collapsed
                if (!_drawerOpen && _drawer.HasPendingOneTimeOverride)
                {
                    int dotSz = Math.Max(3, NativeMethods.Scale(4, _scale));
                    using (var br = new SolidBrush(_palette.PixelInk))
                    {
                        g.FillRectangle(br, _expandRect.Right - dotSz - 2, _expandRect.Y + 3, dotSz, dotSz);
                    }
                }
            }
            return bmp;
        }

        private void InvalidateFadeCache()
        {
            if (_fadeBitmap != null)
            {
                try { _fadeBitmap.Dispose(); } catch { }
                _fadeBitmap = null;
            }
        }

        private void PresentFadeFrame()
        {
            if (!IsHandleCreated || !Visible) { InvalidateFadeCache(); return; }
            if (_fadeBitmap == null) _fadeBitmap = RenderCapsuleBitmap();
            NativeMethods.PresentLayeredBitmap(Handle, _fadeBitmap, Location, _currentAlpha);
            if (!_fadeTimer.Enabled) InvalidateFadeCache();
        }

        private void RenderLayered()
        {
            InvalidateFadeCache();
            if (!IsHandleCreated || !Visible) return;
            _fadeBitmap = RenderCapsuleBitmap();
            NativeMethods.PresentLayeredBitmap(Handle, _fadeBitmap, Location, _currentAlpha);
            if (!_fadeTimer.Enabled) InvalidateFadeCache();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _fadeTimer.Stop(); _fadeTimer.Dispose(); } catch { }
                try { _tipTimer.Stop(); _tipTimer.Dispose(); } catch { }
                InvalidateFadeCache();
                try { _miniTip.Dispose(); } catch { }
                try { _drawer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
