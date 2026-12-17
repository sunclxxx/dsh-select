using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DshSelect
{
    // Stream updates in batches. A waiting window has no repaint timer.
    internal sealed partial class ResultWindowForm : Form
    {
        private readonly Action<ResultWindowForm> _onRefreshRequested;
        private readonly Action<ResultWindowForm> _onClosedAndWiped;

        private HelperConfig _config;
        private ThemePalette _palette;
        private float _scale = 1f;

        private readonly DoubleBufferedPanel _contentHost;
        private readonly ModernRichTextBox _rtb;
        private readonly DoubleBufferedPanel _footerPanel;
        private readonly System.Windows.Forms.Timer _renderTimer;
        private readonly System.Windows.Forms.Timer _copyFeedbackTimer;

        private string _actionId;
        private string _sourceText;
        private string _requestId;
        private RunModelOverride _runOverride;
        private StringBuilder _fullBuffer = new StringBuilder();

        private int _renderedLength;
        private int _lastTextTick;
        internal long RequestStart { get; set; }
        private long _firstPaintMs = -1;
        private int _targetAutoHeight;

        private bool _hasTextDelta;
        private bool _hasReasoningDelta;
        private bool _isStreaming;
        private bool _isError;
        private string _errorMessage;
        private bool _userResized;
        private bool _inSizeMove;
        private bool _allowAutoShrinkOnce;
        private Size _sizeBeforeSizeMove;
        private bool _isPinned;
        private bool _copiedFeedback;
        private bool _wiped;
        private bool _disposed;
        private bool _closedNotified;
        private long _shownAtTick;

        private Rectangle _copyRect;
        private Rectangle _refreshRect;
        private Rectangle _pinRect;
        private int _hoveredFooterBtn = -1; // 0=copy, 1=refresh, 2=pin

        public string RequestId { get { return _requestId; } }
        public string ActionId { get { return _actionId; } }
        public string SourceText { get { return _sourceText; } }
        public bool SelectionTruncated { get; set; }
        public RunModelOverride RunOverride { get { return _runOverride; } }
        public bool IsPinned { get { return _isPinned; } }
        public bool IsWiped { get { return _wiped; } }

        public ResultWindowForm(
            HelperConfig config,
            string actionId,
            string sourceText,
            string requestId,
            RunModelOverride runOverride,
            Point anchorScreenPt,
            Action<ResultWindowForm> onRefreshRequested,
            Action<ResultWindowForm> onClosedAndWiped)
        {
            _config = config;
            _actionId = actionId;
            _sourceText = sourceText;
            _requestId = requestId;
            _runOverride = runOverride;
            _onRefreshRequested = onRefreshRequested;
            _onClosedAndWiped = onClosedAndWiped;
            _palette = new ThemePalette(config.ResolveDarkMode());

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;

            Func<Point, bool> isResizeEdge = screenPt => HitTestResizeEdgeScreen(screenPt) != NativeMethods.HTCLIENT;

            _contentHost = new DoubleBufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = _palette.Surface,
                ShouldPassThroughHitTest = isResizeEdge
            };

            _rtb = new ModernRichTextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                DetectUrls = false,
                WordWrap = true,
                HideSelection = false,
                TabStop = false,
                ShortcutsEnabled = true,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                BackColor = _palette.Surface,
                ForeColor = _palette.TextPrimary,
                ShouldPassThroughHitTest = isResizeEdge
            };
            _rtb.OnEphemeralCopyCompleted = TriggerCopiedFeedback;

            _footerPanel = new DoubleBufferedPanel
            {
                Dock = DockStyle.Bottom,
                BackColor = _palette.Surface,
                ShouldPassThroughHitTest = isResizeEdge
            };
            _footerPanel.Paint += FooterPanel_Paint;
            _footerPanel.MouseMove += FooterPanel_MouseMove;
            _footerPanel.MouseLeave += FooterPanel_MouseLeave;
            _footerPanel.MouseDown += FooterPanel_MouseDown;

            _contentHost.MouseDown += DragSurface_MouseDown;
            _contentHost.Controls.Add(_rtb);

            Controls.Add(_contentHost);
            Controls.Add(_footerPanel);
            InitConversation();

            _renderTimer = new System.Windows.Forms.Timer { Interval = 65 };
            _renderTimer.Tick += (sender, e) =>
            {
                _renderTimer.Stop();
                if (!_wiped && _isStreaming && _renderedLength < _fullBuffer.Length)
                    FlushText(false);
            };
            _rtb.SelectionChanged += (sender, e) =>
            {
                if (!_wiped && _isStreaming && !_rendering && _rtb.SelectionLength == 0 &&
                    _renderedLength < _fullBuffer.Length) QueueText();
            };

            _copyFeedbackTimer = new System.Windows.Forms.Timer { Interval = 1200 };
            _copyFeedbackTimer.Tick += (s, e) =>
            {
                _copyFeedbackTimer.Stop();
                _copiedFeedback = false;
                _footerPanel.Invalidate();
            };

            CreateHandle();
            ApplyScaleAndTheme();
            PositionInitial(anchorScreenPt);
            BeginStreamingState(requestId);
        }

        private sealed class DoubleBufferedPanel : Panel
        {
            public Func<Point, bool> ShouldPassThroughHitTest;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    // Buffer the native RichEdit child together with its host.
                    if (Dock == DockStyle.Fill) cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
                    return cp;
                }
            }

            public DoubleBufferedPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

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
                base.WndProc(ref m);
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_THICKFRAME enables authentic OS 8-direction border resizing while WM_NCCALCSIZE removes thick system chrome
                cp.Style |= NativeMethods.WS_THICKFRAME;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                cp.ClassStyle |= NativeMethods.CS_DROPSHADOW;
                return cp;
            }
        }

        public int HitTestResizeEdgeScreen(Point screenPt)
        {
            Point pt = PointToClient(screenPt);
            if (pt.X < 0 || pt.Y < 0 || pt.X >= Width || pt.Y >= Height) return NativeMethods.HTCLIENT;

            // Keep footer action buttons 100% unobstructed
            if (_footerPanel != null && !_footerPanel.IsDisposed)
            {
                Point fpt = _footerPanel.PointToClient(screenPt);
                if (_footerPanel.ClientRectangle.Contains(fpt) && HitTestFooterButton(fpt) >= 0)
                {
                    return NativeMethods.HTCLIENT;
                }
            }

            int edge = NativeMethods.Scale(7, _scale);
            int bottomEdge = NativeMethods.Scale(6, _scale);
            int corner = NativeMethods.Scale(12, _scale);

            bool left = pt.X < edge;
            bool right = pt.X >= Width - edge;
            bool top = pt.Y < edge;
            bool bottom = pt.Y >= Height - bottomEdge;

            if (pt.X < corner && pt.Y < corner && (left || top)) return NativeMethods.HTTOPLEFT;
            if (pt.X >= Width - corner && pt.Y < corner && (right || top)) return NativeMethods.HTTOPRIGHT;
            if (pt.X < corner && pt.Y >= Height - corner && (left || bottom)) return NativeMethods.HTBOTTOMLEFT;
            if (pt.X >= Width - corner && pt.Y >= Height - corner && (right || bottom)) return NativeMethods.HTBOTTOMRIGHT;
            if (left) return NativeMethods.HTLEFT;
            if (right) return NativeMethods.HTRIGHT;
            if (top) return NativeMethods.HTTOP;
            if (bottom) return NativeMethods.HTBOTTOM;
            return NativeMethods.HTCLIENT;
        }

        protected override void WndProc(ref Message m)
        {
            // WS_THICKFRAME is needed for native resizing. The whole window is
            // client space, including the first row of conversation controls.
            // Do not let activation redraw the default frame on top of them.
            if (m.Msg == NativeMethods.WM_NCCALCSIZE || m.Msg == NativeMethods.WM_NCPAINT)
            {
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == NativeMethods.WM_NCACTIVATE)
            {
                m.Result = new IntPtr(1);
                return;
            }
            if (m.Msg == NativeMethods.WM_NCHITTEST)
            {
                long lp = m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                int ht = HitTestResizeEdgeScreen(new Point(x, y));
                m.Result = new IntPtr(ht);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResizeBegin(EventArgs e)
        {
            base.OnResizeBegin(e);
            _inSizeMove = true;
            _sizeBeforeSizeMove = Size;
            UpdateSizeLimitsForCurrentScreen();
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            _inSizeMove = false;
            // Moving (dragging) a window also raises OnResizeEnd; only lock out auto-height if Size actually changed
            if (Size != _sizeBeforeSizeMove)
            {
                _userResized = true;
            }
            else ApplyAutoHeight();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!_wiped && !_rtb.IsHandleCreated) GC.KeepAlive(_rtb.Handle);
            if (!_wiped && _rtb.TextLength == 0) RenderCurrent();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateFooterButtonRects();
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                CloseAndWipe();
                return;
            }
            // Ctrl+C copies selection or full result ephemerally (skipping Win+V / Cloud Clipboard)
            if (_question.Focused) return;
            if (e.Control && e.KeyCode == Keys.C)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (_rtb.SelectionLength > 0)
                {
                    string sel = _rtb.SelectedText;
                    if (!string.IsNullOrEmpty(sel) && ClipboardHelper.SetEphemeralText(Handle, sel))
                    {
                        TriggerCopiedFeedback();
                    }
                }
                else
                {
                    CopyFullResultEphemerally();
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(_palette.Border, 1f))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }

        private void DragSurface_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, new IntPtr(NativeMethods.HTCAPTION), IntPtr.Zero);
            }
        }

        private void UpdateSizeLimitsForCurrentScreen()
        {
            Point center = new Point(Left + Math.Max(1, Width) / 2, Top + Math.Max(1, Height) / 2);
            var area = Screen.FromPoint(center).WorkingArea;
            int minW = NativeMethods.Scale(384, _scale);
            int minH = NativeMethods.Scale(142, _scale) + ComposerHeight;
            int maxW = Math.Max(NativeMethods.Scale(820, _scale), area.Width - 24);
            int maxH = Math.Max(NativeMethods.Scale(700, _scale), area.Height - 24);
            MinimumSize = new Size(minW, minH);
            MaximumSize = new Size(maxW, maxH);
        }

        private void ApplyScaleAndTheme()
        {
            _scale = NativeMethods.GetDpiScale(Handle);
            _palette = new ThemePalette(_config.ResolveDarkMode());

            BackColor = _palette.Surface;
            Padding = new Padding(1);
            _contentHost.BackColor = _palette.Surface;
            _contentHost.Padding = new Padding(
                NativeMethods.Scale(12, _scale),
                NativeMethods.Scale(9, _scale),
                NativeMethods.Scale(10, _scale),
                NativeMethods.Scale(6, _scale)
            );
            _footerPanel.BackColor = _palette.Surface;
            _footerPanel.Height = NativeMethods.Scale(36, _scale);
            _rtb.ApplyTheme(_palette);
            StyleConversation();

            UpdateSizeLimitsForCurrentScreen();

            NativeMethods.ApplyWindowChrome(Handle, _palette);
            UpdateFooterButtonRects();
        }

        public void RefreshTheme(HelperConfig config)
        {
            if (_wiped) return;
            _config = config;
            ApplyScaleAndTheme();
            RenderCurrent();
            _footerPanel.Invalidate();
            Invalidate();
        }

        private void PositionInitial(Point anchorScreenPt)
        {
            int initW = NativeMethods.Scale(438, _scale);
            int initH = NativeMethods.Scale(174, _scale);
            Size = new Size(initW, initH);
            _targetAutoHeight = initH;

            var area = Screen.FromPoint(anchorScreenPt).WorkingArea;
            int x = anchorScreenPt.X;
            int y = anchorScreenPt.Y;

            if (x + initW > area.Right - 10) x = area.Right - initW - 10;
            if (x < area.Left + 10) x = area.Left + 10;
            if (y + initH > area.Bottom - 10) y = area.Bottom - initH - 10;
            if (y < area.Top + 10) y = area.Top + 10;

            Location = new Point(x, y);
        }

        public void ShowWindow()
        {
            _shownAtTick = Environment.TickCount;
            Show();
            NativeMethods.ApplyWindowChrome(Handle, _palette);
            try { NativeMethods.SetForegroundWindow(Handle); } catch { }
            Activate();
        }

        public bool ContainsScreenPoint(Point pt)
        {
            return !_wiped && (Interacting || (Visible && IsHandleCreated && NativeMethods.WindowContainsScreenPoint(Handle, pt)));
        }

        public bool IsPastCreationGrace()
        {
            return unchecked(Environment.TickCount - _shownAtTick) >= 180;
        }

        public void BeginStreamingState(string newRequestId)
        {
            if (_wiped) return;
            RequestStart = Stopwatch.GetTimestamp();
            _firstPaintMs = -1;
            _requestId = newRequestId;
            if (_fullBuffer == null) _fullBuffer = new StringBuilder();
            _fullBuffer.Length = 0;
            _renderTimer.Stop();
            _renderedLength = 0;
            bool hadContentBefore = _hasTextDelta;
            _hasTextDelta = false;
            _hasReasoningDelta = false;
            _allowAutoShrinkOnce = hadContentBefore && !_userResized;
            _isStreaming = true;
            _stopped = false;
            Status("");
            UpdateCommands();
            _isError = false;
            _errorMessage = null;
            RenderCurrent();
        }

        public void AppendReasoning()
        {
            if (_wiped || !_isStreaming || _hasReasoningDelta || _hasTextDelta) return;
            _hasReasoningDelta = true;
            RenderCurrent();
        }

        public void AppendDelta(string text)
        {
            if (_wiped || !_isStreaming || string.IsNullOrEmpty(text)) return;
            _fullBuffer.Append(text);
            // Preserve indentation without spending the immediate paint on a blank line.
            if (!_hasTextDelta && string.IsNullOrWhiteSpace(text)) return;
            bool first = !_hasTextDelta;
            _hasTextDelta = true;
            if (first)
            {
                FlushText(true);
                if (_send != null && _rtb.Visible && _renderedLength > 0)
                {
                    _rtb.Update();
                    _firstPaintMs = (Stopwatch.GetTimestamp() - RequestStart) * 1000 / Stopwatch.Frequency;
                    _send(new Dictionary<string, object> {
                        { "type", "firstRendered" }, { "requestId", _requestId }, { "elapsedMs", _firstPaintMs }
                    });
                }
            }
            else QueueText();
        }

        private void QueueText()
        {
            if (_renderTimer.Enabled || !_hasTextDelta || _rtb.SelectionLength > 0) return;
            int frame = _fullBuffer.Length > 4000 ? 120 : 50;
            int elapsed = unchecked(Environment.TickCount - _lastTextTick);
            _renderTimer.Interval = elapsed < 0 ? 1 : Math.Max(1, frame - elapsed);
            _renderTimer.Start();
        }

        private void FlushText(bool force)
        {
            if (!force && _rtb.SelectionLength > 0) return;
            RenderCurrent();
        }

        public void MarkDone()
        {
            if (_wiped) return;
            _renderTimer.Stop();
            _isStreaming = false;
            UpdateCommands();
            if (!_hasTextDelta || _renderedLength != _fullBuffer.Length) FlushText(true);
            else if (_allowAutoShrinkOnce && !_userResized)
            {
                ComputeTargetAutoHeight(true);
                ApplyAutoHeight();
            }
            _allowAutoShrinkOnce = false;
        }

        public void MarkError(string message)
        {
            if (_wiped || _stopped) return;
            _renderTimer.Stop();
            _isStreaming = false;
            _isError = true;
            UpdateCommands();
            _errorMessage = string.IsNullOrWhiteSpace(message) ? "生成失败，请检查 DSH 模型配置" : message.Trim();
            RenderCurrent();
        }

        private bool _rendering;

        private void RenderCurrent()
        {
            if (_wiped || !_rtb.IsHandleCreated || _rendering) return;
            string body = _fullBuffer.ToString();
            if (!_hasTextDelta)
            {
                if (_isError) body = _errorMessage;
                else if (_stopped) body = "已停止生成，可点击刷新重试。";
                else if (_isStreaming) body = _hasReasoningDelta ? "思考中…" : "生成中…";
            }
            string rtf = MarkdownRtfConverter.Convert(body, _palette, _config.FontSize,
                _isError && !_hasTextDelta, _isError && _hasTextDelta ? _errorMessage : null);
            var prevScroll = _rtb.GetScrollPosPoint();
            int prevSelStart = _rtb.SelectionStart;
            int prevSelLen = _rtb.SelectionLength;
            _rendering = true;
            _rtb.SetRedraw(false);
            try
            {
                _rtb.Rtf = rtf;
                _renderedLength = _fullBuffer.Length;
                if (_hasTextDelta) _lastTextTick = Environment.TickCount;
                if (prevSelLen > 0 && prevSelStart + prevSelLen <= _rtb.TextLength)
                    _rtb.Select(prevSelStart, prevSelLen);
                else
                    _rtb.Select(0, 0);
                _rtb.SetScrollPosPoint(prevScroll);
                if (!_userResized && (_hasTextDelta || _isError))
                {
                    ComputeTargetAutoHeight(!_isStreaming && _allowAutoShrinkOnce);
                    ApplyAutoHeight();
                }
            }
            catch (ArgumentException) { _rtb.Text = body; }
            finally
            {
                _rtb.SetRedraw(true);
                _rendering = false;
            }
        }

        private void ApplyAutoHeight()
        {
            if (_wiped || _userResized || _inSizeMove || _targetAutoHeight == 0) return;
            if (Math.Abs(_targetAutoHeight - Height) > 1) ApplyClampedHeight(_targetAutoHeight);
        }

        private void ComputeTargetAutoHeight(bool allowShrink)
        {
            try
            {
                Point center = new Point(Left + Math.Max(1, Width) / 2, Top + Math.Max(1, Height) / 2);
                var area = Screen.FromPoint(center).WorkingArea;
                int minH = NativeMethods.Scale(146, _scale) + ComposerHeight;
                int maxAutoH = Math.Min(NativeMethods.Scale(520, _scale), Math.Max(minH, (int)(area.Height * 0.68)));
                // EM_FORMATRANGE can walk thousands of characters. Once capped,
                // more text cannot change the target until a shrink is allowed.
                if (!allowShrink && _targetAutoHeight >= maxAutoH) return;
                int fallbackW = Math.Max(80, Width - Padding.Horizontal - _contentHost.Padding.Horizontal);
                int lineExtra = NativeMethods.Scale(_config.FontSize + 10, _scale);
                int desiredContentH = _rtb.MeasureContentHeightPx(fallbackW, lineExtra);
                if (desiredContentH <= 0) return;

                int desiredTotalH = desiredContentH + Padding.Vertical + _contentHost.Padding.Vertical + _footerPanel.Height + _commandBar.Height + ComposerHeight + NativeMethods.Scale(8, _scale);
                int clampedH = Math.Max(minH, Math.Min(maxAutoH, desiredTotalH));
                if (allowShrink || clampedH > _targetAutoHeight)
                {
                    _targetAutoHeight = clampedH;
                }
            }
            catch { }
        }

        private void ApplyClampedHeight(int nextH)
        {
            Point center = new Point(Left + Math.Max(1, Width) / 2, Top + Math.Max(1, Height) / 2);
            var area = Screen.FromPoint(center).WorkingArea;
            int minH = NativeMethods.Scale(142, _scale) + ComposerHeight;
            int nextY = Top;
            if (nextY + nextH > area.Bottom - 10)
            {
                nextY = Math.Max(area.Top + 10, area.Bottom - 10 - nextH);
            }
            int maxAvailable = area.Bottom - 10 - nextY;
            nextH = Math.Min(nextH, Math.Max(minH, maxAvailable));
            SetBounds(Left, nextY, Width, nextH);
            _targetAutoHeight = Height;
        }

        private void UpdateFooterButtonRects()
        {
            int btnSize = NativeMethods.Scale(26, _scale);
            int gap = NativeMethods.Scale(4, _scale);
            int rightPad = NativeMethods.Scale(8, _scale);
            int topY = (_footerPanel.Height - btnSize) / 2;

            int pinX = _footerPanel.Width - rightPad - btnSize;
            int refreshX = pinX - gap - btnSize;
            int copyX = refreshX - gap - btnSize;

            _copyRect = new Rectangle(copyX, topY, btnSize, btnSize);
            _refreshRect = new Rectangle(refreshX, topY, btnSize, btnSize);
            _pinRect = new Rectangle(pinX, topY, btnSize, btnSize);
        }

        private int HitTestFooterButton(Point pt)
        {
            if (_copyRect.Contains(pt)) return 0;
            if (_refreshRect.Contains(pt)) return 1;
            if (_pinRect.Contains(pt)) return 2;
            return -1;
        }

        private void TriggerCopiedFeedback()
        {
            if (_wiped || IsDisposed) return;
            _copiedFeedback = true;
            _copyFeedbackTimer.Stop();
            _copyFeedbackTimer.Start();
            if (_footerPanel != null && !_footerPanel.IsDisposed)
            {
                _footerPanel.Invalidate();
            }
        }

        private void CopyFullResultEphemerally()
        {
            string copyText = _hasTextDelta && _fullBuffer != null ? _fullBuffer.ToString() : "";
            if (!string.IsNullOrEmpty(copyText))
            {
                if (ClipboardHelper.SetEphemeralText(Handle, copyText))
                {
                    TriggerCopiedFeedback();
                }
            }
        }

        private void FooterPanel_MouseMove(object sender, MouseEventArgs e)
        {
            int idx = HitTestFooterButton(e.Location);
            if (idx != _hoveredFooterBtn)
            {
                _hoveredFooterBtn = idx;
                _footerPanel.Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                _footerPanel.Invalidate();
            }
        }

        private void FooterPanel_MouseLeave(object sender, EventArgs e)
        {
            if (_hoveredFooterBtn != -1)
            {
                _hoveredFooterBtn = -1;
                _footerPanel.Cursor = Cursors.Default;
                _footerPanel.Invalidate();
            }
        }

        private void FooterPanel_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTestFooterButton(e.Location);
            if (idx == 0)
            {
                CopyFullResultEphemerally();
                return;
            }
            if (idx == 1)
            {
                if (!_saveBusy) Regenerate();
                return;
            }
            if (idx == 2)
            {
                _isPinned = !_isPinned;
                _footerPanel.Invalidate();
                return;
            }

            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, new IntPtr(NativeMethods.HTCAPTION), IntPtr.Zero);
        }

        private void FooterPanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(_palette.Surface);

            // Top hairline separator
            using (var sepPen = new Pen(_palette.Separator, 1f))
            {
                g.DrawLine(sepPen, NativeMethods.Scale(12, _scale), 0, _footerPanel.Width - NativeMethods.Scale(12, _scale), 0);
            }

            int whaleSize = NativeMethods.Scale(20, _scale);
            var whaleRect = new Rectangle(
                NativeMethods.Scale(12, _scale),
                (_footerPanel.Height - whaleSize) / 2,
                whaleSize,
                whaleSize
            );
            PixelIcons.DrawWhale(g, whaleRect, _palette.Accent, _palette.AccentTrackFill);
            int left = whaleRect.Right + Px(6);
            var label = new Rectangle(left, 0, Math.Max(0, _copyRect.Left - left - Px(6)), _footerPanel.Height);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            string status = (SelectionTruncated ? "仅选区开头  " : "") + _status;
            if (status.Length > 0)
                TextRenderer.DrawText(g, status, _commandsFont, label, _palette.TextMuted, flags | TextFormatFlags.EndEllipsis);

            // Use free space beside the icons without covering or moving the status.
            if (_hoveredFooterBtn >= 0)
            {
                string action = _hoveredFooterBtn == 0 ? (_copiedFeedback ? "已复制" : "复制")
                    : _hoveredFooterBtn == 1 ? "重新生成" : _isPinned ? "取消置顶" : "置顶";
                int used = TextRenderer.MeasureText(g, status, _commandsFont, Size.Empty, flags).Width;
                int needed = TextRenderer.MeasureText(g, action, _commandsFont, Size.Empty, flags).Width;
                if (used + Px(8) + needed <= label.Width)
                    TextRenderer.DrawText(g, action, _commandsFont, label, _palette.TextSecondary, flags | TextFormatFlags.Right);
            }

            int iconSz = NativeMethods.Scale(16, _scale);
            DrawFooterButton(g, _copyRect, _hoveredFooterBtn == 0, false, (gr, box, col) =>
            {
                PixelIcons.DrawCopy(gr, box, _copiedFeedback ? _palette.SuccessFg : col, _copiedFeedback);
            }, iconSz);

            DrawFooterButton(g, _refreshRect, _hoveredFooterBtn == 1, false, (gr, box, col) =>
            {
                PixelIcons.DrawRefresh(gr, box, col);
            }, iconSz);

            DrawFooterButton(g, _pinRect, _hoveredFooterBtn == 2, _isPinned, (gr, box, col) =>
            {
                PixelIcons.DrawPin(gr, box, col, _isPinned);
            }, iconSz);
        }

        private void DrawFooterButton(
            Graphics g,
            Rectangle rect,
            bool hovered,
            bool active,
            Action<Graphics, Rectangle, Color> drawSprite,
            int iconSz)
        {
            if (active || hovered)
                PixelIcons.Box(g, rect, 8 * _scale, active ? _palette.AccentSoft : _palette.HoverBg, Color.Empty);
            Color fg = active || hovered ? _palette.Accent : _palette.TextSecondary;

            var box = new Rectangle(
                rect.X + (rect.Width - iconSz) / 2,
                rect.Y + (rect.Height - iconSz) / 2,
                iconSz,
                iconSz
            );
            drawSprite(g, box, fg);
        }

        // Helper for offline --render-preview visual audit
        public void SetPreviewState(string markdown, bool pinned)
        {
            if (_isStreaming)
            {
                AppendDelta(markdown);
                CompleteTurn(new Dictionary<string, object> { { "provider", "preview" }, { "model", "DSH" }, { "firstTextMs", 360 } });
            }
            _isStreaming = false;
            _isPinned = pinned;
            if (pinned) ShowComposer(true);
            _hasTextDelta = true;
            _fullBuffer.Length = 0;
            _fullBuffer.Append(markdown);
            RenderCurrent();
            ComputeTargetAutoHeight(true);
            if (_targetAutoHeight > Height)
            {
                Height = _targetAutoHeight;
            }
            UpdateFooterButtonRects();
            _footerPanel.Invalidate();
        }

        private void NotifyClosedAndWipedOnce()
        {
            if (_closedNotified) return;
            _closedNotified = true;
            try { _onClosedAndWiped(this); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_wiped && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                CloseAndWipe();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    _wiped = true;
                    DisposeConversation();
                    try { _renderTimer.Stop(); _renderTimer.Dispose(); } catch { }
                    try { _copyFeedbackTimer.Stop(); _copyFeedbackTimer.Dispose(); } catch { }
                    _isStreaming = false;
                    _sourceText = null;
                    _errorMessage = null;
                    _runOverride = null;
                    if (_fullBuffer != null)
                    {
                        for (int i = 0; i < _fullBuffer.Length; i++) _fullBuffer[i] = '\0';
                        _fullBuffer.Length = 0;
                        _fullBuffer = null;
                    }
                    try
                    {
                        if (_rtb != null && !_rtb.IsDisposed)
                        {
                            _rtb.ClearUndo();
                            _rtb.Text = "";
                            _rtb.Rtf = "";
                        }
                    }
                    catch { }
                    NotifyClosedAndWipedOnce();
                }
            }
            base.Dispose(disposing);
        }

        public void CloseAndWipe()
        {
            if (_wiped) return;
            _wiped = true;
            DisposeConversation();

            try { _renderTimer.Stop(); _renderTimer.Dispose(); } catch { }
            try { _copyFeedbackTimer.Stop(); _copyFeedbackTimer.Dispose(); } catch { }

            _isStreaming = false;
            _sourceText = null;
            _errorMessage = null;
            _runOverride = null;
            if (_fullBuffer != null)
            {
                for (int i = 0; i < _fullBuffer.Length; i++) _fullBuffer[i] = '\0';
                _fullBuffer.Length = 0;
                _fullBuffer = null;
            }
            try
            {
                if (_rtb != null && !_rtb.IsDisposed)
                {
                    _rtb.ClearUndo();
                    _rtb.Text = "";
                    _rtb.Rtf = "";
                }
            }
            catch { }

            NotifyClosedAndWipedOnce();
            try { Hide(); } catch { }
            try { Close(); } catch { }
            try { Dispose(); } catch { }
        }
    }
}
