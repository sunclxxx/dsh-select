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
    /// <summary>
    /// Minimalist ephemeral result window:
    /// - Beautified tight typography + silky fade-in & streaming text reveal motion
    /// - Bottom-left: dsh-lite black pixel-art DeepSeek whale
    /// - Bottom-right: exact 3 black pixel-art buttons (Copy, Refresh, Pin)
    /// - Unpinned: clicking outside or Esc closes and immediately wipes memory
    /// </summary>
    internal sealed partial class ResultWindowForm : Form
    {
        private readonly Action<ResultWindowForm> _onRefreshRequested;
        private readonly Action<ResultWindowForm> _onClosedAndWiped;
        private readonly MiniTooltipForm _miniTip;

        private HelperConfig _config;
        private ThemePalette _palette;
        private float _scale = 1f;

        private readonly DoubleBufferedPanel _contentHost;
        private readonly ModernRichTextBox _rtb;
        private readonly DoubleBufferedPanel _footerPanel;
        private readonly System.Windows.Forms.Timer _animTimer;
        private readonly System.Windows.Forms.Timer _copyFeedbackTimer;

        private string _actionId;
        private string _sourceText;
        private string _requestId;
        private RunModelOverride _runOverride;
        private StringBuilder _fullBuffer = new StringBuilder();

        // Smooth animation state
        private int _revealedLength;
        private int _fadeSettleTicks;
        private int _shimmerTick;
        private float _fadeInProgress;
        private int _pulsePhase;
        private int _targetAutoHeight;
        private long _lastRtfRenderTick;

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
            _miniTip = new MiniTooltipForm(_palette);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Opacity = 0.0;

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

            // Snappy 60fps animation timer (entrance + shimmer + near-realtime ink fade-in + height easing)
            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += AnimTimer_Tick;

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
            if (m.Msg == NativeMethods.WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == NativeMethods.WM_NCHITTEST)
            {
                long lp = m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                int ht = HitTestResizeEdgeScreen(new Point(x, y));
                if (ht != NativeMethods.HTCLIENT)
                {
                    m.Result = new IntPtr(ht);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnResizeBegin(EventArgs e)
        {
            base.OnResizeBegin(e);
            _inSizeMove = true;
            _sizeBeforeSizeMove = Size;
            _miniTip.HideTip();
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
            else if (!_userResized && _hasTextDelta && Math.Abs(_targetAutoHeight - Height) > 1 && !_animTimer.Enabled)
            {
                _animTimer.Start();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_wiped && !_userResized && _hasTextDelta)
            {
                ComputeTargetAutoHeight(false);
                if (Math.Abs(_targetAutoHeight - Height) > 1 && !_animTimer.Enabled)
                {
                    _animTimer.Start();
                }
            }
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

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // Only hide hover tooltip on passive deactivation.
            // Unpinned dismissal is driven strictly by real outside mouse clicks (WH_MOUSE_LL) or Esc key,
            // so hovering tooltips or passive OS focus events can NEVER accidentally close the window.
            _miniTip.HideTip();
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
                _miniTip.HideTip();
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, new IntPtr(NativeMethods.HTCAPTION), IntPtr.Zero);
            }
        }

        private void UpdateSizeLimitsForCurrentScreen()
        {
            Point center = new Point(Left + Math.Max(1, Width) / 2, Top + Math.Max(1, Height) / 2);
            var area = Screen.FromPoint(center).WorkingArea;
            int minW = NativeMethods.Scale(398, _scale);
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
                NativeMethods.Scale(14, _scale),
                NativeMethods.Scale(11, _scale),
                NativeMethods.Scale(10, _scale),
                NativeMethods.Scale(6, _scale)
            );
            _footerPanel.BackColor = _palette.Surface;
            _footerPanel.Height = NativeMethods.Scale(37, _scale);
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
            if (_isError) RenderErrorText();
            else if (_isStreaming && !_hasTextDelta) RenderShimmerNow();
            else RenderTextSnapshot(_fullBuffer != null ? _fullBuffer.ToString(0, Math.Min(_revealedLength, _fullBuffer.Length)) : "", 0, true);
            _footerPanel.Invalidate();
            Invalidate();
        }

        private void PositionInitial(Point anchorScreenPt)
        {
            int initW = NativeMethods.Scale(448, _scale);
            int initH = NativeMethods.Scale(166, _scale);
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
            _fadeInProgress = 0.08f;
            Opacity = 0.08;
            Show();
            NativeMethods.ApplyWindowChrome(Handle, _palette);
            try { NativeMethods.SetForegroundWindow(Handle); } catch { }
            Activate();
            _animTimer.Start();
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
            _requestId = newRequestId;
            if (_fullBuffer == null) _fullBuffer = new StringBuilder();
            _fullBuffer.Length = 0;
            _revealedLength = 0;
            _fadeSettleTicks = 0;
            _shimmerTick = 0;
            _pulsePhase = 0;
            bool hadContentBefore = _hasTextDelta;
            _hasTextDelta = false;
            _hasReasoningDelta = false;
            _allowAutoShrinkOnce = hadContentBefore && !_userResized;
            _isStreaming = true;
            _stopped = false;
            _status = "";
            UpdateCommands();
            _isError = false;
            _errorMessage = null;
            RenderShimmerNow();
            _footerPanel.Invalidate();
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        public void AppendReasoning()
        {
            if (_wiped || !_isStreaming) return;
            if (!_hasReasoningDelta && !_hasTextDelta)
            {
                _hasReasoningDelta = true;
                RenderShimmerNow();
            }
        }

        public void AppendDelta(string text)
        {
            if (_wiped || !_isStreaming || string.IsNullOrEmpty(text)) return;
            bool isFirst = !_hasTextDelta;
            _hasTextDelta = true;
            _fullBuffer.Append(text);
            if (isFirst)
            {
                // Paint the very first token immediately with zero timer delay to minimize perceived TTFT
                _revealedLength = _fullBuffer.Length;
                _fadeSettleTicks = 2;
                RenderTextSnapshot(_fullBuffer.ToString(), 6, false);
                _lastRtfRenderTick = Environment.TickCount;
            }
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        public void MarkDone()
        {
            if (_wiped) return;
            _isStreaming = false;
            UpdateCommands();
            if (!_hasTextDelta)
            {
                RenderTextSnapshot("", 0, true);
            }
            else if (_revealedLength < _fullBuffer.Length)
            {
                _revealedLength = _fullBuffer.Length;
                _fadeSettleTicks = 1;
                RenderTextSnapshot(_fullBuffer.ToString(), 4, true);
                _lastRtfRenderTick = Environment.TickCount;
            }
            if (!_userResized && _hasTextDelta)
            {
                ComputeTargetAutoHeight(_allowAutoShrinkOnce);
                _allowAutoShrinkOnce = false;
            }
            _footerPanel.Invalidate();
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        public void MarkError(string message)
        {
            if (_wiped) return;
            _isStreaming = false;
            if (_stopped) return;
            _isError = true;
            UpdateCommands();
            _errorMessage = string.IsNullOrWhiteSpace(message) ? "生成失败，请检查 DSH 模型配置" : message.Trim();
            RenderErrorText();
            _footerPanel.Invalidate();
        }

        private void RenderErrorText()
        {
            if (!_hasTextDelta)
            {
                RenderTextSnapshot(_errorMessage, 0, true);
                return;
            }
            string rtf = MarkdownRtfConverter.Convert(_fullBuffer.ToString(), _palette, _config.FontSize, false, 0, _errorMessage);
            ApplyRtfSmooth(rtf, !_userResized);
        }

        private void AnimTimer_Tick(object sender, EventArgs e)
        {
            if (_wiped) { _animTimer.Stop(); return; }
            bool needsMoreFrames = false;

            // 1. Cubic ease-out window entrance fade-in
            if (_fadeInProgress < 1f)
            {
                _fadeInProgress = Math.Min(1f, _fadeInProgress + 0.22f);
                float inv = 1f - _fadeInProgress;
                Opacity = 1.0 - inv * inv * inv;
                needsMoreFrames = true;
            }

            // 2. Smooth monochrome pixel whale pulse while streaming
            if (_isStreaming)
            {
                _pulsePhase = (_pulsePhase + 1) % 28;
                if (_pulsePhase % 2 == 0)
                {
                    _footerPanel.Invalidate(new Rectangle(0, 0, NativeMethods.Scale(44, _scale), _footerPanel.Height));
                }
                needsMoreFrames = true;
            }

            // 3. Text reveal & shimmer animation
            if (_isError)
            {
                // Error already rendered crisply
            }
            else if (!_hasTextDelta)
            {
                if (_isStreaming)
                {
                    _shimmerTick++;
                    if (_shimmerTick % 2 == 0)
                    {
                        RenderShimmerNow();
                    }
                    needsMoreFrames = true;
                }
            }
            else
            {
                int total = _fullBuffer.Length;
                if (_revealedLength < total)
                {
                    int backlog = total - _revealedLength;
                    long sincePaint = unchecked(Environment.TickCount - _lastRtfRenderTick);
                    // On long outputs (>600 chars), coalesce tiny mid-stream RTF rebuilds so RICHEDIT50W stays silky-fast
                    if (_isStreaming && total > 600 && backlog < 16 && sincePaint < 36)
                    {
                        needsMoreFrames = true;
                    }
                    else
                    {
                        // Near-instant streaming reveal with soft trailing ink fade-in (zero artificial typewriter drag)
                        int step = backlog <= 32 ? backlog : Math.Max(24, (int)Math.Ceiling(backlog * 0.72));
                        int nextLen = Math.Min(total, _revealedLength + step);
                        if (nextLen < total && char.IsHighSurrogate(_fullBuffer[nextLen - 1]))
                        {
                            nextLen++;
                        }
                        _revealedLength = nextLen;
                        _fadeSettleTicks = 2;
                        RenderTextSnapshot(_fullBuffer.ToString(0, _revealedLength), 6, false);
                        _lastRtfRenderTick = Environment.TickCount;
                        needsMoreFrames = true;
                    }
                }
                else if (_fadeSettleTicks > 0)
                {
                    _fadeSettleTicks--;
                    int fadeChars = _fadeSettleTicks * 3;
                    RenderTextSnapshot(_fullBuffer.ToString(0, _revealedLength), fadeChars, _fadeSettleTicks == 0);
                    _lastRtfRenderTick = Environment.TickCount;
                    needsMoreFrames = true;
                }
            }

            // 4. Smooth eased height growth (and single settle shrink after refresh if response is shorter)
            if (!_userResized && !_inSizeMove && Math.Abs(_targetAutoHeight - Height) > 1)
            {
                int diff = _targetAutoHeight - Height;
                int step = Math.Abs(diff) <= 3 ? Math.Abs(diff) : Math.Max(3, (int)Math.Ceiling(Math.Abs(diff) * 0.38));
                int nextH = diff > 0 ? Math.Min(_targetAutoHeight, Height + step) : Math.Max(_targetAutoHeight, Height - step);
                if (ApplyClampedHeight(nextH) && Math.Abs(_targetAutoHeight - Height) > 1)
                {
                    needsMoreFrames = true;
                }
            }

            if (!needsMoreFrames)
            {
                _animTimer.Stop();
            }
        }

        private void RenderShimmerNow()
        {
            if (_wiped || !_rtb.IsHandleCreated) return;
            string status = _hasReasoningDelta ? "思考中…" : "生成中…";
            string rtf = MarkdownRtfConverter.ConvertShimmerStatus(status, _palette, _config.FontSize, _shimmerTick / 2);
            ApplyRtfSmooth(rtf, false);
        }

        private void RenderTextSnapshot(string visibleText, int trailingFadeChars, bool force)
        {
            if (_wiped || !_rtb.IsHandleCreated) return;
            if (!force && _rtb.SelectionLength > 0) return;

            string rtf = MarkdownRtfConverter.Convert(visibleText, _palette, _config.FontSize, _isError, trailingFadeChars);
            ApplyRtfSmooth(rtf, !_userResized);
        }

        private void ApplyRtfSmooth(string rtf, bool measureHeight)
        {
            var prevScroll = _rtb.GetScrollPosPoint();
            int prevSelStart = _rtb.SelectionStart;
            int prevSelLen = _rtb.SelectionLength;

            _rtb.SetRedraw(false);
            try
            {
                _rtb.Rtf = rtf;
                if (prevSelLen > 0 && prevSelStart + prevSelLen <= _rtb.TextLength)
                {
                    _rtb.Select(prevSelStart, prevSelLen);
                }
                else
                {
                    _rtb.Select(0, 0);
                }
                _rtb.SetScrollPosPoint(prevScroll);
            }
            catch { }
            finally
            {
                _rtb.SetRedraw(true);
            }

            if (measureHeight && (_hasTextDelta || _isError))
            {
                ComputeTargetAutoHeight(false);
            }
        }

        private void ComputeTargetAutoHeight(bool allowShrink)
        {
            try
            {
                int fallbackW = Math.Max(80, Width - Padding.Horizontal - _contentHost.Padding.Horizontal);
                int lineExtra = NativeMethods.Scale(_config.FontSize + 10, _scale);
                int desiredContentH = _rtb.MeasureContentHeightPx(fallbackW, lineExtra);
                if (desiredContentH <= 0) return;

                int desiredTotalH = desiredContentH + Padding.Vertical + _contentHost.Padding.Vertical + _footerPanel.Height + _commandBar.Height + ComposerHeight + NativeMethods.Scale(8, _scale);
                Point center = new Point(Left + Math.Max(1, Width) / 2, Top + Math.Max(1, Height) / 2);
                var area = Screen.FromPoint(center).WorkingArea;

                int minH = NativeMethods.Scale(146, _scale) + ComposerHeight;
                int maxAutoH = Math.Min(NativeMethods.Scale(520, _scale), Math.Max(minH, (int)(area.Height * 0.68)));
                int clampedH = Math.Max(minH, Math.Min(maxAutoH, desiredTotalH));
                if (allowShrink || clampedH > _targetAutoHeight)
                {
                    _targetAutoHeight = clampedH;
                }
            }
            catch { }
        }

        private bool ApplyClampedHeight(int nextH)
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
            int prevH = Height;
            SetBounds(Left, nextY, Width, nextH);
            if (Height == prevH)
            {
                _targetAutoHeight = Height;
                return false;
            }
            return true;
        }

        private void UpdateFooterButtonRects()
        {
            int btnSize = NativeMethods.Scale(24, _scale);
            int gap = NativeMethods.Scale(5, _scale);
            int rightPad = NativeMethods.Scale(12, _scale);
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

                if (idx >= 0)
                {
                    Rectangle r = idx == 0 ? _copyRect : (idx == 1 ? _refreshRect : _pinRect);
                    string tip = idx == 0 ? (_copiedFeedback ? "已复制" : "复制") : (idx == 1 ? "重新生成这一轮" : (_isPinned ? "取消固定" : "固定"));
                    Point anchor = _footerPanel.PointToScreen(new Point(r.X + r.Width / 2, r.Bottom + NativeMethods.Scale(4, _scale)));
                    _miniTip.ShowTip(tip, anchor, _palette);
                }
                else
                {
                    _miniTip.HideTip();
                }
            }
        }

        private void FooterPanel_MouseLeave(object sender, EventArgs e)
        {
            _miniTip.HideTip();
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
            _miniTip.HideTip();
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

            // Bottom-left: exact 1:1 dsh-lite black pixel-art DeepSeek whale ONLY (monochrome breathing while streaming)
            int whaleSize = NativeMethods.Scale(20, _scale);
            var whaleRect = new Rectangle(
                NativeMethods.Scale(12, _scale),
                (_footerPanel.Height - whaleSize) / 2,
                whaleSize,
                whaleSize
            );
            Color primary = _palette.PixelInk;
            Color mid = _palette.PixelMid;
            if (_isStreaming)
            {
                float wave = (float)(0.5 - 0.5 * Math.Cos(_pulsePhase * Math.PI * 2.0 / 28.0));
                float t = 1.0f - wave * 0.55f;
                primary = ThemePalette.Blend(_palette.Surface, _palette.PixelInk, t);
                mid = ThemePalette.Blend(_palette.Surface, _palette.PixelMid, t);
            }
            PixelIcons.DrawWhale(g, whaleRect, primary, mid);
            if (SelectionTruncated || !string.IsNullOrEmpty(_status))
            {
                int left = whaleRect.Right + NativeMethods.Scale(6, _scale);
                var label = new Rectangle(left, 0, Math.Max(0, _copyRect.Left - left), _footerPanel.Height);
                TextRenderer.DrawText(g, (SelectionTruncated ? "仅选区开头  " : "") + _status, _commandsFont, label, _palette.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            // Bottom-right: exact 1:1 16x16 monochrome black pixel-art icons (Copy, Refresh, Pin)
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
            {
                Color pillBg = active
                    ? (_palette.Dark ? Color.FromArgb(52, 52, 62) : Color.FromArgb(232, 234, 240))
                    : _palette.HoverBg;
                using (var gp = PixelIcons.CreateRoundedRect(rect, 6f * _scale))
                using (var br = new SolidBrush(pillBg))
                {
                    g.FillPath(br, gp);
                    if (active)
                    {
                        using (var pen = new Pen(_palette.Border, 1f))
                        {
                            g.DrawPath(pen, gp);
                        }
                    }
                }
            }

            Color fg = active
                ? _palette.PixelInk
                : (hovered ? _palette.PixelInk : _palette.PixelMuted);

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
            _revealedLength = _fullBuffer.Length;
            _fadeInProgress = 1f;
            Opacity = 1.0;
            RenderTextSnapshot(markdown, 0, true);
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
                    try { _animTimer.Stop(); _animTimer.Dispose(); } catch { }
                    try { _copyFeedbackTimer.Stop(); _copyFeedbackTimer.Dispose(); } catch { }
                    try { _miniTip.HideTip(); _miniTip.Dispose(); } catch { }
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

            try { _animTimer.Stop(); _animTimer.Dispose(); } catch { }
            try { _copyFeedbackTimer.Stop(); _copyFeedbackTimer.Dispose(); } catch { }
            try { _miniTip.HideTip(); _miniTip.Dispose(); } catch { }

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
