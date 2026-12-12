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
    /// <summary>
    /// Native settings window shared by the floating toolbar and local settings entry point.
    /// Created lazily when clicking the settings button in the expanded drawer, disposed on close
    /// followed by TrimWorkingSet() so idle memory stays minimal.
    /// </summary>
    internal sealed partial class SettingsWindowForm : Form
    {
        private readonly Action<Dictionary<string, object>, string> _onUpdateSettings;
        private readonly Action _onRefreshModelsForce;
        private readonly Action<string> _onPreview;
        private readonly Action _onClosed;
        private readonly System.Windows.Forms.Timer _toastTimer;
        private readonly System.Windows.Forms.Timer _sliderAnimTimer;
        private readonly MiniTooltipForm _miniTip;

        private readonly TextBox _promptBox;
        private readonly TextBox _excludedBox;
        private readonly TextBox _tplNameBox;
        private Font _inputFont;

        private HelperConfig _config;
        private ModelCatalogCache _catalog;
        private ThemePalette _palette;
        private float _scale = 1f;

        private int _activeTab; // 0=基础, 1=功能, 2=排除
        private string _activeActionId = "translate";
        private string _toastText = "", _pendingToast, _lastChangeId;
        private readonly Dictionary<string, string> _pendingDrafts = new Dictionary<string, string>();
        private bool _toastActive;
        private enum Feedback { Saved, Pending, Warning }
        private Feedback _feedback;
        private bool _closing;
        private bool _resourcesDisposed;
        private bool _closedNotified;
        private bool _suppressTextSync;
        private bool _awaitingManualModelRefresh;
        private string _lastInferredTemplateId = "";
        private int _lastEscHandledTick;

        private readonly Dictionary<string, string> _promptDrafts = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> _dirtyPromptActions = new HashSet<string>(StringComparer.Ordinal);
        private string _excludedDraft = "";
        private bool _dirtyExcluded;

        // Dropdown overlay state (0=global model, 1=action override model, 2=action scenario template)
        private bool _dropdownOpen;
        private int _dropdownKind;
        private int _dropdownScroll;
        private Rectangle _dropdownRect;
        private readonly List<DropdownRow> _dropdownRows = new List<DropdownRow>();

        // Inline template CRUD editor & two-click delete confirm state (Tab 1)
        private int _tplEditMode; // 0=none, 1=add, 2=edit
        private string _tplEditTargetId = "";
        private string _tplDeleteConfirmId = "";
        private int _tplDeleteConfirmTick;

        // Active slider state (Tab 0 global or Tab 1 action override)
        private readonly List<SliderStopItem> _effortStops = new List<SliderStopItem>();
        private Rectangle _sliderReadoutRect;
        private Rectangle _sliderHitRect;
        private RectangleF _sliderTrackRect;
        private bool _sliderPointerDown;
        private Point _sliderDownPt;
        private bool _draggingSlider;
        private bool _sliderForAction;
        private string _sliderDragValue = "";
        private bool _sliderChanged;
        private int _sliderStartIdx = -1;
        private float _sliderAnimX = -1f;
        private float _sliderTargetX = -1f;
        private float _sliderVelX;
        private float _sliderPressAnim;
        private long _sliderLastStamp;

        // Cached hitboxes computed in ComputeLayout()
        private Rectangle _headerRect;
        private Rectangle _closeBtnRect;
        private readonly Rectangle[] _tabRects = new Rectangle[3];
        private Rectangle _previewBtnRect;
        private Rectangle _doneBtnRect;

        // Tab 0 hitboxes
        private Rectangle _modelRefreshRect;
        private Rectangle _globalModelBtnRect;
        private readonly Rectangle[] _triggerRects = new Rectangle[3];
        private readonly Rectangle[] _targetRects = new Rectangle[4];
        private readonly Rectangle[] _fontRects = new Rectangle[4];
        private Rectangle _clipSwitchRect;
        private Rectangle _fastSwitchRect;

        // Tab 1 hitboxes
        private readonly Rectangle[] _actionTabRects = new Rectangle[3];
        private Rectangle _actionEnableSwitchRect;
        private Rectangle _actionModelBtnRect;
        private Rectangle _templateHeaderRect;
        private Rectangle _templateBtnRect;
        private Rectangle _tplAddBtnRect;
        private Rectangle _tplEditBtnRect;
        private Rectangle _tplDelBtnRect;
        private Rectangle _tplNameFrameRect;
        private Rectangle _tplCancelBtnRect;
        private Rectangle _tplCommitBtnRect;
        private Rectangle _promptResetBtnRect;
        private Rectangle _promptSaveBtnRect;
        private Rectangle _promptFrameRect;

        // Tab 2 hitboxes
        private readonly Rectangle[] _themeRects = new Rectangle[3];
        private readonly Rectangle[] _maxCharRects = new Rectangle[4];
        private Rectangle _excludedResetBtnRect;
        private Rectangle _excludedSaveBtnRect;
        private Rectangle _excludedFrameRect;

        private string _hoverTag = "";
        private int _hoverRowIdx = -1;

        private static readonly string[] TriggerIds = new string[] { "auto", "ctrl", "alt" };
        private static readonly string[] TriggerLabels = new string[] { "自动", "Ctrl", "Alt" };
        private static readonly string[] TargetIds = new string[] { "auto", "zh", "en", "ja" };
        private static readonly string[] TargetLabels = new string[] { "互译", "中文", "英文", "日文" };
        private static readonly int[] FontChoices = new int[] { 12, 13, 14, 15 };
        private static readonly string[] ActionOrder = new string[] { "translate", "explain", "optimize" };
        private static readonly string[] ActionNames = new string[] { "翻译", "解释", "优化提示词" };
        private static readonly string[] ThemeIds = new string[] { "system", "light", "dark" };
        private static readonly string[] ThemeLabels = new string[] { "跟随系统", "浅色", "深色" };
        private static readonly int[] MaxCharChoices = new int[] { 2000, 4000, 8000, 16000 };
        private static readonly string[] DefaultExcluded = new string[]
        {
            "mstsc.exe", "vmware.exe", "VirtualBoxVM.exe", "SnippingTool.exe", "ScreenClippingHost.exe"
        };

        private sealed class DropdownRow
        {
            public bool IsHeader;
            public bool IsEmptyDefault;
            public bool IsRestoreBuiltins;
            public string Label;
            public string Badge;
            public string Provider;
            public string ModelId;
            public string TemplateId;
        }

        public bool IsClosed { get { return _closing || IsDisposed; } }

        public SettingsWindowForm(
            HelperConfig config,
            ModelCatalogCache catalog,
            Action<Dictionary<string, object>, string> onUpdateSettings,
            Action onRefreshModelsForce,
            Action<string> onPreview,
            Action onClosed)
        {
            _config = config;
            _catalog = catalog;
            _onUpdateSettings = onUpdateSettings;
            _onRefreshModelsForce = onRefreshModelsForce;
            _onPreview = onPreview;
            _onClosed = onClosed;
            _palette = new ThemePalette(config.ResolveDarkMode());
            _miniTip = new MiniTooltipForm(_palette);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

            _promptBox = new TextBox
            {
                Multiline = true,
                BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.None,
                WordWrap = true,
                AcceptsReturn = true,
                Visible = false
            };
            _promptBox.HandleCreated += (s, e) => NativeMethods.ApplyTextTheme(_promptBox, _palette);
            _promptBox.TextChanged += (s, e) =>
            {
                if (!_suppressTextSync)
                {
                    _promptDrafts[_activeActionId] = _promptBox.Text;
                    _dirtyPromptActions.Add(_activeActionId);
                    string nextTpl = ResolveActiveTemplateId(_activeActionId, _promptBox.Text);
                    if (!string.Equals(nextTpl, _lastInferredTemplateId, StringComparison.Ordinal))
                    {
                        _lastInferredTemplateId = nextTpl;
                        ClearTemplateDeleteConfirm();
                        ComputeLayout();
                        Invalidate();
                    }
                }
                UpdateTextBoxScrollBars(_promptBox);
            };
            _promptBox.GotFocus += (s, e) => Invalidate();
            _promptBox.LostFocus += (s, e) => Invalidate();

            _excludedBox = new TextBox
            {
                Multiline = true,
                BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.None,
                WordWrap = true,
                AcceptsReturn = true,
                Visible = false
            };
            _excludedBox.HandleCreated += (s, e) => NativeMethods.ApplyTextTheme(_excludedBox, _palette);
            _excludedBox.TextChanged += (s, e) =>
            {
                if (!_suppressTextSync)
                {
                    _excludedDraft = _excludedBox.Text;
                    _dirtyExcluded = true;
                }
                UpdateTextBoxScrollBars(_excludedBox);
            };
            _excludedBox.GotFocus += (s, e) => Invalidate();
            _excludedBox.LostFocus += (s, e) => Invalidate();

            _tplNameBox = new TextBox
            {
                Multiline = false,
                BorderStyle = BorderStyle.None,
                MaxLength = 40,
                Visible = false
            };
            _tplNameBox.HandleCreated += (s, e) => NativeMethods.ApplyTextTheme(_tplNameBox, _palette);
            _tplNameBox.GotFocus += (s, e) => Invalidate();
            _tplNameBox.LostFocus += (s, e) => Invalidate();
            _tplNameBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    CommitTemplateEditor();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    _lastEscHandledTick = Environment.TickCount;
                    CancelTemplateEditor();
                }
            };

            Controls.Add(_promptBox);
            Controls.Add(_excludedBox);
            Controls.Add(_tplNameBox);

            _toastTimer = new System.Windows.Forms.Timer { Interval = 2200 };
            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                _toastActive = false;
                _toastText = "";
                Invalidate();
            };

            _sliderAnimTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _sliderAnimTimer.Tick += (s, e) =>
            {
                if (!Visible || _closing)
                {
                    ResetSliderAnim(false);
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

            HydrateDraftsFromConfig(true);
            CreateHandle();
            ApplyScaleAndTheme();
            ComputeLayout();
            PositionCenteredOnCursorScreen();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                cp.ClassStyle |= NativeMethods.CS_DROPSHADOW;
                return cp;
            }
        }

        private void ResetSliderAnim(bool clearPointer)
        {
            if (_sliderAnimTimer != null) _sliderAnimTimer.Stop();
            _sliderAnimX = -1f;
            _sliderTargetX = -1f;
            _sliderVelX = 0f;
            _sliderPressAnim = 0f;
            _sliderLastStamp = 0;
            if (clearPointer)
            {
                _sliderPointerDown = false;
                _draggingSlider = false;
                _sliderChanged = false;
                _sliderDragValue = "";
                _sliderStartIdx = -1;
            }
        }

        private void ClearTemplateDeleteConfirm()
        {
            _tplDeleteConfirmId = "";
            _tplDeleteConfirmTick = 0;
        }

        private bool IsDeleteConfirmActive(string tplId)
        {
            return !string.IsNullOrEmpty(tplId)
                && string.Equals(_tplDeleteConfirmId, tplId, StringComparison.Ordinal)
                && unchecked(Environment.TickCount - _tplDeleteConfirmTick) < 3500;
        }

        private void CancelTemplateEditor()
        {
            if (_tplEditMode == 0) return;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            ClearTemplateDeleteConfirm();
            ComputeLayout();
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                ResetSliderAnim(true);
                ClearTemplateDeleteConfirm();
                if (_miniTip != null) _miniTip.HideTip();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_closing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                CloseWindow();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_resourcesDisposed)
            {
                _resourcesDisposed = true;
                try { if (_toastTimer != null) { _toastTimer.Stop(); _toastTimer.Dispose(); } } catch { }
                try { if (_sliderAnimTimer != null) { _sliderAnimTimer.Stop(); _sliderAnimTimer.Dispose(); } } catch { }
                try { if (_miniTip != null) { _miniTip.HideTip(); _miniTip.Dispose(); } } catch { }
                NotifyClosedOnce();
            }
            base.Dispose(disposing);
            if (disposing && _inputFont != null)
            {
                try { _inputFont.Dispose(); } catch { }
                _inputFont = null;
            }
        }

        private void NotifyClosedOnce()
        {
            if (_closedNotified) return;
            _closedNotified = true;
            try { if (_onClosed != null) _onClosed(); } catch { }
        }

        public void SetTabForPreview(int tab)
        {
            _activeTab = Math.Max(0, Math.Min(2, tab));
            _dropdownOpen = false;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            ClearTemplateDeleteConfirm();
            ResetSliderAnim(false);
            SyncTextBoxValues();
            ComputeLayout();
            Invalidate();
        }

        public void SetActionForPreview(string actionId, string provider, string model, string effortId)
        {
            if (!string.IsNullOrEmpty(actionId)) _activeActionId = actionId;
            var entry = EnsureActionEntry(_activeActionId);
            entry.Provider = provider ?? "";
            entry.Model = model ?? "";
            entry.ReasoningEffort = effortId ?? "";
            _dropdownOpen = false;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            ClearTemplateDeleteConfirm();
            ResetSliderAnim(false);
            SyncTextBoxValues();
            ComputeLayout();
            Invalidate();
        }

        public void SetDropdownOpenForPreview(bool open)
        {
            _dropdownKind = (_activeTab == 1) ? 1 : 0;
            _dropdownOpen = open;
            _dropdownScroll = 0;
            if (open) RebuildDropdownRows(_dropdownKind == 1);
            ComputeLayout();
            Invalidate();
        }

        public void SetTemplateDropdownOpenForPreview(bool open)
        {
            _activeTab = 1;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            _dropdownKind = 2;
            _dropdownOpen = open;
            _dropdownScroll = 0;
            if (open) RebuildTemplateDropdownRows();
            ComputeLayout();
            Invalidate();
        }

        public void SetTemplateEditModeForPreview(int mode, string draftName)
        {
            _activeTab = 1;
            _dropdownOpen = false;
            _tplEditMode = Math.Max(0, Math.Min(2, mode));
            if (_tplEditMode == 2)
            {
                string curDraft;
                if (!_promptDrafts.TryGetValue(_activeActionId, out curDraft)) curDraft = _promptBox.Text ?? "";
                _tplEditTargetId = ResolveActiveTemplateId(_activeActionId, curDraft);
            }
            else
            {
                _tplEditTargetId = "";
            }
            _tplNameBox.Text = draftName ?? "";
            ComputeLayout();
            Invalidate();
        }

        private void UpdateTextBoxScrollBars(TextBox tb)
        {
            if (tb == null || tb.IsDisposed || !tb.IsHandleCreated || tb.Height <= 8) return;
            try
            {
                int lastLine = tb.GetLineFromCharIndex(tb.TextLength);
                int lineH = Math.Max(12, tb.Font.Height);
                int visibleLines = Math.Max(1, tb.ClientSize.Height / lineH);
                var want = (lastLine + 1 > visibleLines) ? ScrollBars.Vertical : ScrollBars.None;
                if (tb.ScrollBars != want) tb.ScrollBars = want;
            }
            catch { }
        }

        public bool ContainsScreenPoint(Point pt)
        {
            return !_closing && Visible && IsHandleCreated && NativeMethods.WindowContainsScreenPoint(Handle, pt);
        }

        public bool WasEscapeHandledRecently()
        {
            return unchecked(Environment.TickCount - _lastEscHandledTick) < 160;
        }

        public bool HandleEscape()
        {
            _lastEscHandledTick = Environment.TickCount;
            if (_dropdownOpen)
            {
                _dropdownOpen = false;
                ComputeLayout();
                Invalidate();
                return true;
            }
            if (_tplEditMode != 0)
            {
                CancelTemplateEditor();
                return true;
            }
            CloseWindow();
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                HandleEscape();
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            _miniTip.HideTip();
        }

        private void PositionCenteredOnCursorScreen()
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            int x = area.Left + (area.Width - Width) / 2;
            int y = area.Top + (area.Height - Height) / 2;
            if (x < area.Left + 12) x = area.Left + 12;
            if (y < area.Top + 12) y = area.Top + 12;
            Location = new Point(x, y);
        }

        public void ShowAndFocus()
        {
            if (_closing) return;
            ApplyScaleAndTheme();
            ComputeLayout();
            if (!Visible)
            {
                Show();
                NativeMethods.ApplyWindowChrome(Handle, _palette);
            }
            try { NativeMethods.SetForegroundWindow(Handle); } catch { }
            Activate();
            Invalidate();
        }

        public void SyncFromHost(HelperConfig config, ModelCatalogCache catalog)
        {
            if (_closing || IsDisposed) return;
            _config = config;
            _catalog = catalog;
            _palette = new ThemePalette(config.ResolveDarkMode());
            ResetSliderAnim(true);
            if (Capture) Capture = false;
            HydrateDraftsFromConfig(false);
            ApplyScaleAndTheme();
            if (_dropdownOpen)
            {
                if (_dropdownKind == 2) RebuildTemplateDropdownRows();
                else RebuildDropdownRows(_dropdownKind == 1);
            }
            ComputeLayout();
            if (_awaitingManualModelRefresh)
            {
                _awaitingManualModelRefresh = false;
                ShowFeedback("已刷新（共 " + _catalog.Models.Count + " 个可用模型）");
                return;
            }
            Invalidate();
        }

        private void HydrateDraftsFromConfig(bool force)
        {
            foreach (string id in ActionOrder)
            {
                ActionConfigEntry entry;
                string prompt = "";
                if (_config.ActionConfigs.TryGetValue(id, out entry) && entry != null && !string.IsNullOrEmpty(entry.Prompt))
                {
                    prompt = entry.Prompt;
                }
                else if (_config.DefaultPrompts.ContainsKey(id))
                {
                    prompt = _config.DefaultPrompts[id];
                }
                if (force || !_promptDrafts.ContainsKey(id) || (!_pendingDrafts.ContainsKey(id) && !_dirtyPromptActions.Contains(id) && !_promptBox.Focused))
                {
                    _promptDrafts[id] = prompt;
                    if (force) _dirtyPromptActions.Remove(id);
                }
            }
            if (force || (!_pendingDrafts.ContainsKey("excludedApps") && !_dirtyExcluded && !_excludedBox.Focused))
            {
                _excludedDraft = string.Join(", ", _config.ExcludedAppsList.ToArray());
                if (force) _dirtyExcluded = false;
            }
            SyncTextBoxValues();
        }

        private void SyncTextBoxValues()
        {
            _suppressTextSync = true;
            try
            {
                string curPrompt;
                if (!_promptDrafts.TryGetValue(_activeActionId, out curPrompt)) curPrompt = "";
                string winPrompt = curPrompt.Replace("\r\n", "\n").Replace("\n", "\r\n");
                if (_promptBox.Text != winPrompt) _promptBox.Text = winPrompt;
                _lastInferredTemplateId = ResolveActiveTemplateId(_activeActionId, curPrompt);

                string winExcl = (_excludedDraft ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                if (_excludedBox.Text != winExcl) _excludedBox.Text = winExcl;
            }
            finally
            {
                _suppressTextSync = false;
            }
        }

        private void ApplyScaleAndTheme()
        {
            _scale = NativeMethods.GetDpiScale(IsHandleCreated ? Handle : IntPtr.Zero);
            BackColor = _palette.Surface;
            var area = Screen.FromPoint(IsHandleCreated ? Location : Cursor.Position).WorkingArea;
            if (area.Height > 200 && area.Width > 200)
                _scale = Math.Min(_scale, Math.Min((area.Height - 24f) / 548, (area.Width - 24f) / 412));
            Size = new Size(NativeMethods.Scale(412, _scale), NativeMethods.Scale(548, _scale));

            string uiFont = NativeMethods.UiFontName;
            if (_inputFont == null || Math.Abs(_inputFont.Size - 12 * _scale) > 0.01 || !string.Equals(_inputFont.Name, uiFont, StringComparison.Ordinal))
            {
                var oldFont = _inputFont;
                var nextFont = new Font(uiFont, 12f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
                // Detach from child TextBoxes BEFORE disposing oldFont so Control.set_Font's Font.Equals() check never leaves a disposed Font attached
                _promptBox.Font = null;
                _excludedBox.Font = null;
                _tplNameBox.Font = null;
                _inputFont = nextFont;
                _promptBox.Font = _inputFont;
                _excludedBox.Font = _inputFont;
                _tplNameBox.Font = _inputFont;
                if (oldFont != null && !object.ReferenceEquals(oldFont, _inputFont))
                {
                    try { oldFont.Dispose(); } catch { }
                }
            }
            else
            {
                if (!object.ReferenceEquals(_promptBox.Font, _inputFont)) _promptBox.Font = _inputFont;
                if (!object.ReferenceEquals(_excludedBox.Font, _inputFont)) _excludedBox.Font = _inputFont;
                if (!object.ReferenceEquals(_tplNameBox.Font, _inputFont)) _tplNameBox.Font = _inputFont;
            }

            _promptBox.BackColor = _palette.SurfaceSubtle;
            _promptBox.ForeColor = _palette.TextPrimary;
            _excludedBox.BackColor = _palette.SurfaceSubtle;
            _excludedBox.ForeColor = _palette.TextPrimary;
            _tplNameBox.BackColor = _palette.Surface;
            _tplNameBox.ForeColor = _palette.TextPrimary;
            NativeMethods.ApplyTextTheme(_promptBox, _palette);
            NativeMethods.ApplyTextTheme(_excludedBox, _palette);
            NativeMethods.ApplyTextTheme(_tplNameBox, _palette);

            if (IsHandleCreated) NativeMethods.ApplyWindowChrome(Handle, _palette);
        }

        private void ShowFeedback(string msg, Feedback feedback = Feedback.Saved)
        {
            _feedback = feedback;
            _toastText = string.IsNullOrEmpty(msg) ? "已保存并同步" : msg;
            _toastActive = true;
            _toastTimer.Stop();
            _toastTimer.Start();
            Invalidate();
        }

        private void EmitPatch(Dictionary<string, object> patch, string toast)
        {
            if (_onUpdateSettings == null) return;
            _lastChangeId = Guid.NewGuid().ToString("N");
            _pendingToast = toast;
            if (patch.ContainsKey("excludedApps")) _pendingDrafts["excludedApps"] = _lastChangeId;
            object actions;
            if (patch.TryGetValue("actions", out actions) && actions is Dictionary<string, object>)
            {
                foreach (var pair in (Dictionary<string, object>)actions)
                    if (pair.Value is Dictionary<string, object> && ((Dictionary<string, object>)pair.Value).ContainsKey("prompt"))
                        _pendingDrafts[pair.Key] = _lastChangeId;
            }
            ShowFeedback("正在保存…", Feedback.Pending);
            _onUpdateSettings(patch, _lastChangeId);
        }

        internal void ReceiveSettingsReceipt(Dictionary<string, object> msg)
        {
            // A host loaded before this helper upgrade only echoes the config.
            bool legacy = !msg.ContainsKey("changeId");
            string id = legacy ? _lastChangeId : HelperConfig.Field(msg, "changeId");
            if (string.IsNullOrEmpty(id)) return;
            bool failed = HelperConfig.Flag(msg, "saveFailed");
            foreach (var key in new List<string>(_pendingDrafts.Keys))
            {
                if (!legacy && _pendingDrafts[key] != id) continue;
                _pendingDrafts.Remove(key);
                if (!failed) continue;
                if (key == "excludedApps") _dirtyExcluded = true;
                else _dirtyPromptActions.Add(key);
            }
            if (id != _lastChangeId) return;
            _lastChangeId = null;
            if (failed) ShowFeedback("保存失败，请检查写入权限和空间", Feedback.Warning);
            else ShowFeedback(_pendingToast);
        }

        private ActionConfigEntry GetActionEntry(string id)
        {
            ActionConfigEntry entry;
            if (_config.ActionConfigs.TryGetValue(id, out entry) && entry != null) return entry;
            return new ActionConfigEntry { Id = id, Label = id, Enabled = true };
        }

        private ActionConfigEntry EnsureActionEntry(string id)
        {
            ActionConfigEntry entry;
            if (!_config.ActionConfigs.TryGetValue(id, out entry) || entry == null)
            {
                entry = new ActionConfigEntry { Id = id, Label = id, Enabled = true };
                _config.ActionConfigs[id] = entry;
            }
            if (entry.CustomTemplates == null) entry.CustomTemplates = new List<PromptTemplateEntry>();
            if (entry.HiddenTemplates == null) entry.HiddenTemplates = new List<string>();
            return entry;
        }

        private string ResolveActiveTemplateId(string actionId, string draftText)
        {
            var entry = GetActionEntry(actionId);
            string norm = HelperConfig.NormalizePrompt(draftText);
            if (!string.IsNullOrEmpty(entry.TemplateId) && !string.Equals(entry.TemplateId, "custom", StringComparison.Ordinal))
            {
                var cur = _config.FindTemplate(actionId, entry.TemplateId);
                if (cur != null && string.Equals(norm, HelperConfig.NormalizePrompt(cur.Prompt), StringComparison.Ordinal))
                {
                    return cur.Id;
                }
            }
            return _config.InferTemplateId(actionId, draftText);
        }

        private Dictionary<string, object> BuildTemplateActionPatch(ActionConfigEntry entry, string tplId, string prompt)
        {
            var sub = new Dictionary<string, object>
            {
                { "customTemplates", HelperConfig.SerializeCustomTemplates(entry.CustomTemplates) },
                { "hiddenTemplates", entry.HiddenTemplates != null ? new List<string>(entry.HiddenTemplates) : new List<string>() },
                { "templateId", tplId ?? "general" },
                { "prompt", prompt ?? "" }
            };
            return new Dictionary<string, object>
            {
                { "actions", new Dictionary<string, object> { { _activeActionId, sub } } }
            };
        }

        private void RebuildTemplateDropdownRows()
        {
            _dropdownRows.Clear();
            string curDraft;
            if (!_promptDrafts.TryGetValue(_activeActionId, out curDraft)) curDraft = _promptBox.Text ?? "";
            string activeTplId = ResolveActiveTemplateId(_activeActionId, curDraft);

            if (string.Equals(activeTplId, "custom", StringComparison.Ordinal))
            {
                _dropdownRows.Add(new DropdownRow
                {
                    Label = "自定义提示词（未保存）",
                    Badge = "临时",
                    TemplateId = "custom"
                });
            }

            var templates = _config.GetTemplatesForAction(_activeActionId);
            var builtins = new List<PromptTemplateEntry>();
            var customs = new List<PromptTemplateEntry>();
            foreach (var t in templates)
            {
                if (t.IsCustom) customs.Add(t);
                else builtins.Add(t);
            }

            if (builtins.Count > 0)
            {
                _dropdownRows.Add(new DropdownRow { IsHeader = true, Label = "内置模板" });
                foreach (var t in builtins)
                {
                    _dropdownRows.Add(new DropdownRow
                    {
                        Label = t.Label,
                        Badge = t.IsModified ? "已修改" : "",
                        TemplateId = t.Id
                    });
                }
            }

            if (customs.Count > 0)
            {
                _dropdownRows.Add(new DropdownRow { IsHeader = true, Label = "自定义模板" });
                foreach (var t in customs)
                {
                    _dropdownRows.Add(new DropdownRow
                    {
                        Label = t.Label,
                        Badge = "自定义",
                        TemplateId = t.Id
                    });
                }
            }

            if (_config.HasBuiltInTemplateChanges(_activeActionId))
            {
                _dropdownRows.Add(new DropdownRow
                {
                    IsRestoreBuiltins = true,
                    Label = "恢复全部内置模板",
                    Badge = "重置"
                });
            }
        }

        private void BeginAddTemplate()
        {
            ClearTemplateDeleteConfirm();
            _dropdownOpen = false;
            _tplEditMode = 1;
            _tplEditTargetId = "";
            _tplNameBox.Text = "";
            ComputeLayout();
            try { _tplNameBox.Focus(); } catch { }
            Invalidate();
        }

        private void BeginEditTemplate()
        {
            string curDraft;
            if (!_promptDrafts.TryGetValue(_activeActionId, out curDraft)) curDraft = _promptBox.Text ?? "";
            string activeId = ResolveActiveTemplateId(_activeActionId, curDraft);
            var activeTpl = _config.FindTemplate(_activeActionId, activeId);
            if (activeTpl == null)
            {
                BeginAddTemplate();
                return;
            }
            ClearTemplateDeleteConfirm();
            _dropdownOpen = false;
            _tplEditMode = 2;
            _tplEditTargetId = activeTpl.Id;
            _tplNameBox.Text = activeTpl.Label ?? "";
            ComputeLayout();
            try
            {
                _tplNameBox.Focus();
                _tplNameBox.SelectionStart = _tplNameBox.TextLength;
                _tplNameBox.SelectionLength = 0;
            }
            catch { }
            Invalidate();
        }

        private void CommitTemplateEditor()
        {
            if (_tplEditMode == 0) return;
            string label = (_tplNameBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(label))
            {
                ShowFeedback("请输入模板名称", Feedback.Warning);
                try { _tplNameBox.Focus(); } catch { }
                return;
            }
            if (label.Length > 40) label = label.Substring(0, 40).Trim();

            string prompt = HelperConfig.NormalizePrompt(_promptBox.Text ?? "");
            if (string.IsNullOrEmpty(prompt))
            {
                ShowFeedback("提示词内容不能为空", Feedback.Warning);
                try { _promptBox.Focus(); } catch { }
                return;
            }
            if (prompt.Length > 4000) prompt = prompt.Substring(0, 4000).Trim();

            var entry = EnsureActionEntry(_activeActionId);
            bool isAdd = (_tplEditMode == 1);
            string targetId;

            if (isAdd)
            {
                if (entry.CustomTemplates.Count >= 32)
                {
                    ShowFeedback("最多可保存 32 个自定义模板", Feedback.Warning);
                    return;
                }
                string baseId = "tpl_" + DateTime.UtcNow.Ticks.ToString("x", System.Globalization.CultureInfo.InvariantCulture);
                targetId = baseId;
                int suffix = 1;
                while (_config.FindTemplate(_activeActionId, targetId) != null || _config.FindBuiltInTemplate(_activeActionId, targetId) != null)
                {
                    targetId = baseId + "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    suffix++;
                }
                entry.CustomTemplates.Add(new PromptTemplateEntry
                {
                    Id = targetId,
                    Label = label,
                    Description = "自定义场景模板",
                    Prompt = prompt,
                    IsBuiltin = false,
                    IsModified = false,
                    IsCustom = true
                });
            }
            else
            {
                targetId = _tplEditTargetId;
                var builtin = _config.FindBuiltInTemplate(_activeActionId, targetId);
                for (int i = entry.CustomTemplates.Count - 1; i >= 0; i--)
                {
                    if (entry.CustomTemplates[i] != null && string.Equals(entry.CustomTemplates[i].Id, targetId, StringComparison.Ordinal))
                    {
                        entry.CustomTemplates.RemoveAt(i);
                    }
                }
                for (int i = entry.HiddenTemplates.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(entry.HiddenTemplates[i], targetId, StringComparison.Ordinal))
                    {
                        entry.HiddenTemplates.RemoveAt(i);
                    }
                }
                if (builtin != null)
                {
                    bool unchanged = string.Equals(label, builtin.Label, StringComparison.Ordinal)
                        && string.Equals(prompt, HelperConfig.NormalizePrompt(builtin.Prompt), StringComparison.Ordinal);
                    if (!unchanged)
                    {
                        entry.CustomTemplates.Add(new PromptTemplateEntry
                        {
                            Id = builtin.Id,
                            Label = label,
                            Description = builtin.Description,
                            Prompt = prompt,
                            IsBuiltin = true,
                            IsModified = true,
                            IsCustom = false
                        });
                    }
                }
                else
                {
                    entry.CustomTemplates.Add(new PromptTemplateEntry
                    {
                        Id = targetId,
                        Label = label,
                        Description = "自定义场景模板",
                        Prompt = prompt,
                        IsBuiltin = false,
                        IsModified = false,
                        IsCustom = true
                    });
                }
            }

            entry.TemplateId = targetId;
            entry.Prompt = prompt;
            _promptDrafts[_activeActionId] = prompt;
            _dirtyPromptActions.Remove(_activeActionId);
            _lastInferredTemplateId = targetId;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            ClearTemplateDeleteConfirm();
            SyncTextBoxValues();
            ComputeLayout();
            EmitPatch(BuildTemplateActionPatch(entry, targetId, prompt), isAdd ? ("已新增模板「" + label + "」") : ("已更新模板「" + label + "」"));
        }

        private void HandleDeleteActiveTemplate()
        {
            var templates = _config.GetTemplatesForAction(_activeActionId);
            if (templates.Count <= 1)
            {
                ShowFeedback("至少保留一个场景模板", Feedback.Warning);
                return;
            }
            string curDraft;
            if (!_promptDrafts.TryGetValue(_activeActionId, out curDraft)) curDraft = _promptBox.Text ?? "";
            string activeId = ResolveActiveTemplateId(_activeActionId, curDraft);
            var tpl = _config.FindTemplate(_activeActionId, activeId);
            if (tpl == null) return;

            if (!IsDeleteConfirmActive(tpl.Id))
            {
                _tplDeleteConfirmId = tpl.Id;
                _tplDeleteConfirmTick = Environment.TickCount;
                ComputeLayout();
                Invalidate();
                return;
            }

            ClearTemplateDeleteConfirm();
            var entry = EnsureActionEntry(_activeActionId);
            for (int i = entry.CustomTemplates.Count - 1; i >= 0; i--)
            {
                if (entry.CustomTemplates[i] != null && string.Equals(entry.CustomTemplates[i].Id, tpl.Id, StringComparison.Ordinal))
                {
                    entry.CustomTemplates.RemoveAt(i);
                }
            }
            if (_config.FindBuiltInTemplate(_activeActionId, tpl.Id) != null)
            {
                bool alreadyHidden = false;
                foreach (string hid in entry.HiddenTemplates)
                {
                    if (string.Equals(hid, tpl.Id, StringComparison.Ordinal)) { alreadyHidden = true; break; }
                }
                if (!alreadyHidden) entry.HiddenTemplates.Add(tpl.Id);
            }

            var remaining = _config.GetTemplatesForAction(_activeActionId);
            PromptTemplateEntry next = remaining.Count > 0 ? remaining[0] : null;
            foreach (var r in remaining)
            {
                if (string.Equals(r.Id, "general", StringComparison.Ordinal)) { next = r; break; }
            }
            string nextId = next != null ? next.Id : "general";
            string nextPrompt = next != null ? next.Prompt : "";

            entry.TemplateId = nextId;
            entry.Prompt = nextPrompt;
            _promptDrafts[_activeActionId] = nextPrompt;
            _dirtyPromptActions.Remove(_activeActionId);
            _lastInferredTemplateId = nextId;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            SyncTextBoxValues();
            ComputeLayout();
            EmitPatch(BuildTemplateActionPatch(entry, nextId, nextPrompt), "已删除模板「" + tpl.Label + "」");
        }

        private void HandleRestoreBuiltins()
        {
            ClearTemplateDeleteConfirm();
            var entry = EnsureActionEntry(_activeActionId);
            var keptCustom = new List<PromptTemplateEntry>();
            foreach (var ct in entry.CustomTemplates)
            {
                if (ct != null && _config.FindBuiltInTemplate(_activeActionId, ct.Id) == null)
                {
                    keptCustom.Add(ct);
                }
            }
            entry.CustomTemplates = keptCustom;
            entry.HiddenTemplates.Clear();

            var keepTpl = _config.FindTemplate(_activeActionId, entry.TemplateId);
            if (keepTpl == null || !keepTpl.IsCustom)
            {
                keepTpl = _config.FindTemplate(_activeActionId, "general") ?? _config.FindBuiltInTemplate(_activeActionId, "general");
            }
            string nextId = keepTpl != null ? keepTpl.Id : "general";
            string nextPrompt = keepTpl != null ? keepTpl.Prompt : "";

            entry.TemplateId = nextId;
            entry.Prompt = nextPrompt;
            _promptDrafts[_activeActionId] = nextPrompt;
            _dirtyPromptActions.Remove(_activeActionId);
            _lastInferredTemplateId = nextId;
            _tplEditMode = 0;
            _tplEditTargetId = "";
            SyncTextBoxValues();
            ComputeLayout();
            EmitPatch(BuildTemplateActionPatch(entry, nextId, nextPrompt), "已恢复全部内置模板");
        }

        private int CountEnabledActions()
        {
            int c = 0;
            foreach (string id in ActionOrder)
            {
                if (GetActionEntry(id).Enabled) c++;
            }
            return Math.Max(1, c);
        }

        private CatalogModelItem ResolveGlobalCatalogModel()
        {
            string p = !string.IsNullOrEmpty(_config.Provider) ? _config.Provider : _catalog.DefaultProvider;
            string m = !string.IsNullOrEmpty(_config.Model) ? _config.Model : _catalog.DefaultModel;
            return _catalog.FindModel(p, m);
        }

        private CatalogModelItem ResolveActionOverrideModel(string actionId)
        {
            var entry = GetActionEntry(actionId);
            if (string.IsNullOrEmpty(entry.Provider) || string.IsNullOrEmpty(entry.Model)) return null;
            return _catalog.FindModel(entry.Provider, entry.Model);
        }

        private void RebuildActiveEffortStops(bool forAction)
        {
            _effortStops.Clear();
            var model = forAction ? ResolveActionOverrideModel(_activeActionId) : ResolveGlobalCatalogModel();
            if (model == null || model.Efforts == null) return;
            foreach (var ef in model.Efforts)
            {
                if (ef == null || EffortLabels.IsDefaultEffort(ef.Id, ef.Name)) continue;
                _effortStops.Add(new SliderStopItem
                {
                    Id = ef.Id,
                    Label = EffortLabels.Format(ef.Id, ef.Name)
                });
            }
        }

        private string GetActiveEffortId(bool forAction)
        {
            if ((_sliderPointerDown || _draggingSlider) && _sliderForAction == forAction && !string.IsNullOrEmpty(_sliderDragValue))
            {
                return _sliderDragValue;
            }
            var model = forAction ? ResolveActionOverrideModel(_activeActionId) : ResolveGlobalCatalogModel();
            if (model == null || model.Efforts == null || model.Efforts.Count == 0) return "";
            string cur = forAction ? GetActionEntry(_activeActionId).ReasoningEffort : _config.ReasoningEffort;
            return EffortLabels.ResolveConcreteEffort(cur, model.Efforts);
        }

        private int GetActiveEffortIndex(bool forAction)
        {
            string cur = GetActiveEffortId(forAction);
            for (int i = 0; i < _effortStops.Count; i++)
            {
                if (string.Equals(_effortStops[i].Id, cur, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        private void RebuildDropdownRows(bool forAction)
        {
            _dropdownRows.Clear();
            string emptyLabel;
            if (forAction)
            {
                emptyLabel = "使用全局默认模型";
            }
            else
            {
                string defDisplay = _catalog.ResolveDisplayName(_catalog.DefaultProvider, _catalog.DefaultModel);
                emptyLabel = !string.IsNullOrEmpty(defDisplay)
                    ? "跟随 DSH 默认 · " + defDisplay
                    : "跟随 DSH 默认模型";
            }
            _dropdownRows.Add(new DropdownRow
            {
                IsEmptyDefault = true,
                Label = emptyLabel,
                Provider = "",
                ModelId = ""
            });

            string lastProvider = null;
            foreach (var m in _catalog.Models)
            {
                if (!string.Equals(m.Provider, lastProvider, StringComparison.Ordinal))
                {
                    lastProvider = m.Provider;
                    _dropdownRows.Add(new DropdownRow
                    {
                        IsHeader = true,
                        Label = m.ProviderName
                    });
                }
                string badge = "";
                if (EffortLabels.IsForcedHighOnly(m.Efforts)) badge = "仅高思考";
                else if (EffortLabels.CanDisableThinking(m.Efforts) && m.Efforts.Count > 0) badge = "可直出";

                _dropdownRows.Add(new DropdownRow
                {
                    Label = m.Name,
                    Badge = badge,
                    Provider = m.Provider,
                    ModelId = m.Id
                });
            }
        }

        private void ComputeLayout()
        {
            int w = Width;
            int h = Height;
            int pad = NativeMethods.Scale(13, _scale);
            int headerH = NativeMethods.Scale(43, _scale);
            _headerRect = new Rectangle(0, 0, w, headerH);

            int closeSz = NativeMethods.Scale(28, _scale);
            _closeBtnRect = new Rectangle(w - pad - closeSz, (headerH - closeSz) / 2, closeSz, closeSz);

            // Top 3 segmented tabs
            int tabY = headerH;
            int tabH = NativeMethods.Scale(32, _scale);
            int tabInnerPad = NativeMethods.Scale(3, _scale);
            int tabAreaW = w - pad * 2 - tabInnerPad * 2;
            int oneTabW = tabAreaW / 3;
            for (int i = 0; i < 3; i++)
            {
                int rx = pad + tabInnerPad + i * oneTabW;
                int rw = (i == 2) ? (w - pad - tabInnerPad - rx) : oneTabW;
                _tabRects[i] = new Rectangle(rx, tabY + tabInnerPad, rw, tabH - tabInnerPad * 2);
            }

            // Footer buttons
            int footH = NativeMethods.Scale(48, _scale);
            int footY = h - footH;
            int fBtnH = NativeMethods.Scale(30, _scale);
            int fBtnY = footY + (footH - fBtnH) / 2;
            int doneW = NativeMethods.Scale(66, _scale);
            int prevW = NativeMethods.Scale(96, _scale);
            _doneBtnRect = new Rectangle(w - pad - doneW, fBtnY, doneW, fBtnH);
            _previewBtnRect = new Rectangle(_doneBtnRect.X - NativeMethods.Scale(8, _scale) - prevW, fBtnY, prevW, fBtnH);

            _sliderReadoutRect = Rectangle.Empty;
            _sliderHitRect = Rectangle.Empty;
            _sliderTrackRect = RectangleF.Empty;
            _templateHeaderRect = Rectangle.Empty;
            _templateBtnRect = Rectangle.Empty;
            _tplAddBtnRect = Rectangle.Empty;
            _tplEditBtnRect = Rectangle.Empty;
            _tplDelBtnRect = Rectangle.Empty;
            _tplNameFrameRect = Rectangle.Empty;
            _tplCancelBtnRect = Rectangle.Empty;
            _tplCommitBtnRect = Rectangle.Empty;

            int cardX = pad;
            int cardW = w - pad * 2;
            int inPad = NativeMethods.Scale(12, _scale);
            int innerW = cardW - inPad * 2;
            int contentTop = ContentTop;

            if (_activeTab == 0)
            {
                RebuildActiveEffortStops(false);
                int refSz = NativeMethods.Scale(22, _scale);
                _modelRefreshRect = new Rectangle(cardX + cardW - inPad - refSz, contentTop + NativeMethods.Scale(5, _scale), refSz, refSz);
                _globalModelBtnRect = LayoutEffortBlock(cardX + inPad, contentTop, innerW);
                int c1H = ModelCardHeight;
                int rowH = NativeMethods.Scale(42, _scale);

                // Card 2: 5 rows balanced with bottom hint card
                int c2Y = contentTop + c1H + NativeMethods.Scale(10, _scale);
                LayoutSegmentedRight(cardX + cardW - inPad, c2Y, rowH, NativeMethods.Scale(156, _scale), _triggerRects);
                LayoutSegmentedRight(cardX + cardW - inPad, c2Y + rowH, rowH, NativeMethods.Scale(196, _scale), _targetRects);
                LayoutSegmentedRight(cardX + cardW - inPad, c2Y + rowH * 2, rowH, NativeMethods.Scale(156, _scale), _fontRects);

                int swW = NativeMethods.Scale(33, _scale);
                int swH = NativeMethods.Scale(18, _scale);
                _clipSwitchRect = new Rectangle(cardX + cardW - inPad - swW, c2Y + rowH * 3 + (rowH - swH) / 2, swW, swH);
                _fastSwitchRect = new Rectangle(cardX + cardW - inPad - swW, c2Y + rowH * 4 + (rowH - swH) / 2, swW, swH);
            }
            else if (_activeTab == 1)
            {
                RebuildActiveEffortStops(true);
                int subH = NativeMethods.Scale(29, _scale);
                int subPad = NativeMethods.Scale(2, _scale);
                int oneW = (cardW - subPad * 2) / 3;
                for (int i = 0; i < 3; i++)
                {
                    int rx = cardX + subPad + i * oneW;
                    int rw = (i == 2) ? (cardX + cardW - subPad - rx) : oneW;
                    _actionTabRects[i] = new Rectangle(rx, contentTop + subPad, rw, subH - subPad * 2);
                }

                int cardY = contentTop + subH + NativeMethods.Scale(8, _scale);
                int swW = NativeMethods.Scale(33, _scale);
                int swH = NativeMethods.Scale(18, _scale);
                int row1H = NativeMethods.Scale(37, _scale);
                _actionEnableSwitchRect = new Rectangle(cardX + cardW - inPad - swW, cardY + (row1H - swH) / 2, swW, swH);

                int yCursor;
                if (_effortStops.Count > 0)
                {
                    _actionModelBtnRect = LayoutEffortBlock(cardX + inPad, cardY + row1H, innerW);
                    yCursor = (int)_sliderTrackRect.Bottom + NativeMethods.Scale(11, _scale);
                }
                else
                {
                    _actionModelBtnRect = new Rectangle(cardX + inPad, cardY + row1H + NativeMethods.Scale(24, _scale), innerW, NativeMethods.Scale(29, _scale));
                    yCursor = _actionModelBtnRect.Bottom + NativeMethods.Scale(6, _scale);
                }

                // 场景模板 header + inline CRUD action buttons + Model-style dropdown selector
                int tplHdrH = NativeMethods.Scale(24, _scale);
                _templateHeaderRect = new Rectangle(cardX + inPad, yCursor, innerW, tplHdrH);

                string curDraftForLayout;
                if (!_promptDrafts.TryGetValue(_activeActionId, out curDraftForLayout)) curDraftForLayout = _promptBox.Text ?? "";
                string activeTplIdForLayout = ResolveActiveTemplateId(_activeActionId, curDraftForLayout);
                bool isAdHocCustom = string.Equals(activeTplIdForLayout, "custom", StringComparison.Ordinal);
                bool confirmDel = !isAdHocCustom && IsDeleteConfirmActive(activeTplIdForLayout);
                if (!confirmDel && !string.IsNullOrEmpty(_tplDeleteConfirmId)) ClearTemplateDeleteConfirm();

                int actBtnGap = NativeMethods.Scale(4, _scale);
                int rightCursor = cardX + cardW - inPad;
                if (!isAdHocCustom)
                {
                    int delW = NativeMethods.Scale(confirmDel ? 72 : 44, _scale);
                    _tplDelBtnRect = new Rectangle(rightCursor - delW, yCursor, delW, tplHdrH);
                    rightCursor = _tplDelBtnRect.X - actBtnGap;

                    int editW = NativeMethods.Scale(44, _scale);
                    _tplEditBtnRect = new Rectangle(rightCursor - editW, yCursor, editW, tplHdrH);
                    rightCursor = _tplEditBtnRect.X - actBtnGap;
                }
                int addW = NativeMethods.Scale(44, _scale);
                _tplAddBtnRect = new Rectangle(rightCursor - addW, yCursor, addW, tplHdrH);

                yCursor += tplHdrH + NativeMethods.Scale(4, _scale);
                int tplBtnH = NativeMethods.Scale(29, _scale);
                _templateBtnRect = new Rectangle(cardX + inPad, yCursor, innerW, tplBtnH);
                yCursor = _templateBtnRect.Bottom + NativeMethods.Scale(_tplEditMode != 0 ? 6 : 9, _scale);

                if (_tplEditMode != 0)
                {
                    int edH = NativeMethods.Scale(29, _scale);
                    int commitW = NativeMethods.Scale(44, _scale);
                    int cancelW = NativeMethods.Scale(50, _scale);
                    int edGap = NativeMethods.Scale(5, _scale);
                    _tplCommitBtnRect = new Rectangle(cardX + cardW - inPad - commitW, yCursor, commitW, edH);
                    _tplCancelBtnRect = new Rectangle(_tplCommitBtnRect.X - edGap - cancelW, yCursor, cancelW, edH);
                    int frameW = Math.Max(NativeMethods.Scale(110, _scale), _tplCancelBtnRect.X - edGap - (cardX + inPad));
                    _tplNameFrameRect = new Rectangle(cardX + inPad, yCursor, frameW, edH);

                    int tagW = NativeMethods.Scale(40, _scale);
                    int namePadR = NativeMethods.Scale(7, _scale);
                    int tbH = Math.Min(edH - NativeMethods.Scale(6, _scale), Math.Max(NativeMethods.Scale(13, _scale), _inputFont != null ? _inputFont.Height : NativeMethods.Scale(15, _scale)));
                    int tbY = _tplNameFrameRect.Y + (_tplNameFrameRect.Height - tbH) / 2;
                    _tplNameBox.SetBounds(
                        _tplNameFrameRect.X + tagW,
                        tbY,
                        Math.Max(40, _tplNameFrameRect.Width - tagW - namePadR),
                        tbH
                    );
                    yCursor += edH + NativeMethods.Scale(7, _scale);
                }

                int btnH = NativeMethods.Scale(24, _scale);
                if (_tplEditMode == 0)
                {
                    int saveW = NativeMethods.Scale(83, _scale);
                    int resetW = NativeMethods.Scale(72, _scale);
                    _promptSaveBtnRect = new Rectangle(cardX + cardW - inPad - saveW, yCursor, saveW, btnH);
                    _promptResetBtnRect = new Rectangle(_promptSaveBtnRect.X - NativeMethods.Scale(6, _scale) - resetW, yCursor, resetW, btnH);
                }
                else
                {
                    _promptSaveBtnRect = Rectangle.Empty;
                    _promptResetBtnRect = Rectangle.Empty;
                }

                int cardBottom = footY - NativeMethods.Scale(10, _scale);
                int frameY = yCursor + btnH + NativeMethods.Scale(6, _scale);
                int frameH = Math.Max(NativeMethods.Scale(68, _scale), cardBottom - inPad - frameY);
                _promptFrameRect = new Rectangle(cardX + inPad, frameY, innerW, frameH);
                int tbPadX = NativeMethods.Scale(10, _scale);
                int tbPadY = NativeMethods.Scale(9, _scale);
                _promptBox.SetBounds(
                    _promptFrameRect.X + tbPadX,
                    _promptFrameRect.Y + tbPadY,
                    Math.Max(40, _promptFrameRect.Width - tbPadX * 2),
                    Math.Max(24, _promptFrameRect.Height - tbPadY * 2)
                );
            }
            else
            {
                int rowH = NativeMethods.Scale(38, _scale);
                LayoutSegmentedRight(cardX + cardW - inPad, contentTop, rowH, NativeMethods.Scale(186, _scale), _themeRects);
                LayoutSegmentedRight(cardX + cardW - inPad, contentTop + rowH, rowH, NativeMethods.Scale(198, _scale), _maxCharRects);

                int c2Y = contentTop + rowH * 2 + NativeMethods.Scale(12, _scale);
                int btnH = NativeMethods.Scale(24, _scale);
                int saveW = NativeMethods.Scale(46, _scale);
                int resetW = NativeMethods.Scale(72, _scale);
                int hdrY = c2Y + NativeMethods.Scale(10, _scale);
                _excludedSaveBtnRect = new Rectangle(cardX + cardW - inPad - saveW, hdrY, saveW, btnH);
                _excludedResetBtnRect = new Rectangle(_excludedSaveBtnRect.X - NativeMethods.Scale(6, _scale) - resetW, hdrY, resetW, btnH);

                _excludedFrameRect = new Rectangle(cardX + inPad, hdrY + btnH + NativeMethods.Scale(8, _scale), innerW, NativeMethods.Scale(109, _scale));
                int tbPadX = NativeMethods.Scale(10, _scale);
                int tbPadY = NativeMethods.Scale(9, _scale);
                _excludedBox.SetBounds(
                    _excludedFrameRect.X + tbPadX,
                    _excludedFrameRect.Y + tbPadY,
                    Math.Max(40, _excludedFrameRect.Width - tbPadX * 2),
                    Math.Max(24, _excludedFrameRect.Height - tbPadY * 2)
                );
            }

            if (_dropdownOpen)
            {
                Rectangle anchor = (_dropdownKind == 0) ? _globalModelBtnRect : ((_dropdownKind == 1) ? _actionModelBtnRect : _templateBtnRect);
                int rowH = NativeMethods.Scale(28, _scale);
                int maxRows = Math.Min(_dropdownKind == 2 ? 8 : 7, Math.Max(1, _dropdownRows.Count));
                int ddH = maxRows * rowH + NativeMethods.Scale(6, _scale);
                int ddGap = NativeMethods.Scale(4, _scale);
                int availBelow = footY - anchor.Bottom - NativeMethods.Scale(8, _scale);
                int availAbove = anchor.Top - contentTop - NativeMethods.Scale(8, _scale);
                if (_dropdownKind == 2 && availBelow < Math.Min(ddH, rowH * 6) && availAbove > availBelow)
                {
                    int flippedH = Math.Min(ddH, Math.Max(rowH * 3, availAbove));
                    _dropdownRect = new Rectangle(anchor.X, anchor.Top - ddGap - flippedH, anchor.Width, flippedH);
                }
                else
                {
                    if (ddH > availBelow && availBelow >= rowH * 3) ddH = availBelow;
                    _dropdownRect = new Rectangle(anchor.X, anchor.Bottom + ddGap, anchor.Width, ddH);
                }
                int maxScroll = Math.Max(0, _dropdownRows.Count * rowH - (_dropdownRect.Height - NativeMethods.Scale(6, _scale)));
                if (_dropdownScroll > maxScroll) _dropdownScroll = maxScroll;
            }
            else
            {
                _dropdownRect = Rectangle.Empty;
            }

            // Hide child TextBox controls while dropdown overlay is open so Win32 HWNDs never bleed over GDI+ list
            _promptBox.Visible = (_activeTab == 1 && !_dropdownOpen);
            _excludedBox.Visible = (_activeTab == 2 && !_dropdownOpen);
            _tplNameBox.Visible = (_activeTab == 1 && _tplEditMode != 0 && !_dropdownOpen);
            if (_promptBox.Visible) UpdateTextBoxScrollBars(_promptBox);
            if (_excludedBox.Visible) UpdateTextBoxScrollBars(_excludedBox);
        }

        private void LayoutSegmentedRight(int rightX, int rowY, int rowH, int totalW, Rectangle[] outRects)
        {
            int segH = NativeMethods.Scale(26, _scale);
            int pad = NativeMethods.Scale(2, _scale);
            int segX = rightX - totalW;
            int segY = rowY + (rowH - segH) / 2;
            int innerW = totalW - pad * 2;
            int itemW = innerW / outRects.Length;
            for (int i = 0; i < outRects.Length; i++)
            {
                int ix = segX + pad + i * itemW;
                int iw = (i == outRects.Length - 1) ? (rightX - pad - ix) : itemW;
                outRects[i] = new Rectangle(ix, segY + pad, iw, segH - pad * 2);
            }
        }

        private int MapClientXToStop(int x)
        {
            return ReasoningSliderPainter.MapClientXToStop(_sliderTrackRect, _effortStops.Count, x);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_dropdownOpen)
            {
                int rowH = NativeMethods.Scale(28, _scale);
                int maxScroll = Math.Max(0, _dropdownRows.Count * rowH - (_dropdownRect.Height - NativeMethods.Scale(6, _scale)));
                if (maxScroll <= 0) return;
                _dropdownScroll -= (e.Delta > 0 ? rowH : -rowH);
                if (_dropdownScroll < 0) _dropdownScroll = 0;
                if (_dropdownScroll > maxScroll) _dropdownScroll = maxScroll;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_sliderPointerDown)
            {
                if (_effortStops.Count == 0)
                {
                    _sliderPointerDown = false;
                    _draggingSlider = false;
                    Capture = false;
                    Cursor = Cursors.Default;
                    return;
                }
                int idx = MapClientXToStop(e.X);
                if (idx < 0 || idx >= _effortStops.Count) return;
                string nextVal = _effortStops[idx].Id;
                if (!_draggingSlider)
                {
                    if (Math.Abs(e.X - _sliderDownPt.X) >= NativeMethods.Scale(3, _scale) || !string.Equals(_sliderDragValue, nextVal, StringComparison.Ordinal))
                    {
                        _draggingSlider = true;
                        _sliderVelX = 0f;
                        _sliderTargetX = -1f;
                        _sliderLastStamp = Stopwatch.GetTimestamp();
                        if (_sliderAnimTimer != null && !_sliderAnimTimer.Enabled) _sliderAnimTimer.Start();
                    }
                    else
                    {
                        return;
                    }
                }
                _sliderAnimX = ReasoningSliderPainter.ComputeMagneticDragX(_sliderTrackRect, _effortStops.Count, e.X);
                _hoverTag = "slider";
                _hoverRowIdx = idx;
                if (!string.Equals(_sliderDragValue, nextVal, StringComparison.Ordinal))
                {
                    _sliderDragValue = nextVal;
                    _sliderChanged = (idx != _sliderStartIdx);
                }
                Cursor = Cursors.Hand;
                Invalidate();
                return;
            }

            if (!string.IsNullOrEmpty(_tplDeleteConfirmId) && !IsDeleteConfirmActive(_tplDeleteConfirmId))
            {
                ClearTemplateDeleteConfirm();
                ComputeLayout();
                Invalidate();
            }

            string tag = "";
            int rIdx = -1;
            Point pt = e.Location;

            if (_dropdownOpen)
            {
                if (_dropdownRect.Contains(pt))
                {
                    int rowH = NativeMethods.Scale(28, _scale);
                    int idx = (pt.Y - _dropdownRect.Y - NativeMethods.Scale(3, _scale) + _dropdownScroll) / rowH;
                    if (idx >= 0 && idx < _dropdownRows.Count && !_dropdownRows[idx].IsHeader)
                    {
                        tag = "ddrow";
                        rIdx = idx;
                    }
                }
            }
            else
            {
                if (_closeBtnRect.Contains(pt)) tag = "close";
                else if (_previewBtnRect.Contains(pt)) tag = "preview";
                else if (_doneBtnRect.Contains(pt)) tag = "done";
                else
                {
                    for (int i = 0; i < 3; i++) if (_tabRects[i].Contains(pt)) tag = "tab:" + i;
                }

                if (string.IsNullOrEmpty(tag))
                {
                    if (_activeTab == 0)
                    {
                        if (_modelRefreshRect.Contains(pt)) tag = "refresh";
                        else if (_globalModelBtnRect.Contains(pt)) tag = "gmodel";
                        else if (_effortStops.Count >= 2 && _sliderHitRect.Contains(pt)) { tag = "slider"; rIdx = MapClientXToStop(pt.X); }
                        else if (_clipSwitchRect.Contains(pt)) tag = "clip";
                        else if (_fastSwitchRect.Contains(pt)) tag = "fast";
                        else
                        {
                            for (int i = 0; i < _triggerRects.Length; i++) if (_triggerRects[i].Contains(pt)) tag = "trig:" + i;
                            for (int i = 0; i < _targetRects.Length; i++) if (_targetRects[i].Contains(pt)) tag = "targ:" + i;
                            for (int i = 0; i < _fontRects.Length; i++) if (_fontRects[i].Contains(pt)) tag = "font:" + i;
                        }
                    }
                    else if (_activeTab == 1)
                    {
                        for (int i = 0; i < 3; i++) if (_actionTabRects[i].Contains(pt)) tag = "act:" + i;
                        if (_actionEnableSwitchRect.Contains(pt)) tag = "acten";
                        else if (_actionModelBtnRect.Contains(pt)) tag = "amodel";
                        else if (_effortStops.Count >= 2 && _sliderHitRect.Contains(pt)) { tag = "slider"; rIdx = MapClientXToStop(pt.X); }
                        else if (_templateBtnRect.Contains(pt)) tag = "tplbtn";
                        else if (_tplAddBtnRect.Contains(pt)) tag = "tpladd";
                        else if (!_tplEditBtnRect.IsEmpty && _tplEditBtnRect.Contains(pt)) tag = "tpledit";
                        else if (!_tplDelBtnRect.IsEmpty && _tplDelBtnRect.Contains(pt) && _config.GetTemplatesForAction(_activeActionId).Count > 1) tag = "tpldel";
                        else if (_tplEditMode != 0 && _tplCancelBtnRect.Contains(pt)) tag = "tplcancel";
                        else if (_tplEditMode != 0 && _tplCommitBtnRect.Contains(pt)) tag = "tplcommit";
                        else if (!_promptResetBtnRect.IsEmpty && _promptResetBtnRect.Contains(pt)) tag = "preset";
                        else if (!_promptSaveBtnRect.IsEmpty && _promptSaveBtnRect.Contains(pt)) tag = "psave";
                    }
                    else
                    {
                        for (int i = 0; i < _themeRects.Length; i++) if (_themeRects[i].Contains(pt)) tag = "theme:" + i;
                        for (int i = 0; i < _maxCharRects.Length; i++) if (_maxCharRects[i].Contains(pt)) tag = "maxc:" + i;
                        if (_excludedResetBtnRect.Contains(pt)) tag = "ereset";
                        else if (_excludedSaveBtnRect.Contains(pt)) tag = "esave";
                    }
                }
            }

            if (tag != _hoverTag || rIdx != _hoverRowIdx)
            {
                _hoverTag = tag;
                _hoverRowIdx = rIdx;
                Cursor = !string.IsNullOrEmpty(tag) ? Cursors.Hand : Cursors.Default;
                if (tag == "refresh" && Visible && IsHandleCreated)
                {
                    Point anc = PointToScreen(new Point(_modelRefreshRect.X + _modelRefreshRect.Width / 2, _modelRefreshRect.Bottom + NativeMethods.Scale(4, _scale)));
                    _miniTip.ShowTip("刷新模型列表", anc, _palette);
                }
                else if ((tag == "gmodel" || tag == "amodel") && !_dropdownOpen && Visible && IsHandleCreated)
                {
                    var button = tag == "gmodel" ? _globalModelBtnRect : _actionModelBtnRect;
                    string role = tag == "amodel" ? "单独指定模型" : string.IsNullOrEmpty(_config.Model) ? "跟随 DSH 默认" : "插件默认模型";
                    var anchor = PointToScreen(new Point(button.Left + button.Width / 2, button.Bottom));
                    _miniTip.ShowTip(role + " · 点击切换", anchor, _palette);
                }
                else if (tag == "slider" && rIdx >= 0 && rIdx < _effortStops.Count && rIdx != GetActiveEffortIndex(_activeTab == 1) && Visible && IsHandleCreated)
                {
                    Point anc = PointToScreen(ReasoningSliderPainter.GetStopTipAnchorClient(_sliderTrackRect, _effortStops.Count, rIdx, _scale));
                    _miniTip.ShowTip(_effortStops[rIdx].Label, anc, _palette);
                }
                else if (tag == "tplbtn" && Visible && IsHandleCreated)
                {
                    string curD;
                    if (!_promptDrafts.TryGetValue(_activeActionId, out curD)) curD = _promptBox.Text ?? "";
                    var activeTpl = _config.FindTemplate(_activeActionId, ResolveActiveTemplateId(_activeActionId, curD));
                    if (activeTpl != null && !string.IsNullOrWhiteSpace(activeTpl.Description))
                    {
                        Point anc = PointToScreen(new Point(_templateBtnRect.X + _templateBtnRect.Width / 2, _templateBtnRect.Bottom + NativeMethods.Scale(4, _scale)));
                        _miniTip.ShowTip(activeTpl.Description, anc, _palette);
                    }
                    else
                    {
                        _miniTip.HideTip();
                    }
                }
                else
                {
                    _miniTip.HideTip();
                }
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_sliderPointerDown || _draggingSlider) return;
            _miniTip.HideTip();
            if (!string.IsNullOrEmpty(_hoverTag))
            {
                _hoverTag = "";
                _hoverRowIdx = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_sliderPointerDown || _draggingSlider)
            {
                bool wasDragging = _draggingSlider;
                int finalIdx = GetActiveEffortIndex(_sliderForAction);
                bool shouldCommit = _sliderChanged && _sliderStartIdx >= 0 && finalIdx != _sliderStartIdx && !string.IsNullOrEmpty(_sliderDragValue);
                string commitVal = _sliderDragValue;
                bool forAct = _sliderForAction;

                _sliderPointerDown = false;
                _draggingSlider = false;
                Capture = false;
                _sliderChanged = false;
                _sliderDragValue = "";
                _sliderStartIdx = -1;

                if (shouldCommit)
                {
                    if (forAct)
                    {
                        var act = EnsureActionEntry(_activeActionId);
                        act.ReasoningEffort = commitVal;
                        var sub = new Dictionary<string, object> { { "reasoningEffort", commitVal } };
                        var acts = new Dictionary<string, object> { { _activeActionId, sub } };
                        EmitPatch(new Dictionary<string, object> { { "actions", acts } }, "思考强度已更新");
                    }
                    else
                    {
                        _config.ReasoningEffort = commitVal;
                        EmitPatch(new Dictionary<string, object> { { "reasoningEffort", commitVal } }, "思考强度已更新");
                    }
                }

                if (Visible && IsHandleCreated && _effortStops.Count >= 2 && (wasDragging || _sliderPressAnim > 0.02f || _sliderAnimX >= 0f))
                {
                    if (_sliderAnimX < 0f) _sliderAnimX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortStops.Count, finalIdx);
                    _sliderTargetX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortStops.Count, finalIdx);
                    _sliderLastStamp = Stopwatch.GetTimestamp();
                    if (_sliderAnimTimer != null && !_sliderAnimTimer.Enabled) _sliderAnimTimer.Start();
                }
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _miniTip.HideTip();
            Point pt = e.Location;

            if (_dropdownOpen)
            {
                if (_dropdownRect.Contains(pt))
                {
                    int rowH = NativeMethods.Scale(28, _scale);
                    int idx = (pt.Y - _dropdownRect.Y - NativeMethods.Scale(3, _scale) + _dropdownScroll) / rowH;
                    if (idx >= 0 && idx < _dropdownRows.Count && !_dropdownRows[idx].IsHeader)
                    {
                        var row = _dropdownRows[idx];
                        int ddKind = _dropdownKind;
                        _dropdownOpen = false;
                        if (ddKind == 2)
                        {
                            if (row.IsRestoreBuiltins)
                            {
                                HandleRestoreBuiltins();
                                return;
                            }
                            if (!string.IsNullOrEmpty(row.TemplateId) && !string.Equals(row.TemplateId, "custom", StringComparison.Ordinal))
                            {
                                var tpl = _config.FindTemplate(_activeActionId, row.TemplateId);
                                if (tpl != null)
                                {
                                    var entry = EnsureActionEntry(_activeActionId);
                                    entry.TemplateId = tpl.Id;
                                    entry.Prompt = tpl.Prompt;
                                    _promptDrafts[_activeActionId] = tpl.Prompt;
                                    _dirtyPromptActions.Remove(_activeActionId);
                                    _lastInferredTemplateId = tpl.Id;
                                    _tplEditMode = 0;
                                    _tplEditTargetId = "";
                                    ClearTemplateDeleteConfirm();
                                    SyncTextBoxValues();
                                    ComputeLayout();
                                    var sub = new Dictionary<string, object> { { "templateId", tpl.Id }, { "prompt", tpl.Prompt } };
                                    EmitPatch(new Dictionary<string, object> { { "actions", new Dictionary<string, object> { { _activeActionId, sub } } } }, "已切换至「" + tpl.Label + "」");
                                    return;
                                }
                            }
                            ComputeLayout();
                            Invalidate();
                            return;
                        }
                        if (ddKind == 1)
                        {
                            string p = row.IsEmptyDefault ? "" : row.Provider;
                            string m = row.IsEmptyDefault ? "" : row.ModelId;
                            var found = (!string.IsNullOrEmpty(p) && !string.IsNullOrEmpty(m)) ? _catalog.FindModel(p, m) : null;
                            string fastEff = found != null ? EffortLabels.PickFastestEffort(found.Efforts) : "";
                            var entry = EnsureActionEntry(_activeActionId);
                            entry.Provider = p;
                            entry.Model = m;
                            entry.ReasoningEffort = fastEff;
                            var sub = new Dictionary<string, object>
                            {
                                { "provider", p },
                                { "model", m },
                                { "reasoningEffort", fastEff }
                            };
                            EmitPatch(new Dictionary<string, object> { { "actions", new Dictionary<string, object> { { _activeActionId, sub } } } }, "功能模型已更新");
                        }
                        else
                        {
                            string p = row.IsEmptyDefault ? "" : row.Provider;
                            string m = row.IsEmptyDefault ? "" : row.ModelId;
                            string effP = !string.IsNullOrEmpty(p) ? p : _catalog.DefaultProvider;
                            string effM = !string.IsNullOrEmpty(m) ? m : _catalog.DefaultModel;
                            var found = _catalog.FindModel(effP, effM);
                            string fastEff = found != null ? EffortLabels.PickFastestEffort(found.Efforts) : "";
                            _config.Provider = p;
                            _config.Model = m;
                            _config.ReasoningEffort = fastEff;
                            EmitPatch(new Dictionary<string, object>
                            {
                                { "provider", p },
                                { "model", m },
                                { "reasoningEffort", fastEff }
                            }, "默认模型已更新");
                        }
                        ComputeLayout();
                        Invalidate();
                        return;
                    }
                    return;
                }
                _dropdownOpen = false;
                ComputeLayout();
                Invalidate();
                return;
            }

            if (_closeBtnRect.Contains(pt) || _doneBtnRect.Contains(pt))
            {
                CloseWindow();
                return;
            }
            if (_previewBtnRect.Contains(pt))
            {
                if (_onPreview != null) _onPreview(_activeTab == 1 ? _activeActionId : "translate");
                return;
            }
            if (_headerRect.Contains(pt))
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, new IntPtr(NativeMethods.HTCAPTION), IntPtr.Zero);
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                if (_tabRects[i].Contains(pt))
                {
                    if (_activeTab != i)
                    {
                        _activeTab = i;
                        _dropdownOpen = false;
                        _tplEditMode = 0;
                        _tplEditTargetId = "";
                        ClearTemplateDeleteConfirm();
                        ResetSliderAnim(false);
                        SyncTextBoxValues();
                        ComputeLayout();
                        Invalidate();
                    }
                    return;
                }
            }

            if (_activeTab == 0)
            {
                if (_modelRefreshRect.Contains(pt))
                {
                    _awaitingManualModelRefresh = true;
                    if (_onRefreshModelsForce != null) _onRefreshModelsForce();
                    ShowFeedback("正在刷新模型…", Feedback.Pending);
                    return;
                }
                if (_globalModelBtnRect.Contains(pt))
                {
                    _dropdownKind = 0;
                    _dropdownOpen = true;
                    _dropdownScroll = 0;
                    RebuildDropdownRows(false);
                    ComputeLayout();
                    Invalidate();
                    return;
                }
                if (_effortStops.Count >= 2 && _sliderHitRect.Contains(pt))
                {
                    BeginSliderDrag(false, pt.X);
                    return;
                }
                for (int i = 0; i < TriggerIds.Length; i++)
                {
                    if (_triggerRects[i].Contains(pt))
                    {
                        _config.TriggerMode = TriggerIds[i];
                        EmitPatch(new Dictionary<string, object> { { "triggerMode", TriggerIds[i] } }, "触发方式已保存");
                        return;
                    }
                }
                for (int i = 0; i < TargetIds.Length; i++)
                {
                    if (_targetRects[i].Contains(pt))
                    {
                        _config.TranslateTarget = TargetIds[i];
                        EmitPatch(new Dictionary<string, object> { { "translateTarget", TargetIds[i] } }, "翻译目标已保存");
                        return;
                    }
                }
                for (int i = 0; i < FontChoices.Length; i++)
                {
                    if (_fontRects[i].Contains(pt))
                    {
                        _config.FontSize = FontChoices[i];
                        EmitPatch(new Dictionary<string, object> { { "fontSize", FontChoices[i] } }, "字号已保存");
                        return;
                    }
                }
                if (_clipSwitchRect.Contains(pt))
                {
                    _config.ClipboardFallback = !_config.ClipboardFallback;
                    EmitPatch(new Dictionary<string, object> { { "clipboardFallback", _config.ClipboardFallback } }, "剪贴板回退已更新");
                    return;
                }
                if (_fastSwitchRect.Contains(pt))
                {
                    _config.FastMode = !_config.FastMode;
                    EmitPatch(new Dictionary<string, object> { { "fastMode", _config.FastMode } }, _config.FastMode ? "已开启极速响应" : "已关闭极速响应");
                    return;
                }
            }
            else if (_activeTab == 1)
            {
                if (!string.IsNullOrEmpty(_tplDeleteConfirmId) && (_tplDelBtnRect.IsEmpty || !_tplDelBtnRect.Contains(pt)))
                {
                    ClearTemplateDeleteConfirm();
                    ComputeLayout();
                    Invalidate();
                }
                for (int i = 0; i < ActionOrder.Length; i++)
                {
                    if (_actionTabRects[i].Contains(pt))
                    {
                        _activeActionId = ActionOrder[i];
                        _dropdownOpen = false;
                        _tplEditMode = 0;
                        _tplEditTargetId = "";
                        ClearTemplateDeleteConfirm();
                        ResetSliderAnim(false);
                        SyncTextBoxValues();
                        _lastInferredTemplateId = ResolveActiveTemplateId(_activeActionId, _promptBox.Text);
                        ComputeLayout();
                        Invalidate();
                        return;
                    }
                }
                if (_actionEnableSwitchRect.Contains(pt))
                {
                    var entry = EnsureActionEntry(_activeActionId);
                    if (entry.Enabled && CountEnabledActions() <= 1)
                    {
                        ShowFeedback("至少保留一个启用功能", Feedback.Warning);
                        return;
                    }
                    entry.Enabled = !entry.Enabled;
                    var sub = new Dictionary<string, object> { { "enabled", entry.Enabled } };
                    EmitPatch(new Dictionary<string, object> { { "actions", new Dictionary<string, object> { { _activeActionId, sub } } } }, "功能显示已更新");
                    return;
                }
                if (_actionModelBtnRect.Contains(pt))
                {
                    _dropdownKind = 1;
                    _dropdownOpen = true;
                    _dropdownScroll = 0;
                    RebuildDropdownRows(true);
                    ComputeLayout();
                    Invalidate();
                    return;
                }
                if (_effortStops.Count >= 2 && _sliderHitRect.Contains(pt))
                {
                    BeginSliderDrag(true, pt.X);
                    return;
                }
                if (_templateBtnRect.Contains(pt))
                {
                    _dropdownKind = 2;
                    _dropdownOpen = true;
                    _dropdownScroll = 0;
                    RebuildTemplateDropdownRows();
                    ComputeLayout();
                    Invalidate();
                    return;
                }
                if (_tplAddBtnRect.Contains(pt))
                {
                    BeginAddTemplate();
                    return;
                }
                if (!_tplEditBtnRect.IsEmpty && _tplEditBtnRect.Contains(pt))
                {
                    BeginEditTemplate();
                    return;
                }
                if (!_tplDelBtnRect.IsEmpty && _tplDelBtnRect.Contains(pt))
                {
                    HandleDeleteActiveTemplate();
                    return;
                }
                if (_tplEditMode != 0 && _tplCancelBtnRect.Contains(pt))
                {
                    CancelTemplateEditor();
                    return;
                }
                if (_tplEditMode != 0 && _tplCommitBtnRect.Contains(pt))
                {
                    CommitTemplateEditor();
                    return;
                }
                if (!_promptResetBtnRect.IsEmpty && _promptResetBtnRect.Contains(pt))
                {
                    var entry = EnsureActionEntry(_activeActionId);
                    string curD;
                    if (!_promptDrafts.TryGetValue(_activeActionId, out curD)) curD = _promptBox.Text ?? "";
                    string activeId = ResolveActiveTemplateId(_activeActionId, curD);
                    var activeTpl = _config.FindTemplate(_activeActionId, activeId);
                    if (activeTpl != null && activeTpl.IsBuiltin && activeTpl.IsModified)
                    {
                        var factory = _config.FindBuiltInTemplate(_activeActionId, activeTpl.Id);
                        if (factory != null)
                        {
                            for (int i = entry.CustomTemplates.Count - 1; i >= 0; i--)
                            {
                                if (entry.CustomTemplates[i] != null && string.Equals(entry.CustomTemplates[i].Id, factory.Id, StringComparison.Ordinal))
                                {
                                    entry.CustomTemplates.RemoveAt(i);
                                }
                            }
                            entry.TemplateId = factory.Id;
                            entry.Prompt = factory.Prompt;
                            _promptDrafts[_activeActionId] = factory.Prompt;
                            _dirtyPromptActions.Remove(_activeActionId);
                            _lastInferredTemplateId = factory.Id;
                            SyncTextBoxValues();
                            ComputeLayout();
                            EmitPatch(BuildTemplateActionPatch(entry, factory.Id, factory.Prompt), "已恢复内置「" + factory.Label + "」");
                            return;
                        }
                    }

                    // Otherwise restore factory "general" template (un-hiding / removing override if needed)
                    bool touchedBuiltins = false;
                    for (int i = entry.HiddenTemplates.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(entry.HiddenTemplates[i], "general", StringComparison.Ordinal))
                        {
                            entry.HiddenTemplates.RemoveAt(i);
                            touchedBuiltins = true;
                        }
                    }
                    for (int i = entry.CustomTemplates.Count - 1; i >= 0; i--)
                    {
                        if (entry.CustomTemplates[i] != null && string.Equals(entry.CustomTemplates[i].Id, "general", StringComparison.Ordinal))
                        {
                            entry.CustomTemplates.RemoveAt(i);
                            touchedBuiltins = true;
                        }
                    }
                    var genTpl = _config.FindBuiltInTemplate(_activeActionId, "general") ?? _config.FindTemplate(_activeActionId, "general");
                    string defP = genTpl != null
                        ? genTpl.Prompt
                        : (_config.DefaultPrompts.ContainsKey(_activeActionId) ? _config.DefaultPrompts[_activeActionId] : "");
                    entry.TemplateId = "general";
                    entry.Prompt = defP;
                    _promptDrafts[_activeActionId] = defP;
                    _dirtyPromptActions.Remove(_activeActionId);
                    _lastInferredTemplateId = "general";
                    SyncTextBoxValues();
                    ComputeLayout();
                    if (touchedBuiltins)
                    {
                        EmitPatch(BuildTemplateActionPatch(entry, "general", defP), "已恢复通用默认模板");
                    }
                    else
                    {
                        var sub = new Dictionary<string, object> { { "templateId", "general" }, { "prompt", defP } };
                        EmitPatch(new Dictionary<string, object> { { "actions", new Dictionary<string, object> { { _activeActionId, sub } } } }, "已恢复通用默认模板");
                    }
                    return;
                }
                if (!_promptSaveBtnRect.IsEmpty && _promptSaveBtnRect.Contains(pt))
                {
                    string val = HelperConfig.NormalizePrompt(_promptBox.Text ?? "");
                    if (string.IsNullOrEmpty(val))
                    {
                        var list = _config.GetTemplatesForAction(_activeActionId);
                        var fallback = _config.FindTemplate(_activeActionId, "general") ?? (list.Count > 0 ? list[0] : null);
                        string fbId = fallback != null ? fallback.Id : "general";
                        string defP = fallback != null
                            ? fallback.Prompt
                            : (_config.DefaultPrompts.ContainsKey(_activeActionId) ? _config.DefaultPrompts[_activeActionId] : "");
                        var genEntry = EnsureActionEntry(_activeActionId);
                        genEntry.TemplateId = fbId;
                        genEntry.Prompt = defP;
                        _promptDrafts[_activeActionId] = defP;
                        _dirtyPromptActions.Remove(_activeActionId);
                        _lastInferredTemplateId = fbId;
                        SyncTextBoxValues();
                        ComputeLayout();
                        var genSub = new Dictionary<string, object> { { "templateId", fbId }, { "prompt", defP } };
                        EmitPatch(new Dictionary<string, object> { { "actions", new Dictionary<string, object> { { _activeActionId, genSub } } } }, "已恢复默认模板");
                        return;
                    }
                    string tplId = ResolveActiveTemplateId(_activeActionId, val);
                    var entry = EnsureActionEntry(_activeActionId);
                    entry.TemplateId = tplId;
                    entry.Prompt = val;
                    _promptDrafts[_activeActionId] = val;
                    _dirtyPromptActions.Remove(_activeActionId);
                    _lastInferredTemplateId = tplId;
                    ComputeLayout();
                    var sub = new Dictionary<string, object> { { "templateId", tplId }, { "prompt", val } };
                    EmitPatch(new Dictionary<string, object> { { "actions", new Dictionary<string, object> { { _activeActionId, sub } } } }, "提示词已保存");
                    return;
                }
            }
            else
            {
                for (int i = 0; i < ThemeIds.Length; i++)
                {
                    if (_themeRects[i].Contains(pt))
                    {
                        _config.DshThemeMode = ThemeIds[i];
                        _palette = new ThemePalette(_config.ResolveDarkMode());
                        ApplyScaleAndTheme();
                        EmitPatch(new Dictionary<string, object> { { "dshThemeMode", ThemeIds[i] } }, "主题已切换");
                        return;
                    }
                }
                for (int i = 0; i < MaxCharChoices.Length; i++)
                {
                    if (_maxCharRects[i].Contains(pt))
                    {
                        _config.MaxChars = MaxCharChoices[i];
                        EmitPatch(new Dictionary<string, object> { { "maxChars", MaxCharChoices[i] } }, "字数上限已保存");
                        return;
                    }
                }
                if (_excludedResetBtnRect.Contains(pt))
                {
                    _excludedDraft = string.Join(", ", DefaultExcluded);
                    _dirtyExcluded = false;
                    SyncTextBoxValues();
                    EmitPatch(new Dictionary<string, object> { { "excludedApps", DefaultExcluded } }, "已恢复默认黑名单");
                    return;
                }
                if (_excludedSaveBtnRect.Contains(pt))
                {
                    _excludedDraft = _excludedBox.Text ?? "";
                    _dirtyExcluded = false;
                    EmitPatch(new Dictionary<string, object> { { "excludedApps", _excludedDraft } }, "黑名单已保存");
                    return;
                }
            }
        }

        private void BeginSliderDrag(bool forAction, int clientX)
        {
            if (_effortStops.Count < 2) return;
            _sliderStartIdx = GetActiveEffortIndex(forAction);
            int idx = MapClientXToStop(clientX);
            if (idx < 0 || idx >= _effortStops.Count) return;

            _sliderPointerDown = true;
            _sliderDownPt = new Point(clientX, 0);
            _draggingSlider = false;
            _sliderForAction = forAction;
            Capture = true;
            _sliderDragValue = _effortStops[idx].Id;
            _sliderChanged = (idx != _sliderStartIdx);

            if (Visible && IsHandleCreated)
            {
                if (idx != _sliderStartIdx)
                {
                    if (_sliderAnimX < 0f) _sliderAnimX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortStops.Count, _sliderStartIdx);
                    _sliderTargetX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortStops.Count, idx);
                }
                else
                {
                    _sliderAnimX = ReasoningSliderPainter.GetStopX(_sliderTrackRect, _effortStops.Count, idx);
                    _sliderTargetX = _sliderAnimX;
                }
                _sliderLastStamp = Stopwatch.GetTimestamp();
                if (_sliderAnimTimer != null && !_sliderAnimTimer.Enabled) _sliderAnimTimer.Start();
            }
            else
            {
                ResetSliderAnim(false);
            }
            Invalidate();
        }

        private void DrawCentered(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
        {
            using (var br = new SolidBrush(color))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? "", font, br, new RectangleF(rect.X, rect.Y + 0.5f * _scale, rect.Width, rect.Height), sf);
            }
        }

        private int TabBottom { get { return _tabRects[0].Bottom + NativeMethods.Scale(3, _scale); } }
        private int ContentTop { get { return TabBottom + NativeMethods.Scale(10, _scale); } }

        private void DrawCard(Graphics g, Rectangle rect)
        {
            using (var gp = PixelIcons.CreateRoundedRect(rect, 10f * _scale))
            using (var br = new SolidBrush(_palette.Surface))
            using (var pen = new Pen(_palette.Border, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(pen, gp);
            }
        }

        private void DrawSegmented(Graphics g, Rectangle[] rects, string[] labels, int activeIdx, string tagPrefix, Font font)
        {
            if (rects.Length == 0) return;
            if (rects == _tabRects)
            {
                for (int i = 0; i < rects.Length; ++i)
                {
                    var r = rects[i];
                    bool selected = i == activeIdx;
                    if (_hoverTag == tagPrefix + i)
                        PixelIcons.Box(g, r, 7 * _scale, _palette.AccentSoft, Color.Empty);
                    DrawCentered(g, labels[i], font, selected ? _palette.Accent : _palette.TextSecondary, r, StringAlignment.Center);
                    if (selected)
                    {
                        int half = NativeMethods.Scale(23, _scale);
                        int mid = r.Left + r.Width / 2;
                        using (var pen = new Pen(_palette.AccentTrackFill, 2 * _scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(pen, mid - half, TabBottom - _scale, mid + half, TabBottom - _scale);
                    }
                }
                return;
            }
            int pad = NativeMethods.Scale(2, _scale);
            var outer = new Rectangle(rects[0].X - pad, rects[0].Y - pad, rects[rects.Length - 1].Right - rects[0].X + pad * 2, rects[0].Height + pad * 2);
            using (var ogp = PixelIcons.CreateRoundedRect(outer, 7f * _scale))
            using (var obr = new SolidBrush(_palette.SurfaceSubtle))
            using (var open = new Pen(_palette.Border, 1f))
            {
                g.FillPath(obr, ogp);
                g.DrawPath(open, ogp);
            }
            for (int i = 0; i < rects.Length; i++)
            {
                bool active = (i == activeIdx);
                bool hover = (_hoverTag == tagPrefix + i);
                if (active || hover)
                {
                    using (var gp = PixelIcons.CreateRoundedRect(rects[i], 5f * _scale))
                    using (var br = new SolidBrush(active ? _palette.ActivePillBg : _palette.HoverBg))
                    {
                        g.FillPath(br, gp);
                    }
                }
                Color fg = active ? _palette.ActivePillFg : (hover ? _palette.TextPrimary : _palette.TextSecondary);
                DrawCentered(g, labels[i], font, fg, rects[i], StringAlignment.Center);
            }
        }

        private void DrawToggleSwitch(Graphics g, Rectangle rect, bool checkedState, bool disabled)
        {
            Color bg = checkedState
                ? _palette.ActivePillBg
                : _palette.SwitchOff;
            if (disabled) bg = Color.FromArgb(120, bg);
            using (var gp = PixelIcons.CreateRoundedRect(rect, rect.Height / 2f))
            using (var br = new SolidBrush(bg))
            {
                g.FillPath(br, gp);
            }
            int inset = NativeMethods.Scale(2, _scale);
            int thumbSz = rect.Height - inset * 2;
            int tx = checkedState ? (rect.Right - inset - thumbSz) : (rect.X + inset);
            Color thumbCol = checkedState ? _palette.ActivePillFg : _palette.Surface;
            using (var tb = new SolidBrush(thumbCol))
            {
                g.FillEllipse(tb, tx, rect.Y + inset, thumbSz, thumbSz);
            }
        }

        private void DrawSmallButton(Graphics g, Rectangle rect, string text, Font font, bool primary, bool hovered)
        {
            DrawSmallButton(g, rect, text, font, primary, hovered, false, false);
        }

        private void DrawSmallButton(Graphics g, Rectangle rect, string text, Font font, bool primary, bool hovered, bool danger, bool disabled)
        {
            Color bg;
            Color bd;
            Color fg;
            if (disabled)
            {
                bg = _palette.SurfaceSubtle;
                bd = _palette.Separator;
                fg = Color.FromArgb(120, _palette.TextMuted);
            }
            else if (danger)
            {
                bg = ThemePalette.Blend(_palette.Surface, _palette.ErrorFg, hovered ? .16f : .08f);
                bd = ThemePalette.Blend(_palette.Surface, _palette.ErrorFg, .48f);
                fg = _palette.ErrorFg;
            }
            else if (primary)
            {
                bg = hovered ? ThemePalette.Blend(_palette.ActivePillBg, _palette.ActivePillFg, .15f) : _palette.ActivePillBg;
                bd = _palette.ActivePillBg;
                fg = _palette.ActivePillFg;
            }
            else
            {
                bg = hovered ? _palette.HoverBg : _palette.Surface;
                bd = _palette.Border;
                fg = _palette.TextPrimary;
            }
            PixelIcons.Box(g, rect, 8 * _scale, bg, bd);
            DrawCentered(g, text, font, fg, rect, StringAlignment.Center);
        }

        private int ModelCardHeight
        {
            get { return (int)(_sliderTrackRect.IsEmpty ? _sliderReadoutRect.Height :
                _sliderTrackRect.Bottom - _sliderReadoutRect.Top) + NativeMethods.Scale(13, _scale); }
        }

        private Rectangle LayoutEffortBlock(int x, int y, int width)
        {
            _sliderReadoutRect = new Rectangle(x, y, width, NativeMethods.Scale(ReasoningSliderPainter.ReadoutHeightDip, _scale));
            if (_effortStops.Count > 0)
            {
                int top = _sliderReadoutRect.Bottom + NativeMethods.Scale(ReasoningSliderPainter.TrackGapDip, _scale);
                _sliderTrackRect = new RectangleF(x, top, width, NativeMethods.Scale(ReasoningSliderPainter.TrackHeightDip, _scale));
                if (_effortStops.Count > 1)
                    _sliderHitRect = Rectangle.Inflate(Rectangle.Round(_sliderTrackRect), 0, NativeMethods.Scale(3, _scale));
            }
            return ReasoningSliderPainter.ModelButton(_sliderReadoutRect, _scale);
        }

        private void DrawEffortSliderBlock(Graphics g, bool forAction, string model)
        {
            int activeIdx = GetActiveEffortIndex(forAction);
            int hoverIdx = (_hoverTag == "slider") ? _hoverRowIdx : -1;
            bool isActive = (_sliderForAction == forAction);
            float animX = (isActive && (_draggingSlider || (_sliderAnimTimer != null && _sliderAnimTimer.Enabled))) ? _sliderAnimX : -1f;
            float press = isActive ? _sliderPressAnim : 0f;
            ReasoningSliderPainter.Draw(
                g,
                _sliderReadoutRect,
                _sliderTrackRect,
                _effortStops,
                activeIdx,
                hoverIdx,
                _draggingSlider && isActive,
                animX,
                _palette,
                _scale,
                press, model, _hoverTag == (forAction ? "amodel" : "gmodel"),
                _dropdownOpen && _dropdownKind == (forAction ? 1 : 0)
            );
        }

        private void DrawModelButton(Graphics g, Rectangle rect, string text, bool hovered, bool open, Font font)
        {
            using (var gp = PixelIcons.CreateRoundedRect(rect, 7f * _scale))
            using (var bg = new SolidBrush(hovered ? _palette.HoverBg : _palette.Surface))
            using (var pen = new Pen(open ? _palette.Accent : _palette.Border, 1f))
            {
                g.FillPath(bg, gp);
                g.DrawPath(pen, gp);
            }
            var tRect = new RectangleF(rect.X + NativeMethods.Scale(10, _scale), rect.Y, rect.Width - NativeMethods.Scale(30, _scale), rect.Height);
            DrawCentered(g, text, font, _palette.TextPrimary, tRect, StringAlignment.Near);
            int cSz = NativeMethods.Scale(16, _scale);
            PixelIcons.DrawChevronDown(g, new Rectangle(rect.Right - cSz - NativeMethods.Scale(9, _scale), rect.Y + (rect.Height - cSz) / 2, cSz, cSz), _palette.PixelInk);
        }

        public void RenderToGraphics(Graphics g)
        {
            PaintContent(g);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintContent(e.Graphics);
        }

        private void PaintContent(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(_palette.Surface);
            using (var bg = new SolidBrush(_palette.SurfaceSubtle))
                g.FillRectangle(bg, 0, TabBottom, Width, Height - NativeMethods.Scale(48, _scale) - TabBottom);

            int pad = NativeMethods.Scale(13, _scale);
            int inPad = NativeMethods.Scale(12, _scale);
            int cardX = pad;
            int cardW = Width - pad * 2;
            int footH = NativeMethods.Scale(48, _scale);
            int footY = Height - footH;
            int contentTop = ContentTop;

            using (var tabFont = new Font(NativeMethods.UiFontName, 12.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var rowFont = new Font(NativeMethods.UiFontName, 12.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var labelFont = new Font(NativeMethods.UiFontName, 12.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var valueFont = new Font(NativeMethods.UiFontName, 12.5f * _scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var subFont = new Font(NativeMethods.UiFontName, 11.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var sepPen = new Pen(_palette.Separator, 1f))
            {
                // Branded header
                int whaleSz = NativeMethods.Scale(20, _scale);
                int badge = NativeMethods.Scale(27, _scale);
                var logo = new Rectangle(pad, (_headerRect.Height - badge) / 2, badge, badge);
                PixelIcons.Box(g, logo, 10 * _scale, _palette.AccentSoft, Color.Empty);
                PixelIcons.DrawWhale(g, new Rectangle(pad + (badge - whaleSz) / 2, (_headerRect.Height - whaleSz) / 2,
                    whaleSz, whaleSz), _palette.Accent, _palette.AccentTrackFill);
                using (var heading = new Font(NativeMethods.UiFontName, 14 * _scale, FontStyle.Bold, GraphicsUnit.Pixel))
                    DrawCentered(g, "划词工具", heading, _palette.TextPrimary, new RectangleF(logo.Right + 8 * _scale, 0,
                        Width / 2, _headerRect.Height), StringAlignment.Near);

                if (_hoverTag == "close")
                {
                    using (var gp = PixelIcons.CreateRoundedRect(_closeBtnRect, 6f * _scale))
                    using (var br = new SolidBrush(_palette.HoverBg))
                    {
                        g.FillPath(br, gp);
                    }
                }
                int clsSz = NativeMethods.Scale(17, _scale);
                PixelIcons.DrawClose(g, new Rectangle(_closeBtnRect.X + (_closeBtnRect.Width - clsSz) / 2, _closeBtnRect.Y + (_closeBtnRect.Height - clsSz) / 2, clsSz, clsSz),
                    _hoverTag == "close" ? _palette.PixelInk : _palette.PixelMuted);
                g.DrawLine(sepPen, 0, TabBottom, Width, TabBottom);

                // Top 3 tabs
                DrawSegmented(g, _tabRects, new string[] { "基础设置", "AI 功能", "外观与排除" }, _activeTab, "tab:", tabFont);

                if (_activeTab == 0)
                {
                    // Model and optional reasoning effort
                    int c1H = ModelCardHeight;
                    var c1 = new Rectangle(cardX, contentTop, cardW, c1H);
                    DrawCard(g, c1);

                    if (_hoverTag == "refresh")
                    {
                        using (var gp = PixelIcons.CreateRoundedRect(_modelRefreshRect, 5f * _scale))
                        using (var br = new SolidBrush(_palette.HoverBg)) g.FillPath(br, gp);
                    }
                    int rfSz = NativeMethods.Scale(16, _scale);
                    PixelIcons.DrawRefresh(g, new Rectangle(_modelRefreshRect.X + (_modelRefreshRect.Width - rfSz) / 2, _modelRefreshRect.Y + (_modelRefreshRect.Height - rfSz) / 2, rfSz, rfSz),
                        _hoverTag == "refresh" ? _palette.PixelInk : _palette.PixelMuted);

                    string gDisplay;
                    var gFound = ResolveGlobalCatalogModel();
                    if (string.IsNullOrEmpty(_config.Provider) || string.IsNullOrEmpty(_config.Model))
                    {
                        string defName = gFound != null ? gFound.Name : _catalog.ResolveDisplayName(_catalog.DefaultProvider, _catalog.DefaultModel);
                        gDisplay = !string.IsNullOrEmpty(defName) ? defName : "跟随 DSH 默认模型";
                    }
                    else
                    {
                        gDisplay = gFound != null ? gFound.Name : _config.Model;
                    }
                    DrawEffortSliderBlock(g, false, gDisplay);

                    // Card 2: Trigger, Target, Font, Switches
                    int c2Y = contentTop + c1H + NativeMethods.Scale(10, _scale);
                    int rowH = NativeMethods.Scale(42, _scale);
                    var c2 = new Rectangle(cardX, c2Y, cardW, rowH * 5);
                    DrawCard(g, c2);

                    string[] rowTitles = new string[] { "划词触发", "翻译目标", "结果字号", "使用剪贴板兼容取词", "精简回答" };
                    for (int i = 0; i < 5; i++)
                    {
                        int ry = c2Y + i * rowH;
                        if (i > 0) g.DrawLine(sepPen, cardX + inPad, ry, cardX + cardW - inPad, ry);
                        DrawCentered(g, rowTitles[i], rowFont, _palette.TextPrimary,
                            new RectangleF(cardX + inPad, ry, NativeMethods.Scale(140, _scale), rowH),
                            StringAlignment.Near);
                    }

                    int trigIdx = Math.Max(0, Array.IndexOf(TriggerIds, _config.TriggerMode));
                    int targIdx = Math.Max(0, Array.IndexOf(TargetIds, _config.TranslateTarget));
                    int fontIdx = Array.IndexOf(FontChoices, _config.FontSize);
                    if (fontIdx < 0) fontIdx = 1;

                    DrawSegmented(g, _triggerRects, TriggerLabels, trigIdx, "trig:", subFont);
                    DrawSegmented(g, _targetRects, TargetLabels, targIdx, "targ:", subFont);
                    DrawSegmented(g, _fontRects, new string[] { "12", "13", "14", "15" }, fontIdx, "font:", subFont);
                    DrawToggleSwitch(g, _clipSwitchRect, _config.ClipboardFallback, false);
                    DrawToggleSwitch(g, _fastSwitchRect, _config.FastMode, false);

                    // Bottom shortcut & status hint card aligned to Y=512 (matching Tab 1/Tab 2 bottom edge)
                    int hintY = c2.Bottom + NativeMethods.Scale(10, _scale);
                    int hintH = footY - NativeMethods.Scale(10, _scale) - hintY;
                    if (hintH >= NativeMethods.Scale(36, _scale))
                    {
                        var hRect = new Rectangle(cardX, hintY, cardW, hintH);
                        PixelIcons.Box(g, hRect, 10 * _scale, _palette.AccentSoft, Color.Empty);
                        int hLineH = NativeMethods.Scale(19, _scale);
                        int hStartY = hRect.Y + (hRect.Height - hLineH * 2) / 2;
                        DrawCentered(g, "点击浮条右侧箭头，可临时切换模型和思考强度。", subFont, _palette.TextSecondary,
                            new RectangleF(hRect.X + inPad, hStartY, hRect.Width - inPad * 2, hLineH), StringAlignment.Near);
                        DrawCentered(g, "按 Esc 关闭结果窗。未置顶时，点击窗外也能关闭。", subFont, _palette.TextMuted,
                            new RectangleF(hRect.X + inPad, hStartY + hLineH, hRect.Width - inPad * 2, hLineH), StringAlignment.Near);
                    }
                }
                else if (_activeTab == 1)
                {
                    int actIdx = Math.Max(0, Array.IndexOf(ActionOrder, _activeActionId));
                    DrawSegmented(g, _actionTabRects, ActionNames, actIdx, "act:", labelFont);

                    int cardY = _actionTabRects[0].Bottom + NativeMethods.Scale(10, _scale);
                    int cardBottom = footY - NativeMethods.Scale(10, _scale);
                    DrawCard(g, new Rectangle(cardX, cardY, cardW, cardBottom - cardY));

                    var entry = GetActionEntry(_activeActionId);
                    int row1H = NativeMethods.Scale(37, _scale);
                    DrawCentered(g, "在划词浮条中显示", rowFont, _palette.TextPrimary,
                        new RectangleF(cardX + inPad, cardY, NativeMethods.Scale(180, _scale), row1H),
                        StringAlignment.Near);
                    bool lockDisable = entry.Enabled && CountEnabledActions() <= 1;
                    DrawToggleSwitch(g, _actionEnableSwitchRect, entry.Enabled, lockDisable);
                    g.DrawLine(sepPen, cardX + inPad, cardY + row1H, cardX + cardW - inPad, cardY + row1H);

                    string aDisplay = "使用全局默认模型";
                    if (!string.IsNullOrEmpty(entry.Provider) && !string.IsNullOrEmpty(entry.Model))
                    {
                        var found = _catalog.FindModel(entry.Provider, entry.Model);
                        aDisplay = found != null ? found.Name : entry.Model;
                    }
                    if (_effortStops.Count > 0)
                        DrawEffortSliderBlock(g, true, aDisplay);
                    else
                    {
                        DrawCentered(g, "单独指定模型", labelFont, _palette.TextMuted,
                            new RectangleF(cardX + inPad, cardY + row1H, cardW - inPad * 2, NativeMethods.Scale(26, _scale)),
                            StringAlignment.Near);
                        DrawModelButton(g, _actionModelBtnRect, aDisplay, _hoverTag == "amodel", _dropdownOpen && _dropdownKind == 1, rowFont);
                    }

                    // 场景模板 header + inline Add / Edit / Delete buttons + Model-style dropdown
                    string curDraft;
                    if (!_promptDrafts.TryGetValue(_activeActionId, out curDraft)) curDraft = _promptBox.Text ?? "";
                    string activeTplId = ResolveActiveTemplateId(_activeActionId, curDraft);
                    var activeTpl = _config.FindTemplate(_activeActionId, activeTplId);
                    var templates = _config.GetTemplatesForAction(_activeActionId);
                    bool canDelete = templates.Count > 1;
                    bool confirmDel = activeTpl != null && IsDeleteConfirmActive(activeTpl.Id);

                    DrawCentered(g, "场景模板", labelFont, _palette.TextMuted,
                        new RectangleF(_templateHeaderRect.X, _templateHeaderRect.Y, NativeMethods.Scale(65, _scale), _templateHeaderRect.Height),
                        StringAlignment.Near);

                    if (activeTpl == null && _tplEditMode == 0)
                    {
                        var badgeRect = new Rectangle(
                            _templateHeaderRect.X + NativeMethods.Scale(62, _scale),
                            _templateHeaderRect.Y + NativeMethods.Scale(2, _scale),
                            NativeMethods.Scale(46, _scale),
                            NativeMethods.Scale(16, _scale)
                        );
                        using (var bgp = PixelIcons.CreateRoundedRect(badgeRect, 8f * _scale))
                        using (var bbr = new SolidBrush(_palette.SurfaceSubtle))
                        using (var bpen = new Pen(_palette.Border, 1f))
                        {
                            g.FillPath(bbr, bgp);
                            g.DrawPath(bpen, bgp);
                        }
                        DrawCentered(g, "未保存", subFont, _palette.TextSecondary, badgeRect, StringAlignment.Center);
                    }

                    DrawSmallButton(g, _tplAddBtnRect, "新增", subFont, _tplEditMode == 1, _hoverTag == "tpladd");
                    if (!_tplEditBtnRect.IsEmpty)
                    {
                        DrawSmallButton(g, _tplEditBtnRect, "修改", subFont, _tplEditMode == 2, _hoverTag == "tpledit");
                    }
                    if (!_tplDelBtnRect.IsEmpty)
                    {
                        DrawSmallButton(
                            g,
                            _tplDelBtnRect,
                            confirmDel ? "确认删除" : "删除",
                            subFont,
                            false,
                            _hoverTag == "tpldel",
                            confirmDel,
                            !canDelete
                        );
                    }

                    string tplDisplay;
                    if (activeTpl == null)
                    {
                        tplDisplay = "自定义提示词（未保存）";
                    }
                    else if (activeTpl.IsModified)
                    {
                        tplDisplay = activeTpl.Label + " · 已修改";
                    }
                    else if (activeTpl.IsCustom)
                    {
                        tplDisplay = activeTpl.Label + " · 自定义";
                    }
                    else
                    {
                        tplDisplay = activeTpl.Label;
                    }
                    DrawModelButton(g, _templateBtnRect, tplDisplay, _hoverTag == "tplbtn", _dropdownOpen && _dropdownKind == 2, rowFont);

                    if (_tplEditMode != 0 && !_tplNameFrameRect.IsEmpty)
                    {
                        using (var ngp = PixelIcons.CreateRoundedRect(_tplNameFrameRect, 7f * _scale))
                        using (var nbg = new SolidBrush(_palette.Surface))
                        using (var npen = new Pen(_tplNameBox.Focused ? _palette.Accent : _palette.Border, 1f))
                        {
                            g.FillPath(nbg, ngp);
                            g.DrawPath(npen, ngp);
                        }
                        var tagRect = new Rectangle(
                            _tplNameFrameRect.X + NativeMethods.Scale(4, _scale),
                            _tplNameFrameRect.Y + NativeMethods.Scale(5, _scale),
                            NativeMethods.Scale(30, _scale),
                            _tplNameFrameRect.Height - NativeMethods.Scale(10, _scale)
                        );
                        using (var tgp = PixelIcons.CreateRoundedRect(tagRect, 4f * _scale))
                        using (var tbr = new SolidBrush(_palette.SurfaceSubtle))
                        {
                            g.FillPath(tbr, tgp);
                        }
                        DrawCentered(g, _tplEditMode == 1 ? "新建" : "修改", subFont, _palette.TextSecondary, tagRect, StringAlignment.Center);
                        DrawSmallButton(g, _tplCancelBtnRect, "取消", subFont, false, _hoverTag == "tplcancel");
                        DrawSmallButton(g, _tplCommitBtnRect, "保存", subFont, true, _hoverTag == "tplcommit");
                    }

                    int promptHdrY = _promptFrameRect.Y - NativeMethods.Scale(30, _scale);
                    int promptHdrH = NativeMethods.Scale(24, _scale);
                    DrawCentered(g, "系统提示词", labelFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, promptHdrY, NativeMethods.Scale(96, _scale), promptHdrH),
                        StringAlignment.Near);
                    if (_tplEditMode == 0)
                    {
                        DrawSmallButton(g, _promptResetBtnRect, "恢复默认", subFont, false, _hoverTag == "preset");
                        DrawSmallButton(g, _promptSaveBtnRect, "保存提示词", subFont, true, _hoverTag == "psave");
                    }
                    else
                    {
                        DrawCentered(g, "输入名称并编辑正文后点击「保存」", subFont, _palette.TextMuted,
                            new RectangleF(cardX + inPad + NativeMethods.Scale(80, _scale), promptHdrY, cardW - inPad * 2 - NativeMethods.Scale(80, _scale), promptHdrH),
                            StringAlignment.Far);
                    }

                    using (var gp = PixelIcons.CreateRoundedRect(_promptFrameRect, 7f * _scale))
                    using (var bg = new SolidBrush(_palette.SurfaceSubtle))
                    using (var pen = new Pen(_promptBox.Focused ? _palette.Accent : _palette.Border, 1f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(pen, gp);
                    }
                }
                else
                {
                    int rowH = NativeMethods.Scale(38, _scale);
                    DrawCard(g, new Rectangle(cardX, contentTop, cardW, rowH * 2));
                    DrawCentered(g, "外观主题", rowFont, _palette.TextPrimary, new RectangleF(cardX + inPad, contentTop, NativeMethods.Scale(120, _scale), rowH), StringAlignment.Near);
                    g.DrawLine(sepPen, cardX + inPad, contentTop + rowH, cardX + cardW - inPad, contentTop + rowH);
                    DrawCentered(g, "最大划词字数", rowFont, _palette.TextPrimary, new RectangleF(cardX + inPad, contentTop + rowH, NativeMethods.Scale(120, _scale), rowH), StringAlignment.Near);

                    int thIdx = Math.Max(0, Array.IndexOf(ThemeIds, _config.DshThemeMode));
                    int mcIdx = Array.IndexOf(MaxCharChoices, _config.MaxChars);
                    DrawSegmented(g, _themeRects, ThemeLabels, thIdx, "theme:", subFont);
                    DrawSegmented(g, _maxCharRects, new string[] { "2K", "4K", "8K", "16K" }, mcIdx, "maxc:", subFont);

                    int c2Y = contentTop + rowH * 2 + NativeMethods.Scale(12, _scale);
                    int c2H = NativeMethods.Scale(193, _scale);
                    DrawCard(g, new Rectangle(cardX, c2Y, cardW, c2H));
                    DrawCentered(g, "排除应用", labelFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, _excludedSaveBtnRect.Y, NativeMethods.Scale(190, _scale), _excludedSaveBtnRect.Height),
                        StringAlignment.Near);
                    DrawSmallButton(g, _excludedResetBtnRect, "恢复默认", subFont, false, _hoverTag == "ereset");
                    DrawSmallButton(g, _excludedSaveBtnRect, "保存", subFont, true, _hoverTag == "esave");

                    using (var gp = PixelIcons.CreateRoundedRect(_excludedFrameRect, 7f * _scale))
                    using (var bg = new SolidBrush(_palette.SurfaceSubtle))
                    using (var pen = new Pen(_excludedBox.Focused ? _palette.Accent : _palette.Border, 1f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(pen, gp);
                    }
                    DrawCentered(g, "输入进程名，如 mstsc.exe。用逗号或换行分隔。", subFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, _excludedFrameRect.Bottom + NativeMethods.Scale(7, _scale), cardW - inPad * 2, NativeMethods.Scale(16, _scale)),
                        StringAlignment.Near);

                    // Conversation retention
                    int pY = c2Y + c2H + NativeMethods.Scale(12, _scale);
                    int pH = footY - NativeMethods.Scale(10, _scale) - pY;
                    var pRect = new Rectangle(cardX, pY, cardW, Math.Max(NativeMethods.Scale(64, _scale), pH));
                    PixelIcons.Box(g, pRect, 10 * _scale, _palette.AccentSoft, Color.Empty);
                    int lineH = NativeMethods.Scale(24, _scale);
                    int startLy = pRect.Y + (pRect.Height - lineH * 3) / 2;
                    DrawCentered(g, "对话保存与隐私", valueFont, _palette.TextSecondary,
                        new RectangleF(pRect.X + inPad, startLy, pRect.Width - inPad * 2, lineH), StringAlignment.Near);
                    DrawCentered(g, "追问记录仅保留在结果窗中，关闭后会清除。", subFont, _palette.TextMuted,
                        new RectangleF(pRect.X + inPad, startLy + lineH, pRect.Width - inPad * 2, lineH), StringAlignment.Near);
                    DrawCentered(g, "如需继续对话，可在关闭前选择「保存到 DSH」。", subFont, _palette.TextMuted,
                        new RectangleF(pRect.X + inPad, startLy + lineH * 2, pRect.Width - inPad * 2, lineH), StringAlignment.Near);
                }

                // Footer
                g.DrawLine(sepPen, 0, footY, Width, footY);
                bool saved = _toastActive && _feedback == Feedback.Saved;
                bool warning = _toastActive && _feedback == Feedback.Warning;
                string footMsg = _toastActive ? (saved ? "✓ " : warning ? "!  " : "") + _toastText : "自动同步至 DSH";
                DrawCentered(g, footMsg, subFont, warning ? _palette.ErrorFg : saved ? _palette.SuccessFg : _palette.TextMuted,
                    new RectangleF(pad, footY, _previewBtnRect.X - pad - NativeMethods.Scale(8, _scale), footH),
                    StringAlignment.Near);
                DrawSmallButton(g, _previewBtnRect, "预览结果窗", rowFont, false, _hoverTag == "preview");
                DrawSmallButton(g, _doneBtnRect, "完成", rowFont, true, _hoverTag == "done");

                // Inline overlay dropdown list (painted last so it always sits cleanly on top)
                if (_dropdownOpen && !_dropdownRect.IsEmpty)
                {
                    using (var scrim = new SolidBrush(Color.FromArgb(_palette.Dark ? 128 : 152, _palette.Surface)))
                    {
                        g.FillRectangle(scrim, 1, contentTop - NativeMethods.Scale(4, _scale), Width - 2, footY - (contentTop - NativeMethods.Scale(4, _scale)));
                    }
                    var shOuter = new Rectangle(_dropdownRect.X - NativeMethods.Scale(3, _scale), _dropdownRect.Y + NativeMethods.Scale(4, _scale), _dropdownRect.Width + NativeMethods.Scale(6, _scale), _dropdownRect.Height + NativeMethods.Scale(6, _scale));
                    var shInner = new Rectangle(_dropdownRect.X - 1, _dropdownRect.Y + NativeMethods.Scale(2, _scale), _dropdownRect.Width + 2, _dropdownRect.Height + 3);
                    using (var sgp1 = PixelIcons.CreateRoundedRect(shOuter, 10f * _scale))
                    using (var sbr1 = new SolidBrush(Color.FromArgb(_palette.Dark ? 65 : 18, 0, 0, 0)))
                    using (var sgp2 = PixelIcons.CreateRoundedRect(shInner, 8f * _scale))
                    using (var sbr2 = new SolidBrush(Color.FromArgb(_palette.Dark ? 95 : 28, 0, 0, 0)))
                    {
                        g.FillPath(sbr1, sgp1);
                        g.FillPath(sbr2, sgp2);
                    }
                    using (var gp = PixelIcons.CreateRoundedRect(_dropdownRect, 8f * _scale))
                    using (var bg = new SolidBrush(_palette.Surface))
                    using (var pen = new Pen(_palette.Border, 1f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(pen, gp);
                    }

                    string curP = (_dropdownKind == 1) ? GetActionEntry(_activeActionId).Provider : _config.Provider;
                    string curM = (_dropdownKind == 1) ? GetActionEntry(_activeActionId).Model : _config.Model;
                    string curTplId = "";
                    if (_dropdownKind == 2)
                    {
                        string ddDraft;
                        if (!_promptDrafts.TryGetValue(_activeActionId, out ddDraft)) ddDraft = _promptBox.Text ?? "";
                        curTplId = ResolveActiveTemplateId(_activeActionId, ddDraft);
                    }

                    var clip = g.Save();
                    g.SetClip(new Rectangle(_dropdownRect.X + 1, _dropdownRect.Y + 1, _dropdownRect.Width - 2, _dropdownRect.Height - 2));
                    try
                    {
                        int rowH = NativeMethods.Scale(28, _scale);
                        int contentH = _dropdownRows.Count * rowH;
                        int viewH = _dropdownRect.Height - NativeMethods.Scale(6, _scale);
                        bool hasScroll = contentH > viewH;
                        int sbW = NativeMethods.Scale(3, _scale);
                        int topY = _dropdownRect.Y + NativeMethods.Scale(3, _scale) - _dropdownScroll;
                        for (int i = 0; i < _dropdownRows.Count; i++)
                        {
                            int ry = topY + i * rowH;
                            if (ry + rowH <= _dropdownRect.Y + 2 || ry >= _dropdownRect.Bottom - 2) continue;
                            var row = _dropdownRows[i];
                            var rr = new Rectangle(_dropdownRect.X + NativeMethods.Scale(4, _scale), ry, _dropdownRect.Width - NativeMethods.Scale(8, _scale), rowH);
                            if (row.IsHeader)
                            {
                                DrawCentered(g, row.Label, subFont, _palette.TextMuted,
                                    new RectangleF(rr.X + NativeMethods.Scale(7, _scale), rr.Y, rr.Width - 12, rr.Height),
                                    StringAlignment.Near);
                                continue;
                            }
                            if (row.IsRestoreBuiltins && ry > _dropdownRect.Y + NativeMethods.Scale(4, _scale) && ry < _dropdownRect.Bottom - NativeMethods.Scale(6, _scale))
                            {
                                g.DrawLine(sepPen, rr.X + NativeMethods.Scale(6, _scale), rr.Y, rr.Right - NativeMethods.Scale(6, _scale), rr.Y);
                            }
                            bool sel;
                            if (_dropdownKind == 2)
                            {
                                sel = !row.IsRestoreBuiltins && !string.IsNullOrEmpty(row.TemplateId)
                                    && string.Equals(row.TemplateId, curTplId, StringComparison.Ordinal);
                            }
                            else
                            {
                                sel = row.IsEmptyDefault
                                    ? (string.IsNullOrEmpty(curP) && string.IsNullOrEmpty(curM))
                                    : (string.Equals(row.Provider, curP, StringComparison.Ordinal) && string.Equals(row.ModelId, curM, StringComparison.Ordinal));
                            }
                            bool hov = (_hoverTag == "ddrow" && _hoverRowIdx == i);
                            if (hov || sel)
                            {
                                using (var rgp = PixelIcons.CreateRoundedRect(rr, 5f * _scale))
                                using (var rbr = new SolidBrush(hov ? _palette.HoverBg : _palette.AccentSoft))
                                {
                                    g.FillPath(rbr, rgp);
                                }
                            }
                            int rightPad = NativeMethods.Scale(8, _scale) + (hasScroll ? (sbW + NativeMethods.Scale(3, _scale)) : 0);
                            int chkSz = NativeMethods.Scale(16, _scale);
                            if (sel)
                            {
                                PixelIcons.DrawCheck(g, new Rectangle(rr.Right - rightPad - chkSz + NativeMethods.Scale(2, _scale), rr.Y + (rr.Height - chkSz) / 2, chkSz, chkSz), _palette.Accent);
                                rightPad += chkSz + NativeMethods.Scale(4, _scale);
                            }
                            if (!string.IsNullOrEmpty(row.Badge))
                            {
                                int bw = NativeMethods.Scale(row.Badge.Length >= 4 ? 58 : 46, _scale);
                                DrawCentered(g, row.Badge, subFont, row.IsRestoreBuiltins ? _palette.Accent : _palette.TextMuted,
                                    new RectangleF(rr.Right - rightPad - bw, rr.Y, bw, rr.Height), StringAlignment.Far);
                                rightPad += bw + NativeMethods.Scale(4, _scale);
                            }
                            Color rowFg = row.IsRestoreBuiltins
                                ? _palette.Accent
                                : (sel ? _palette.TextPrimary : _palette.TextSecondary);
                            DrawCentered(g, row.Label, rowFont, rowFg,
                                new RectangleF(rr.X + NativeMethods.Scale(8, _scale), rr.Y, Math.Max(40, rr.Width - rightPad - NativeMethods.Scale(8, _scale)), rr.Height),
                                StringAlignment.Near);
                        }

                        // Subtle rounded scrollbar thumb when list overflows
                        if (hasScroll)
                        {
                            int sbInset = NativeMethods.Scale(5, _scale);
                            int trackH = Math.Max(12, _dropdownRect.Height - sbInset * 2);
                            int thH = Math.Max(NativeMethods.Scale(18, _scale), trackH * viewH / contentH);
                            int thY = _dropdownRect.Y + sbInset + (_dropdownScroll * (trackH - thH)) / Math.Max(1, contentH - viewH);
                            using (var sgp = PixelIcons.CreateRoundedRect(new RectangleF(_dropdownRect.Right - sbW - NativeMethods.Scale(3, _scale), thY, sbW, thH), sbW / 2f))
                            using (var sbb = new SolidBrush(_palette.Border))
                            {
                                g.FillPath(sbb, sgp);
                            }
                        }
                    }
                    finally
                    {
                        g.Restore(clip);
                    }
                }
            }

            using (var borderPen = new Pen(_palette.Border, 1f))
            {
                g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
            }
        }

        public void CloseWindow()
        {
            if (_closing) return;
            _closing = true;
            try { if (_toastTimer != null) { _toastTimer.Stop(); } } catch { }
            try { if (_sliderAnimTimer != null) { _sliderAnimTimer.Stop(); } } catch { }
            try { if (_miniTip != null) _miniTip.HideTip(); } catch { }
            NotifyClosedOnce();
            try { Hide(); } catch { }
            try { Close(); } catch { }
            try { Dispose(); } catch { }
        }
    }
}
