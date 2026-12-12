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
    /// Expandable ">" drawer for changing model, reasoning effort, and "仅本次" (one-time vs persistent).
    /// Non-activating so selecting model/effort never breaks source highlight or dismisses the capsule.
    /// </summary>
    internal sealed class ModelQuickPanelForm : Form
    {
        private readonly Action _onChanged;
        private readonly Action<string, string, string> _onPersistModel;
        private readonly Action _onOpenSettings;
        private readonly Action<RunModelOverride> _onWarmRoute;
        private readonly MiniTooltipForm _miniTip;

        private ThemePalette _palette;
        private ModelCatalogCache _catalog;
        private float _scale = 1f;

        // Current draft selection in the drawer
        private string _selProvider = "";
        private string _selModel = "";
        private string _selEffort = "";
        private bool _onlyThisTime = true;
        private bool _hasExplicitSelection;
        private bool _modelListOpen;
        private int _listScrollOffset;

        private Rectangle _settingsBtnRect;
        private Rectangle _modelBtnRect;
        private Rectangle _listViewportRect;
        private readonly List<ListRowEntry> _listRows = new List<ListRowEntry>();
        private readonly List<SliderStopItem> _effortChips = new List<SliderStopItem>();
        private Rectangle _sliderReadoutRect;
        private Rectangle _sliderHitRect;
        private RectangleF _sliderTrackRect;
        private bool _sliderPointerDown;
        private Point _sliderDownPt;
        private bool _draggingSlider;
        private bool _sliderChangedWhileDragging;
        private Rectangle _onlyOnceRect;

        private readonly System.Windows.Forms.Timer _sliderAnimTimer;
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private float _sliderAnimX = -1f;
        private float _sliderTargetX = -1f;
        private float _sliderVelX;
        private float _sliderPressAnim;
        private long _sliderLastStamp;
        private float _fadeProgress = 1f;

        private int _hoverKind; // 0=none, 1=modelBtn, 2=listRow, 3=slider, 4=onlyOnce, 5=settingsBtn
        private int _hoverIndex = -1;
        private Rectangle _lastCapsuleRect;

        public void SetModelListOpenForPreview(bool open)
        {
            _modelListOpen = open;
            RecalcSizeAndLayout();
        }

        public void SetModelForPreview(string provider, string model)
        {
            _selProvider = provider ?? "";
            _selModel = model ?? "";
            _selEffort = "";
            _hasExplicitSelection = true;
            _sliderAnimX = -1f;
            _sliderTargetX = -1f;
            if (_sliderAnimTimer != null) _sliderAnimTimer.Stop();
            RebuildEffortChips();
            RecalcSizeAndLayout();
        }

        public void SetEffortForPreview(string effortId)
        {
            _selEffort = effortId ?? "";
            _hasExplicitSelection = true;
            _sliderAnimX = -1f;
            _sliderTargetX = -1f;
            if (_sliderAnimTimer != null) _sliderAnimTimer.Stop();
            RebuildEffortChips();
        }

        private sealed class ListRowEntry
        {
            public bool IsHeader;
            public string Label;
            public string SubLabel;
            public string BadgeLabel;
            public string Provider;
            public string ModelId;
            public bool IsFollowDefault;
        }

        public bool OnlyThisTime { get { return _onlyThisTime; } }
        public bool HasPendingOneTimeOverride { get { return _onlyThisTime && _hasExplicitSelection; } }

        public ModelQuickPanelForm(
            ThemePalette palette,
            ModelCatalogCache catalog,
            Action onChanged,
            Action<string, string, string> onPersistModel,
            Action onOpenSettings,
            Action<RunModelOverride> onWarmRoute)
        {
            _palette = palette;
            _catalog = catalog;
            _onChanged = onChanged;
            _onPersistModel = onPersistModel;
            _onOpenSettings = onOpenSettings;
            _onWarmRoute = onWarmRoute;
            _miniTip = new MiniTooltipForm(palette);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

            _sliderAnimTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _sliderAnimTimer.Tick += (s, e) =>
            {
                if (!Visible)
                {
                    _sliderAnimX = -1f;
                    _sliderTargetX = -1f;
                    _sliderVelX = 0f;
                    _sliderPressAnim = 0f;
                    _sliderLastStamp = 0;
                    _sliderAnimTimer.Stop();
                    return;
                }
                float targetPress = (_draggingSlider || _sliderPointerDown) ? 1f : 0f;
                float targetX = _draggingSlider ? -1f : _sliderTargetX;
                bool moving = ReasoningSliderPainter.StepSpring(
                    ref _sliderAnimX,
                    ref _sliderVelX,
                    targetX,
                    ref _sliderPressAnim,
                    targetPress,
                    ref _sliderLastStamp
                );
                if (!moving)
                {
                    if (!_draggingSlider)
                    {
                        _sliderAnimX = -1f;
                        _sliderTargetX = -1f;
                    }
                    _sliderVelX = 0f;
                    _sliderLastStamp = 0;
                    _sliderAnimTimer.Stop();
                }
                Invalidate();
            };

            _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _fadeTimer.Tick += (s, e) =>
            {
                if (!Visible) { _fadeTimer.Stop(); return; }
                _fadeProgress = Math.Min(1f, _fadeProgress + 0.20f);
                float inv = 1f - _fadeProgress;
                float eased = 1f - inv * inv * inv;
                if (_fadeProgress >= 1f)
                {
                    Opacity = 1.0;
                    _fadeTimer.Stop();
                }
                else
                {
                    Opacity = 0.25 + 0.75 * eased;
                }
            };
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                if (_fadeTimer != null) _fadeTimer.Stop();
                if (_sliderAnimTimer != null) _sliderAnimTimer.Stop();
                _sliderPointerDown = false;
                _draggingSlider = false;
                _sliderAnimX = -1f;
                _sliderTargetX = -1f;
                _sliderVelX = 0f;
                _sliderPressAnim = 0f;
                _sliderLastStamp = 0;
                _miniTip.HideTip();
                _hoverKind = 0;
                _hoverIndex = -1;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (_fadeTimer != null) { _fadeTimer.Stop(); _fadeTimer.Dispose(); } } catch { }
                try { if (_sliderAnimTimer != null) { _sliderAnimTimer.Stop(); _sliderAnimTimer.Dispose(); } } catch { }
                try { _miniTip.HideTip(); _miniTip.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE;
                cp.ClassStyle |= NativeMethods.CS_DROPSHADOW;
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

        public void SyncFromHost(HelperConfig config, ModelCatalogCache catalog, ThemePalette palette)
        {
            _palette = palette;
            _catalog = catalog;
            BackColor = _palette.Surface;
            if (!_hasExplicitSelection)
            {
                _selProvider = config.Provider ?? "";
                _selModel = config.Model ?? "";
                _selEffort = config.ReasoningEffort ?? "";
            }
            RebuildModelRows();
            RebuildEffortChips();
            RecalcSizeAndLayout();
            if (IsHandleCreated)
            {
                NativeMethods.ApplyWindowChrome(Handle, _palette);
                if (Visible)
                {
                    if (!_lastCapsuleRect.IsEmpty) PositionNearCapsule(_lastCapsuleRect);
                    NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, Left, Top, Width, Height, NativeMethods.SWP_NOACTIVATE);
                    Invalidate();
                }
            }
        }

        public void ResetForNewSelection(HelperConfig config)
        {
            _onlyThisTime = true;
            _hasExplicitSelection = false;
            _modelListOpen = false;
            _listScrollOffset = 0;
            _selProvider = config.Provider ?? "";
            _selModel = config.Model ?? "";
            _selEffort = config.ReasoningEffort ?? "";
            RebuildModelRows();
            RebuildEffortChips();
        }

        public RunModelOverride BuildRunOverrideIfNeeded()
        {
            if (!_onlyThisTime || !_hasExplicitSelection) return null;
            bool followDef = string.IsNullOrEmpty(_selProvider) || string.IsNullOrEmpty(_selModel);
            return new RunModelOverride
            {
                Provider = followDef ? "" : _selProvider,
                Model = followDef ? "" : _selModel,
                ReasoningEffort = _selEffort ?? "",
                FollowDshDefault = followDef,
                HasEffortOverride = true
            };
        }

        public void ShowAttachedTo(Rectangle capsulePillScreenRect, ThemePalette palette, HelperConfig config, ModelCatalogCache catalog)
        {
            _lastCapsuleRect = capsulePillScreenRect;
            _palette = palette;
            _catalog = catalog;
            BackColor = _palette.Surface;
            if (!_hasExplicitSelection)
            {
                _selProvider = config.Provider ?? "";
                _selModel = config.Model ?? "";
                _selEffort = config.ReasoningEffort ?? "";
            }

            if (!IsHandleCreated) CreateHandle();
            _scale = NativeMethods.GetDpiScale(Handle);

            RebuildModelRows();
            RebuildEffortChips();
            RecalcSizeAndLayout();

            PositionNearCapsule(capsulePillScreenRect);
            NativeMethods.ApplyWindowChrome(Handle, _palette);
            _fadeProgress = 0.1f;
            Opacity = 0.25;
            NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, Left, Top, Width, Height, NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            Visible = true;
            Invalidate();
            _fadeTimer.Start();
        }

        public void PositionNearCapsule(Rectangle capsulePillScreenRect)
        {
            var area = Screen.FromPoint(new Point(capsulePillScreenRect.Right, capsulePillScreenRect.Top)).WorkingArea;
            int gap = NativeMethods.Scale(7, _scale);

            // Prefer popping neatly below the capsule aligned to its right edge, or above if near screen bottom
            int x = capsulePillScreenRect.Right - Width;
            int y = capsulePillScreenRect.Bottom + gap;

            if (y + Height > area.Bottom - 8)
            {
                y = capsulePillScreenRect.Top - Height - gap;
            }
            if (x < area.Left + 8) x = area.Left + 8;
            if (x + Width > area.Right - 8) x = area.Right - Width - 8;
            if (y < area.Top + 8) y = area.Top + 8;

            Location = new Point(x, y);
        }

        public bool ContainsScreenPoint(Point pt)
        {
            return Visible && IsHandleCreated && NativeMethods.WindowContainsScreenPoint(Handle, pt);
        }

        public void HandleExternalWheel(int wheelDelta)
        {
            if (!Visible || !_modelListOpen) return;
            int rowH = NativeMethods.Scale(27, _scale);
            int totalH = _listRows.Count * rowH;
            int maxScroll = Math.Max(0, totalH - (_listViewportRect.Height - NativeMethods.Scale(6, _scale)));
            if (maxScroll <= 0) return;
            _listScrollOffset -= (wheelDelta > 0 ? rowH : -rowH);
            if (_listScrollOffset < 0) _listScrollOffset = 0;
            if (_listScrollOffset > maxScroll) _listScrollOffset = maxScroll;
            Invalidate();
        }

        private CatalogModelItem ResolveEffectiveCatalogModel()
        {
            string p = !string.IsNullOrEmpty(_selProvider) ? _selProvider : _catalog.DefaultProvider;
            string m = !string.IsNullOrEmpty(_selModel) ? _selModel : _catalog.DefaultModel;
            return _catalog.FindModel(p, m);
        }

        private void RebuildModelRows()
        {
            _listRows.Clear();
            string defSub = _catalog.ResolveDisplayName(_catalog.DefaultProvider, _catalog.DefaultModel);
            _listRows.Add(new ListRowEntry
            {
                IsFollowDefault = true,
                Label = "跟随 DSH 默认模型",
                SubLabel = defSub,
                Provider = "",
                ModelId = ""
            });

            string lastProvider = null;
            foreach (var m in _catalog.Models)
            {
                if (!string.Equals(m.Provider, lastProvider, StringComparison.Ordinal))
                {
                    lastProvider = m.Provider;
                    _listRows.Add(new ListRowEntry
                    {
                        IsHeader = true,
                        Label = m.ProviderName
                    });
                }
                string badge = "";
                if (EffortLabels.IsForcedHighOnly(m.Efforts)) badge = "仅高思考";
                else if (EffortLabels.CanDisableThinking(m.Efforts) && m.Efforts.Count > 0) badge = "可直出";

                _listRows.Add(new ListRowEntry
                {
                    Label = m.Name,
                    SubLabel = m.Name != m.Id ? m.Id : "",
                    BadgeLabel = badge,
                    Provider = m.Provider,
                    ModelId = m.Id
                });
            }
        }

        private void RebuildEffortChips()
        {
            _effortChips.Clear();
            var activeModel = ResolveEffectiveCatalogModel();
            if (activeModel != null && activeModel.Efforts.Count > 0)
            {
                // Deliberately exclude any "default" / empty stop — only concrete selectable efforts
                foreach (var ef in activeModel.Efforts)
                {
                    if (ef == null || EffortLabels.IsDefaultEffort(ef.Id, ef.Name)) continue;
                    _effortChips.Add(new SliderStopItem
                    {
                        Id = ef.Id,
                        Label = EffortLabels.Format(ef.Id, ef.Name)
                    });
                }
                _selEffort = EffortLabels.ResolveConcreteEffort(_selEffort, activeModel.Efforts);
            }
            else
            {
                _selEffort = "";
            }
        }

        private void NotifyWarmIfReady()
        {
            if (_onWarmRoute != null)
            {
                _onWarmRoute(BuildRunOverrideIfNeeded());
            }
        }

        private void RecalcSizeAndLayout()
        {
            _scale = NativeMethods.GetDpiScale(IsHandleCreated ? Handle : IntPtr.Zero);
            int pad = NativeMethods.Scale(13, _scale);
            int width = NativeMethods.Scale(296, _scale);
            int y = NativeMethods.Scale(10, _scale);

            // Top row: Label "模型" + top-right pixel gear settings button
            int headerH = NativeMethods.Scale(22, _scale);
            int gearBtnSz = NativeMethods.Scale(22, _scale);
            _settingsBtnRect = new Rectangle(width - pad - gearBtnSz, y, gearBtnSz, gearBtnSz);
            y += headerH + NativeMethods.Scale(4, _scale);

            // Model selector button
            int btnH = NativeMethods.Scale(30, _scale);
            _modelBtnRect = new Rectangle(pad, y, width - pad * 2, btnH);
            y += btnH + NativeMethods.Scale(6, _scale);

            // Optional inline scrollable model list
            if (_modelListOpen)
            {
                int rowH = NativeMethods.Scale(27, _scale);
                int maxVisibleRows = Math.Min(6, Math.Max(1, _listRows.Count));
                int listH = maxVisibleRows * rowH + NativeMethods.Scale(6, _scale);
                _listViewportRect = new Rectangle(pad, y, width - pad * 2, listH);
                int maxScroll = Math.Max(0, _listRows.Count * rowH - (listH - NativeMethods.Scale(6, _scale)));
                if (_listScrollOffset > maxScroll) _listScrollOffset = maxScroll;
                y += listH + NativeMethods.Scale(10, _scale);
            }
            else
            {
                _listViewportRect = Rectangle.Empty;
                y += NativeMethods.Scale(6, _scale);
            }

            // Section 2: 图3 Discrete Capsule Pill Reasoning Slider
            int readoutH = NativeMethods.Scale(ReasoningSliderPainter.ReadoutHeightDip, _scale);
            _sliderReadoutRect = new Rectangle(pad, y, width - pad * 2, readoutH);
            y += readoutH;

            if (_effortChips.Count >= 1)
            {
                y += NativeMethods.Scale(ReasoningSliderPainter.TrackGapDip, _scale);
                int trackH = NativeMethods.Scale(ReasoningSliderPainter.TrackHeightDip, _scale);
                _sliderTrackRect = new RectangleF(pad, y, width - pad * 2, trackH);
                _sliderHitRect = _effortChips.Count >= 2
                    ? new Rectangle(pad, y - NativeMethods.Scale(3, _scale), width - pad * 2, trackH + NativeMethods.Scale(6, _scale))
                    : Rectangle.Empty;
                y += trackH + NativeMethods.Scale(8, _scale);
            }
            else
            {
                _sliderHitRect = Rectangle.Empty;
                _sliderTrackRect = RectangleF.Empty;
                y += NativeMethods.Scale(6, _scale);
            }

            // Footer separator + "仅本次" checkbox row
            y += NativeMethods.Scale(6, _scale);
            int footH = NativeMethods.Scale(24, _scale);
            _onlyOnceRect = new Rectangle(pad, y, width - pad * 2, footH);
            y += footH + pad - NativeMethods.Scale(2, _scale);

            Size = new Size(width, y);
        }

        private int GetActiveEffortIndex()
        {
            for (int i = 0; i < _effortChips.Count; i++)
            {
                if (string.Equals(_selEffort ?? "", _effortChips[i].Id ?? "", StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return 0;
        }

        private int MapClientXToEffortIndex(int clientX)
        {
            return ReasoningSliderPainter.MapClientXToStop(_sliderTrackRect, _effortChips.Count, clientX);
        }

        private void ApplySliderIndex(int idx, bool persistNow, bool animateGlide)
        {
            if (idx < 0 || idx >= _effortChips.Count) return;
            int prevIdx = GetActiveEffortIndex();
            string nextId = _effortChips[idx].Id ?? "";
            if (!string.Equals(_selEffort ?? "", nextId, StringComparison.Ordinal) || !_hasExplicitSelection)
            {
                if (animateGlide && !_draggingSlider && Visible && IsHandleCreated && _effortChips.Count >= 2 && prevIdx != idx)
                {
                    if (_sliderAnimX < 0f) _sliderAnimX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortChips.Count, prevIdx);
                    _sliderTargetX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortChips.Count, idx);
                    _sliderLastStamp = Stopwatch.GetTimestamp();
                    if (!_sliderAnimTimer.Enabled) _sliderAnimTimer.Start();
                }
                else if (!_draggingSlider)
                {
                    _sliderAnimX = -1f;
                    _sliderTargetX = -1f;
                    _sliderVelX = 0f;
                    if (_sliderAnimTimer != null) _sliderAnimTimer.Stop();
                }
                _selEffort = nextId;
                _hasExplicitSelection = true;
                _sliderChangedWhileDragging = true;
                if (persistNow && !_onlyThisTime)
                {
                    _onPersistModel(_selProvider, _selModel, _selEffort);
                    _sliderChangedWhileDragging = false;
                }
                _onChanged();
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            HandleExternalWheel(e.Delta);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_sliderPointerDown)
            {
                int sIdx = MapClientXToEffortIndex(e.Location.X);
                if (!_draggingSlider)
                {
                    if (Math.Abs(e.Location.X - _sliderDownPt.X) >= NativeMethods.Scale(3, _scale) || sIdx != GetActiveEffortIndex())
                    {
                        _draggingSlider = true;
                        _sliderVelX = 0f;
                        _sliderTargetX = -1f;
                        _sliderLastStamp = Stopwatch.GetTimestamp();
                        if (!_sliderAnimTimer.Enabled) _sliderAnimTimer.Start();
                    }
                    else
                    {
                        return;
                    }
                }
                // Silky continuous magnetic drag between stops
                _sliderAnimX = ReasoningSliderPainter.ComputeMagneticDragX(_sliderTrackRect, _effortChips.Count, e.Location.X);
                _hoverKind = 3;
                _hoverIndex = sIdx;
                Cursor = Cursors.Hand;
                ApplySliderIndex(sIdx, false, false);
                Invalidate();
                return;
            }

            int nextKind = 0;
            int nextIdx = -1;

            if (_settingsBtnRect.Contains(e.Location))
            {
                nextKind = 5;
            }
            else if (_modelBtnRect.Contains(e.Location))
            {
                nextKind = 1;
            }
            else if (_modelListOpen && _listViewportRect.Contains(e.Location))
            {
                int rowH = NativeMethods.Scale(27, _scale);
                int idx = (e.Location.Y - _listViewportRect.Y - NativeMethods.Scale(3, _scale) + _listScrollOffset) / rowH;
                if (idx >= 0 && idx < _listRows.Count && !_listRows[idx].IsHeader)
                {
                    nextKind = 2;
                    nextIdx = idx;
                }
            }
            else if (_effortChips.Count > 1 && _sliderHitRect.Contains(e.Location))
            {
                nextKind = 3;
                nextIdx = MapClientXToEffortIndex(e.Location.X);
            }
            else if (_onlyOnceRect.Contains(e.Location))
            {
                nextKind = 4;
            }

            if (nextKind != _hoverKind || nextIdx != _hoverIndex)
            {
                _hoverKind = nextKind;
                _hoverIndex = nextIdx;
                Cursor = nextKind != 0 ? Cursors.Hand : Cursors.Default;
                if (nextKind == 5 && Visible && IsHandleCreated)
                {
                    Point tipAnchor = PointToScreen(new Point(
                        _settingsBtnRect.X + _settingsBtnRect.Width / 2,
                        _settingsBtnRect.Bottom + NativeMethods.Scale(4, _scale)
                    ));
                    _miniTip.ShowTip("设置", tipAnchor, _palette);
                }
                else if (nextKind == 3 && nextIdx >= 0 && nextIdx < _effortChips.Count && nextIdx != GetActiveEffortIndex() && Visible && IsHandleCreated)
                {
                    Point tipAnchor = PointToScreen(ReasoningSliderPainter.GetStopTipAnchorClient(_sliderTrackRect, _effortChips.Count, nextIdx, _scale));
                    _miniTip.ShowTip(_effortChips[nextIdx].Label, tipAnchor, _palette);
                }
                else
                {
                    _miniTip.HideTip();
                }
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_sliderPointerDown || _draggingSlider)
            {
                bool wasDragging = _draggingSlider;
                _sliderPointerDown = false;
                _draggingSlider = false;
                Capture = false;
                if (Visible && IsHandleCreated && _effortChips.Count >= 2 && (wasDragging || _sliderPressAnim > 0.02f || _sliderAnimX >= 0f))
                {
                    int finalIdx = GetActiveEffortIndex();
                    if (_sliderAnimX < 0f) _sliderAnimX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortChips.Count, finalIdx);
                    _sliderTargetX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortChips.Count, finalIdx);
                    _sliderLastStamp = Stopwatch.GetTimestamp();
                    if (!_sliderAnimTimer.Enabled) _sliderAnimTimer.Start();
                }
                if (_sliderChangedWhileDragging)
                {
                    if (!_onlyThisTime)
                    {
                        _onPersistModel(_selProvider, _selModel, _selEffort);
                    }
                    NotifyWarmIfReady();
                }
                _sliderChangedWhileDragging = false;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_sliderPointerDown || _draggingSlider) return;
            _miniTip.HideTip();
            if (_hoverKind != 0)
            {
                _hoverKind = 0;
                _hoverIndex = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _miniTip.HideTip();

            if (_settingsBtnRect.Contains(e.Location))
            {
                if (_onOpenSettings != null) _onOpenSettings();
                return;
            }

            if (_modelBtnRect.Contains(e.Location))
            {
                _modelListOpen = !_modelListOpen;
                _listScrollOffset = 0;
                RecalcSizeAndLayout();
                if (IsHandleCreated && Visible)
                {
                    if (!_lastCapsuleRect.IsEmpty) PositionNearCapsule(_lastCapsuleRect);
                    NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, Left, Top, Width, Height, NativeMethods.SWP_NOACTIVATE);
                }
                Invalidate();
                return;
            }

            if (_modelListOpen && _listViewportRect.Contains(e.Location))
            {
                int rowH = NativeMethods.Scale(27, _scale);
                int idx = (e.Location.Y - _listViewportRect.Y - NativeMethods.Scale(3, _scale) + _listScrollOffset) / rowH;
                if (idx >= 0 && idx < _listRows.Count && !_listRows[idx].IsHeader)
                {
                    var row = _listRows[idx];
                    _selProvider = row.IsFollowDefault ? "" : row.Provider;
                    _selModel = row.IsFollowDefault ? "" : row.ModelId;
                    _selEffort = "";
                    _hasExplicitSelection = true;
                    _modelListOpen = false;
                    _sliderAnimX = -1f;
                    _sliderTargetX = -1f;
                    if (_sliderAnimTimer != null) _sliderAnimTimer.Stop();
                    RebuildEffortChips();
                    RecalcSizeAndLayout();
                    if (IsHandleCreated && Visible && !_lastCapsuleRect.IsEmpty)
                    {
                        PositionNearCapsule(_lastCapsuleRect);
                        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, Left, Top, Width, Height, NativeMethods.SWP_NOACTIVATE);
                    }
                    if (!_onlyThisTime)
                    {
                        _onPersistModel(_selProvider, _selModel, _selEffort);
                    }
                    NotifyWarmIfReady();
                    _onChanged();
                    Invalidate();
                }
                return;
            }

            if (_effortChips.Count > 1 && _sliderHitRect.Contains(e.Location))
            {
                int sIdx = MapClientXToEffortIndex(e.Location.X);
                bool clickedNearCurrent = (sIdx == GetActiveEffortIndex());
                _sliderPointerDown = true;
                _sliderDownPt = e.Location;
                _draggingSlider = false;
                _sliderChangedWhileDragging = false;
                Capture = true;
                _hoverKind = 3;
                _hoverIndex = sIdx;
                if (!clickedNearCurrent)
                {
                    ApplySliderIndex(sIdx, false, true);
                }
                else
                {
                    Invalidate();
                }
                return;
            }

            if (_onlyOnceRect.Contains(e.Location))
            {
                _onlyThisTime = !_onlyThisTime;
                if (!_onlyThisTime && _hasExplicitSelection)
                {
                    _onPersistModel(_selProvider, _selModel, _selEffort);
                }
                _onChanged();
                Invalidate();
            }
        }

        private void DrawCenteredString(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment hAlign)
        {
            using (var brush = new SolidBrush(color))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Alignment = hAlign;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                // GenericTypographic eliminates GDI+'s asymmetric top padding so CJK + Latin sit dead-center vertically
                var opticalRect = new RectangleF(rect.X, rect.Y + 0.5f * _scale, rect.Width, rect.Height);
                g.DrawString(text ?? "", font, brush, opticalRect, sf);
            }
        }

        public void RenderToGraphics(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_palette.Surface);

            using (var borderPen = new Pen(_palette.Border, 1f))
            {
                g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
            }

            int pad = NativeMethods.Scale(13, _scale);
            using (var labelFont = new Font(NativeMethods.UiFontName, 8.0f, FontStyle.Regular, GraphicsUnit.Point))
            using (var itemFont = new Font(NativeMethods.UiFontName, 8.6f, FontStyle.Regular, GraphicsUnit.Point))
            using (var subFont = new Font(NativeMethods.UiFontName, 7.8f, FontStyle.Regular, GraphicsUnit.Point))
            {
                // Section 1: 模型 + right-aligned native settings button (pixel gear)
                DrawCenteredString(g, "模型", labelFont, _palette.TextMuted,
                    new RectangleF(pad, _settingsBtnRect.Y, _settingsBtnRect.X - pad - NativeMethods.Scale(6, _scale), _settingsBtnRect.Height),
                    StringAlignment.Near);

                bool gearHover = (_hoverKind == 5);
                if (gearHover)
                {
                    using (var gp = PixelIcons.CreateRoundedRect(_settingsBtnRect, 5f * _scale))
                    using (var bg = new SolidBrush(_palette.HoverBg))
                    {
                        g.FillPath(bg, gp);
                    }
                }
                int gearSz = NativeMethods.Scale(16, _scale);
                var gearIconRect = new Rectangle(
                    _settingsBtnRect.X + (_settingsBtnRect.Width - gearSz) / 2,
                    _settingsBtnRect.Y + (_settingsBtnRect.Height - gearSz) / 2,
                    gearSz,
                    gearSz
                );
                PixelIcons.DrawSettings(g, gearIconRect, gearHover ? _palette.PixelInk : _palette.PixelMuted);

                // Model selector button
                using (var gp = PixelIcons.CreateRoundedRect(_modelBtnRect, 7f * _scale))
                using (var bg = new SolidBrush(_hoverKind == 1 ? _palette.HoverBg : _palette.SurfaceSubtle))
                using (var pen = new Pen(_modelListOpen ? _palette.PixelInk : _palette.Border, 1f))
                {
                    g.FillPath(bg, gp);
                    g.DrawPath(pen, gp);
                }

                string modelDisplay;
                string effectiveModelName;
                var effectiveModel = ResolveEffectiveCatalogModel();
                if (string.IsNullOrEmpty(_selProvider) || string.IsNullOrEmpty(_selModel))
                {
                    modelDisplay = !string.IsNullOrEmpty(_catalog.DefaultModel)
                        ? "跟随默认 · " + (effectiveModel != null ? effectiveModel.Name : _catalog.DefaultModel)
                        : "跟随 DSH 默认模型";
                    effectiveModelName = effectiveModel != null ? effectiveModel.Name : (!string.IsNullOrEmpty(_catalog.DefaultModel) ? _catalog.DefaultModel : "DSH 默认模型");
                }
                else
                {
                    modelDisplay = effectiveModel != null ? effectiveModel.Name : _selModel;
                    effectiveModelName = modelDisplay;
                }

                var modelTextRect = new RectangleF(
                    _modelBtnRect.X + NativeMethods.Scale(10, _scale),
                    _modelBtnRect.Y,
                    _modelBtnRect.Width - NativeMethods.Scale(32, _scale),
                    _modelBtnRect.Height
                );
                DrawCenteredString(g, modelDisplay, itemFont, _palette.TextPrimary, modelTextRect, StringAlignment.Near);

                int chevSz = NativeMethods.Scale(12, _scale);
                var chevRect = new Rectangle(
                    _modelBtnRect.Right - chevSz - NativeMethods.Scale(9, _scale),
                    _modelBtnRect.Y + (_modelBtnRect.Height - chevSz) / 2,
                    chevSz,
                    chevSz
                );
                PixelIcons.DrawChevronDown(g, chevRect, _palette.PixelInk);

                // Inline scrollable model list
                if (_modelListOpen && !_listViewportRect.IsEmpty)
                {
                    using (var gp = PixelIcons.CreateRoundedRect(_listViewportRect, 7f * _scale))
                    using (var bg = new SolidBrush(_palette.SurfaceSubtle))
                    using (var pen = new Pen(_palette.Border, 1f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(pen, gp);
                    }

                    var clipState = g.Save();
                    g.SetClip(new Rectangle(_listViewportRect.X + 1, _listViewportRect.Y + 1, _listViewportRect.Width - 2, _listViewportRect.Height - 2));
                    try
                    {
                        int rowH = NativeMethods.Scale(27, _scale);
                        int topY = _listViewportRect.Y + NativeMethods.Scale(3, _scale) - _listScrollOffset;
                        for (int i = 0; i < _listRows.Count; i++)
                        {
                            int ry = topY + i * rowH;
                            if (ry + rowH < _listViewportRect.Y || ry > _listViewportRect.Bottom) continue;
                            var row = _listRows[i];
                            var rRect = new Rectangle(_listViewportRect.X + NativeMethods.Scale(3, _scale), ry, _listViewportRect.Width - NativeMethods.Scale(6, _scale), rowH);

                            if (row.IsHeader)
                            {
                                DrawCenteredString(g, row.Label, subFont, _palette.TextMuted,
                                    new RectangleF(rRect.X + NativeMethods.Scale(7, _scale), rRect.Y, rRect.Width - 8, rRect.Height),
                                    StringAlignment.Near);
                                continue;
                            }

                            bool selected = row.IsFollowDefault
                                ? (string.IsNullOrEmpty(_selProvider) && string.IsNullOrEmpty(_selModel))
                                : (string.Equals(row.Provider, _selProvider, StringComparison.Ordinal) &&
                                   string.Equals(row.ModelId, _selModel, StringComparison.Ordinal));
                            bool hovered = (_hoverKind == 2 && _hoverIndex == i);

                            if (hovered || selected)
                            {
                                using (var rp = PixelIcons.CreateRoundedRect(rRect, 5f * _scale))
                                using (var br = new SolidBrush(hovered ? _palette.HoverBg : ThemePalette.Blend(_palette.SurfaceSubtle, _palette.HoverBg, 0.72f)))
                                {
                                    g.FillPath(br, rp);
                                }
                            }

                            int chkSz = NativeMethods.Scale(12, _scale);
                            int rightReserve = NativeMethods.Scale(10, _scale);
                            if (selected)
                            {
                                PixelIcons.DrawCheck(g, new Rectangle(rRect.Right - chkSz - NativeMethods.Scale(6, _scale), rRect.Y + (rRect.Height - chkSz) / 2, chkSz, chkSz), _palette.PixelInk);
                                rightReserve += chkSz + NativeMethods.Scale(4, _scale);
                            }
                            if (!string.IsNullOrEmpty(row.BadgeLabel))
                            {
                                int badgeW = NativeMethods.Scale(row.BadgeLabel.Length >= 4 ? 46 : 36, _scale);
                                var badgeRect = new RectangleF(rRect.Right - rightReserve - badgeW, rRect.Y, badgeW, rRect.Height);
                                DrawCenteredString(g, row.BadgeLabel, subFont, _palette.TextMuted, badgeRect, StringAlignment.Far);
                                rightReserve += badgeW + NativeMethods.Scale(4, _scale);
                            }

                            int textLeft = rRect.X + NativeMethods.Scale(8, _scale);
                            int textMaxW = Math.Max(40, rRect.Right - rightReserve - textLeft);
                            if (!string.IsNullOrEmpty(row.SubLabel))
                            {
                                using (var sfMeasure = (StringFormat)StringFormat.GenericTypographic.Clone())
                                {
                                    sfMeasure.FormatFlags |= StringFormatFlags.NoWrap;
                                    int labelW = (int)Math.Ceiling(g.MeasureString(row.Label ?? "", itemFont, textMaxW, sfMeasure).Width);
                                    int gapW = NativeMethods.Scale(6, _scale);
                                    int subMaxW = textMaxW - labelW - gapW;
                                    if (subMaxW >= NativeMethods.Scale(34, _scale))
                                    {
                                        DrawCenteredString(g, row.Label, itemFont, selected ? _palette.TextPrimary : _palette.TextSecondary,
                                            new RectangleF(textLeft, rRect.Y, labelW + 2, rRect.Height), StringAlignment.Near);
                                        DrawCenteredString(g, row.SubLabel, subFont, _palette.TextMuted,
                                            new RectangleF(textLeft + labelW + gapW, rRect.Y, subMaxW, rRect.Height), StringAlignment.Near);
                                    }
                                    else
                                    {
                                        DrawCenteredString(g, row.Label, itemFont, selected ? _palette.TextPrimary : _palette.TextSecondary,
                                            new RectangleF(textLeft, rRect.Y, textMaxW, rRect.Height), StringAlignment.Near);
                                    }
                                }
                            }
                            else
                            {
                                var txtRect = new RectangleF(textLeft, rRect.Y, textMaxW, rRect.Height);
                                DrawCenteredString(g, row.Label, itemFont, selected ? _palette.TextPrimary : _palette.TextSecondary, txtRect, StringAlignment.Near);
                            }
                        }
                    }
                    finally
                    {
                        g.Restore(clipState);
                    }
                }

                // Section 2: Clean Discrete Capsule Pill Reasoning Slider (spring glide + magnetic drag)
                int activeIdx = GetActiveEffortIndex();
                int hoverStopIdx = (_hoverKind == 3) ? _hoverIndex : -1;
                float animX = (_draggingSlider || (_sliderAnimTimer != null && _sliderAnimTimer.Enabled)) ? _sliderAnimX : -1f;
                ReasoningSliderPainter.Draw(
                    g,
                    _sliderReadoutRect,
                    _sliderTrackRect,
                    _effortChips,
                    activeIdx,
                    hoverStopIdx,
                    _draggingSlider,
                    animX,
                    effectiveModelName,
                    _palette,
                    _scale,
                    _sliderPressAnim
                );

                // Hairline separator above footer
                int sepY = _onlyOnceRect.Y - NativeMethods.Scale(6, _scale);
                using (var sepPen = new Pen(_palette.Separator, 1f))
                {
                    g.DrawLine(sepPen, pad, sepY, Width - pad, sepY);
                }

                // Footer row: Pixel Checkbox + "仅本次" + status hint (perfectly vertically centered)
                int boxSz = NativeMethods.Scale(14, _scale);
                var boxRect = new Rectangle(_onlyOnceRect.X, _onlyOnceRect.Y + (_onlyOnceRect.Height - boxSz) / 2, boxSz, boxSz);
                using (var gp = PixelIcons.CreateRoundedRect(boxRect, 3f * _scale))
                using (var bg = new SolidBrush(_onlyThisTime ? _palette.ActivePillBg : _palette.SurfaceSubtle))
                using (var pen = new Pen(_onlyThisTime ? _palette.ActivePillBg : _palette.Border, 1f))
                {
                    g.FillPath(bg, gp);
                    g.DrawPath(pen, gp);
                }
                if (_onlyThisTime)
                {
                    int cPad = NativeMethods.Scale(1, _scale);
                    PixelIcons.DrawCheck(g, new Rectangle(boxRect.X + cPad, boxRect.Y + cPad, boxRect.Width - cPad * 2, boxRect.Height - cPad * 2), _palette.ActivePillFg);
                }

                var cbTextRect = new RectangleF(boxRect.Right + NativeMethods.Scale(7, _scale), _onlyOnceRect.Y, NativeMethods.Scale(80, _scale), _onlyOnceRect.Height);
                DrawCenteredString(g, "仅本次", itemFont, _palette.TextPrimary, cbTextRect, StringAlignment.Near);

                string hint = _onlyThisTime ? "不改 DSH 默认" : "同步更新默认";
                DrawCenteredString(g, hint, subFont, _palette.TextMuted, _onlyOnceRect, StringAlignment.Far);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderToGraphics(e.Graphics);
        }
    }
}
