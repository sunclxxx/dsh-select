using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DshSelect
{
    internal sealed class DshSelectAppContext : ApplicationContext
    {
        private readonly int _parentPid;
        private readonly HelperConfig _config = new HelperConfig();
        private readonly ModelCatalogCache _catalog = new ModelCatalogCache();
        private readonly Form _marshalHost;
        private readonly ShortcutBindings _shortcuts;
        private SelectionOrigin _origin;
        private string _sourceApp = "";
        private readonly SelectionToolbarForm _toolbar;
        private SettingsWindowForm _settingsWindow;
        private readonly List<ResultWindowForm> _resultWindows = new List<ResultWindowForm>();
        private readonly Dictionary<string, ResultWindowForm> _windowsByRequest = new Dictionary<string, ResultWindowForm>();
        private readonly Dictionary<string, List<Dictionary<string, object>>> _opening =
            new Dictionary<string, List<Dictionary<string, object>>>();
        private readonly System.Windows.Forms.Timer _idleTrim = new System.Windows.Forms.Timer { Interval = 90000 };
        private readonly object _stdoutLock = new object();
        private readonly StreamWriter _stdoutWriter;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        private NativeMethods.LowLevelMouseProc _mouseProc;
        private NativeMethods.LowLevelKeyboardProc _keyProc;
        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _keyHook = IntPtr.Zero;
        private Process _parentProcess;

        private volatile bool _isShuttingDown;
        private bool _hasHostConfig;
        private int _ownPid;
        private bool _dirtySinceTrim = true;

        private int _selectionGen;
        private int _pendingCapture;
        private bool _mouseDownTracking;
        private bool _ignoreCurrentDrag;
        private NativeMethods.POINT _downPt;
        private long _downTick;
        private IntPtr _downFgHwnd;
        private NativeMethods.RECT _downFgRect;
        private long _lastClickUpTick;
        private NativeMethods.POINT _lastClickUpPt;
        private int _clickStreak;

        public DshSelectAppContext(int parentPid)
        {
            _parentPid = parentPid;
            _ownPid = Process.GetCurrentProcess().Id;
            _stdoutWriter = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
            {
                AutoFlush = true
            };

            _marshalHost = new Form
            {
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                WindowState = FormWindowState.Minimized,
                Opacity = 0
            };
            IntPtr h = _marshalHost.Handle;
            GC.KeepAlive(h);
            _shortcuts = new ShortcutBindings(h, RunShortcut);

            _toolbar = new SelectionToolbarForm(
                _config,
                _catalog,
                HandleActionSelected,
                RequestFreshModels,
                HandlePersistModelFromDrawer,
                OpenSettingsWindow,
                HandleWarmRoute
            );

            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            InstallHooks();
            StartParentWatchdog();
            StartStdinReader();

            SendJson(new Dictionary<string, object>
            {
                { "type", "ready" },
                { "version", "1.3.0" },
                { "pid", _ownPid }
            });
            _idleTrim.Tick += (s, e) =>
            {
                _idleTrim.Stop();
                if (_isShuttingDown || !_dirtySinceTrim || !IsIdle()) return;
                _dirtySinceTrim = false;
                NativeMethods.TrimWorkingSet();
            };
            TrimIfIdle();
        }

        private bool IsIdle()
        {
            bool settingsOpen = _settingsWindow != null && !_settingsWindow.IsClosed && _settingsWindow.Visible;
            return _resultWindows.Count == 0 && !_toolbar.Visible && !settingsOpen && _opening.Count == 0 &&
                Volatile.Read(ref _pendingCapture) == 0;
        }

        // Reclaim idle pages once, not between two clicks on consecutive selections.
        private void TrimIfIdle()
        {
            if (!_dirtySinceTrim || _isShuttingDown || !IsIdle()) return;
            _idleTrim.Stop();
            _idleTrim.Start();
        }

        private void RequestFreshModels()
        {
            SendJson(new Dictionary<string, object> { { "type", "getModels" } });
        }

        private void RequestFreshModelsForce()
        {
            SendJson(new Dictionary<string, object> { { "type", "getModels" }, { "force", true } });
        }

        private void HandleWarmRoute(RunModelOverride overrideInfo)
        {
            if (_isShuttingDown) return;
            var payload = new Dictionary<string, object> { { "type", "warm" }, { "action", _toolbar.HoverAction }, { "textLength", _toolbar.SelectionLength } };
            if (overrideInfo != null)
            {
                payload["override"] = overrideInfo.ToPayload();
            }
            SendJson(payload);
        }

        private void OpenSettingsWindow()
        {
            if (_isShuttingDown) return;
            _dirtySinceTrim = true;
            _toolbar.HideAndWipe();
            RequestFreshModels();
            if (_settingsWindow == null || _settingsWindow.IsClosed)
            {
                _settingsWindow = new SettingsWindowForm(
                    _config,
                    _catalog,
                    HandleUpdateSettingsFromNative,
                    RequestFreshModelsForce,
                    HandlePreviewFromNative,
                    () =>
                    {
                        _settingsWindow = null;
                        TrimIfIdle();
                    }
                );
            }
            else
            {
                _settingsWindow.SyncFromHost(_config, _catalog);
            }
            _settingsWindow.ShowAndFocus();
        }

        private void HandleUpdateSettingsFromNative(Dictionary<string, object> patch, string changeId)
        {
            if (_isShuttingDown || patch == null) return;
            SendJson(new Dictionary<string, object>
            {
                { "type", "updateSettings" },
                { "changeId", changeId },
                { "patch", patch }
            });
        }

        private void HandlePreviewFromNative(string actionId)
        {
            if (_isShuttingDown) return;
            SendJson(new Dictionary<string, object>
            {
                { "type", "preview" },
                { "action", string.IsNullOrWhiteSpace(actionId) ? "translate" : actionId }
            });
        }

        private void HandlePersistModelFromDrawer(string provider, string model, string effort)
        {
            _config.Provider = provider ?? "";
            _config.Model = model ?? "";
            _config.ReasoningEffort = effort ?? "";
            SendJson(new Dictionary<string, object>
            {
                { "type", "updateModel" },
                { "provider", _config.Provider },
                { "model", _config.Model },
                { "reasoningEffort", _config.ReasoningEffort }
            });
        }

        private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General)
            {
                RunOnUi(ApplyThemeToAllWindows);
            }
        }

        private void ApplyThemeToAllWindows()
        {
            if (_isShuttingDown) return;
            _toolbar.RefreshThemeAndModels(_config, _catalog);
            if (_settingsWindow != null && !_settingsWindow.IsClosed)
            {
                _settingsWindow.SyncFromHost(_config, _catalog);
            }
            foreach (var win in new List<ResultWindowForm>(_resultWindows))
            {
                if (!win.IsWiped) win.RefreshTheme(_config);
            }
        }

        private void RunOnUi(Action action)
        {
            if (_isShuttingDown) return;
            try
            {
                if (_marshalHost.IsHandleCreated && !_marshalHost.IsDisposed)
                {
                    _marshalHost.BeginInvoke(action);
                }
            }
            catch { }
        }

        private void SendJson(Dictionary<string, object> payload)
        {
            try
            {
                string line = _json.Serialize(payload);
                lock (_stdoutLock)
                {
                    _stdoutWriter.WriteLine(line);
                }
            }
            catch { }
        }

        private void InstallHooks()
        {
            _mouseProc = MouseHookCallback;
            _keyProc = KeyboardHookCallback;
            using (var curProc = Process.GetCurrentProcess())
            using (var curMod = curProc.MainModule)
            {
                IntPtr hMod = NativeMethods.GetModuleHandle(curMod != null ? curMod.ModuleName : null);
                _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
                if (_mouseHook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, hMod, 0);
                if (_keyHook == IntPtr.Zero)
                {
                    int code = Marshal.GetLastWin32Error();
                    UninstallHooks();
                    throw new System.ComponentModel.Win32Exception(code);
                }
            }
        }

        private void UninstallHooks()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            if (_keyHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_keyHook);
                _keyHook = IntPtr.Zero;
            }
        }

        private bool PointInsideAnyOwnWindow(Point pt)
        {
            if (_toolbar.ContainsScreenPoint(pt)) return true;
            if (_settingsWindow != null && _settingsWindow.ContainsScreenPoint(pt)) return true;
            foreach (var win in _resultWindows)
            {
                if (win.ContainsScreenPoint(pt)) return true;
            }
            return false;
        }

        private void DismissUnpinnedOutside(Point pt)
        {
            bool hidToolbar = false;
            if (_toolbar.Visible && !_toolbar.ContainsScreenPoint(pt))
            {
                _toolbar.HideAndWipe();
                hidToolbar = true;
            }
            foreach (var win in new List<ResultWindowForm>(_resultWindows))
            {
                if (!win.IsWiped && !win.IsPinned && win.IsPastCreationGrace() && !win.ContainsScreenPoint(pt))
                {
                    win.CloseAndWipe();
                }
            }
            if (hidToolbar) TrimIfIdle();
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_isShuttingDown)
            {
                int msg = wParam.ToInt32();
                bool isLeft = (msg == NativeMethods.WM_LBUTTONDOWN || msg == NativeMethods.WM_LBUTTONUP);
                bool isWheel = (msg == NativeMethods.WM_MOUSEWHEEL);
                bool isOtherClick = (msg == NativeMethods.WM_RBUTTONDOWN || msg == NativeMethods.WM_MBUTTONDOWN);

                if (isWheel || isOtherClick || msg == NativeMethods.WM_LBUTTONDOWN) CancelPendingCapture();
                if (isLeft || (isWheel && _toolbar.Visible) || (isOtherClick && (_toolbar.Visible || _resultWindows.Count > 0)))
                {
                    // Zero-box raw reads from MSLLHOOKSTRUCT (x=0, y=4, mouseData=8 on both x86/x64)
                    var pt = new NativeMethods.POINT
                    {
                        X = Marshal.ReadInt32(lParam, 0),
                        Y = Marshal.ReadInt32(lParam, 4)
                    };
                    uint mouseData = isWheel ? unchecked((uint)Marshal.ReadInt32(lParam, 8)) : 0u;
                    short wheelDelta = (short)((mouseData >> 16) & 0xFFFF);
                    long tick = Environment.TickCount;

                    string trigger = msg == NativeMethods.WM_LBUTTONUP ? TriggerGesture() : "";
                    bool shift = trigger.Length > 0 && NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                    RunOnUi(() => HandleMouseEventOnUi(msg, pt, wheelDelta, tick, trigger, shift));
                }
            }
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void HandleMouseEventOnUi(int msg, NativeMethods.POINT pt, short wheelDelta, long tick, string trigger, bool shiftHeld)
        {
            if (_isShuttingDown) return;
            var screenPt = new Point(pt.X, pt.Y);

            if (msg == NativeMethods.WM_RBUTTONDOWN || msg == NativeMethods.WM_MBUTTONDOWN)
            {
                Interlocked.Increment(ref _selectionGen);
                _mouseDownTracking = false;
                DismissUnpinnedOutside(screenPt);
                return;
            }

            if (msg == NativeMethods.WM_MOUSEWHEEL)
            {
                if (!_toolbar.Visible) return;
                if (_toolbar.Drawer.ContainsScreenPoint(screenPt))
                {
                    _toolbar.Drawer.HandleExternalWheel(wheelDelta);
                    return;
                }
                if (!_toolbar.ContainsScreenPoint(screenPt))
                {
                    _toolbar.HideAndWipe();
                    TrimIfIdle();
                }
                return;
            }

            if (msg == NativeMethods.WM_LBUTTONDOWN)
            {
                Interlocked.Increment(ref _selectionGen);
                bool insideOwn = PointInsideAnyOwnWindow(screenPt);
                DismissUnpinnedOutside(screenPt);

                if (insideOwn)
                {
                    _ignoreCurrentDrag = true;
                    _mouseDownTracking = false;
                    return;
                }

                _ignoreCurrentDrag = false;
                _mouseDownTracking = true;
                _downPt = pt;
                _downTick = tick;
                // The low-level down event can precede activation of the clicked
                // browser. Anchor to its top-level window and recheck after release.
                _downFgHwnd = NativeMethods.RootAt(pt);
                if (_downFgHwnd == IntPtr.Zero) _downFgHwnd = NativeMethods.GetForegroundWindow();
                if (_downFgHwnd != IntPtr.Zero)
                {
                    NativeMethods.GetWindowRect(_downFgHwnd, out _downFgRect);
                }
                return;
            }

            if (msg == NativeMethods.WM_LBUTTONUP)
            {
                if (_ignoreCurrentDrag)
                {
                    _ignoreCurrentDrag = false;
                    _mouseDownTracking = false;
                    return;
                }
                if (!_mouseDownTracking) return;
                _mouseDownTracking = false;

                if (!_hasHostConfig || trigger.Length == 0 || _config.Actions.Count == 0) return;
                string required = _config.TriggerMode;
                AppRule rule;
                if (_config.Rules.Count > 0 && _config.Rules.TryGetValue(NativeMethods.GetProcessNameForWindow(_downFgHwnd), out rule)
                    && rule.Trigger != "inherit") required = rule.Trigger;
                if (trigger != required) return;

                long elapsed = unchecked((uint)(tick - _downTick));
                int dx = pt.X - _downPt.X;
                int dy = pt.Y - _downPt.Y;
                int distSq = dx * dx + dy * dy;

                // Drag selection (>= 10px movement)
                if (distSq >= 100 && elapsed <= 30000)
                {
                    _clickStreak = 0;
                    int gen = Interlocked.Increment(ref _selectionGen);
                    bool preferAbove = dy < -12;
                    ScheduleCapture(gen, _downPt, pt, _downFgHwnd, _downFgRect, true, preferAbove, 20);
                }
                else if (distSq < 36)
                {
                    if (shiftHeld)
                    {
                        // Shift+Click range selection support
                        _clickStreak = 0;
                        int gen = Interlocked.Increment(ref _selectionGen);
                        ScheduleCapture(gen, _downPt, pt, _downFgHwnd, _downFgRect, false, false, 30);
                        return;
                    }

                    long sinceLast = unchecked((uint)(tick - _lastClickUpTick));
                    int cdx = pt.X - _lastClickUpPt.X;
                    int cdy = pt.Y - _lastClickUpPt.Y;
                    int doubleClickMs = (int)Math.Max(250, Math.Min(700, NativeMethods.GetDoubleClickTime()));

                    if (sinceLast <= doubleClickMs && (cdx * cdx + cdy * cdy) <= 49)
                    {
                        _clickStreak++;
                        if (_clickStreak >= 2)
                        {
                            int gen = Interlocked.Increment(ref _selectionGen);
                            ScheduleCapture(gen, _downPt, pt, _downFgHwnd, _downFgRect, false, false, 90);
                        }
                    }
                    else
                    {
                        _clickStreak = 1;
                    }
                    _lastClickUpTick = tick;
                    _lastClickUpPt = pt;
                }
            }
        }

        private void CancelPendingCapture()
        {
            if (Interlocked.Exchange(ref _pendingCapture, 0) != 0) Interlocked.Increment(ref _selectionGen);
        }

        internal static bool DismissSelectionOnKey(int vk, int flags)
        {
            // The clipboard fallback injects Ctrl+C. It must not cancel itself.
            return (flags & NativeMethods.LLKHF_INJECTED) == 0 &&
                vk != NativeMethods.VK_CONTROL && vk != NativeMethods.VK_SHIFT &&
                vk != NativeMethods.VK_MENU && vk != NativeMethods.VK_LWIN && vk != NativeMethods.VK_RWIN &&
                (vk < 0xA0 || vk > 0xA5); // left/right Shift, Control, Alt
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_isShuttingDown)
            {
                int msg = wParam.ToInt32();
                if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
                {
                    bool toolbarVis = _toolbar.Visible;
                    bool anyVisible = toolbarVis || _resultWindows.Count > 0 ||
                        (_settingsWindow != null && !_settingsWindow.IsClosed && _settingsWindow.Visible);
                    if (anyVisible || Volatile.Read(ref _pendingCapture) != 0)
                    {
                        // KBDLLHOOKSTRUCT.vkCode and flags are at offsets 0 and 8.
                        int vk = Marshal.ReadInt32(lParam, 0);
                        bool dismiss = DismissSelectionOnKey(vk, Marshal.ReadInt32(lParam, 8));
                        if (dismiss) CancelPendingCapture();
                        if (anyVisible && vk == NativeMethods.VK_ESCAPE)
                        {
                            RunOnUi(HandleEscapeOnUi);
                        }
                        else if (toolbarVis && dismiss)
                        {
                            RunOnUi(() => { _toolbar.HideAndWipe(); TrimIfIdle(); });
                        }
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
        }

        private void HandleEscapeOnUi()
        {
            if (_resultWindows.Exists(w => w.Interacting)) return;
            if (_toolbar.Visible)
            {
                _toolbar.HideAndWipe();
                TrimIfIdle();
                return;
            }
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (_settingsWindow != null && !_settingsWindow.IsClosed && _settingsWindow.Visible && _settingsWindow.Handle == fg)
            {
                if (!_settingsWindow.WasEscapeHandledRecently())
                {
                    _settingsWindow.HandleEscape();
                }
                return;
            }
            foreach (var win in new List<ResultWindowForm>(_resultWindows))
            {
                if (!win.IsWiped && (!win.IsPinned || win.Handle == fg))
                {
                    win.CloseAndWipe();
                }
            }
        }

        private string TriggerGesture()
        {
            bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
            bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
            bool win = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);
            if (win || (ctrl && alt)) return "";
            return ctrl ? "ctrl" : alt ? "alt" : "auto";
        }

        private void RunShortcut(string action)
        {
            if (!_config.HotkeysEnabled || !_hasHostConfig || _isShuttingDown) return;
            IntPtr fg = NativeMethods.GetForegroundWindow();
            var cursor = Cursor.Position;
            var pt = new NativeMethods.POINT { X = cursor.X, Y = cursor.Y };
            _toolbar.HideAndWipe();
            ScheduleCapture(Interlocked.Increment(ref _selectionGen), pt, pt, fg, new NativeMethods.RECT(), false, false, 35, action);
        }

        private void ScheduleCapture(
            int gen,
            NativeMethods.POINT downPt,
            NativeMethods.POINT upPt,
            IntPtr downFgHwnd,
            NativeMethods.RECT downFgRect,
            bool isDrag,
            bool preferAbove,
            int delayMs,
            string shortcut = null)
        {
            IntPtr owner = _marshalHost.Handle;
            Volatile.Write(ref _pendingCapture, gen);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool posted = false;
                try
                {
                    Thread.Sleep(delayMs);
                    if (_isShuttingDown || Volatile.Read(ref _selectionGen) != gen) return;

                    IntPtr fg = NativeMethods.GetForegroundWindow();
                    if (fg == IntPtr.Zero || fg != downFgHwnd) return;
                    Func<bool> stillCurrent = () => !_isShuttingDown && Volatile.Read(ref _selectionGen) == gen &&
                        NativeMethods.GetForegroundWindow() == fg;

                    uint fgPid;
                    NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
                    if ((int)fgPid == _ownPid) return;

                    if (isDrag)
                    {
                        NativeMethods.RECT upFgRect;
                        if (NativeMethods.GetWindowRect(fg, out upFgRect) && !upFgRect.EqualsRect(downFgRect))
                        {
                            return;
                        }
                        if (SelectionCapturer.IsNonClientDragStart(fg, downPt))
                        {
                            return;
                        }
                    }

                    bool isTerminal, isExplorer;
                    string process;
                    if (SelectionCapturer.IsIgnoredWindow(fg, _config, out isTerminal, out isExplorer, out process))
                    {
                        return;
                    }

                    string app = process.ToLowerInvariant();
                    AppRule rule;
                    _config.Rules.TryGetValue(app, out rule);
                    if (rule != null && (rule.Trigger == "off" || (shortcut == null && rule.Trigger == "keys"))) return;
                    bool truncated;
                    string route = "unavailable";
                    string captured = SelectionCapturer.Capture(_config, isTerminal, isExplorer, owner, fgPid,
                        stillCurrent, out truncated, rule != null && rule.NoCopy,
                        shortcut == null ? (NativeMethods.POINT?)downPt : null, r => route = r);
                    if (!stillCurrent()) return;
                    if (string.IsNullOrEmpty(captured))
                    {
                        RunOnUi(() => { if (stillCurrent()) ReportSelection(route); });
                        return;
                    }
                    SelectionOrigin origin = null;
                    if (route == "focus" && !truncated && !isTerminal && !isExplorer && (rule == null || !rule.NoReplace))
                    {
                        // A replacement target is optional. It must never prevent
                        // translating text from a browser or a disappearing editor.
                        try { origin = SelectionOrigin.Capture(fg); } catch { }
                    }

                    var anchor = new Point(upPt.X, upPt.Y);
                    RunOnUi(() =>
                    {
                        Interlocked.CompareExchange(ref _pendingCapture, 0, gen);
                        if (!stillCurrent()) return;
                        _dirtySinceTrim = true;
                        _origin = origin;
                        _sourceApp = app;
                        if (shortcut != null && shortcut != "toolbar") HandleActionSelected(shortcut, captured, anchor, null, truncated);
                        else _toolbar.ShowForSelection(captured, anchor, preferAbove, truncated);
                        ReportSelection(route);
                    });
                    posted = true;
                }
                catch { }
                finally
                {
                    if (!posted) Interlocked.CompareExchange(ref _pendingCapture, 0, gen);
                }
            });
        }

        private void ReportSelection(string route)
        {
            SendJson(new Dictionary<string, object> { { "type", "selectionStatus" }, { "route", route } });
        }

        private void HandleActionSelected(string actionId, string selectedText, Point anchor, RunModelOverride runOverride, bool truncated = false)
        {
            if (_isShuttingDown || string.IsNullOrEmpty(selectedText)) return;
            long started = Stopwatch.GetTimestamp();
            _dirtySinceTrim = true;

            foreach (var existing in new List<ResultWindowForm>(_resultWindows))
            {
                if (!existing.IsWiped && !existing.IsPinned && !existing.Interacting)
                {
                    existing.CloseAndWipe();
                }
            }

            // Gently cascade away if another pinned window is sitting at the exact same anchor
            Point adjusted = anchor;
            foreach (var pinned in _resultWindows)
            {
                if (!pinned.IsWiped && Math.Abs(pinned.Left - adjusted.X) < 24 && Math.Abs(pinned.Top - adjusted.Y) < 24)
                {
                    adjusted = new Point(adjusted.X + 26, adjusted.Y + 26);
                }
            }

            string reqId = Guid.NewGuid().ToString("N");

            var origin = _origin;
            var app = _sourceApp;
            _origin = null;
            _sourceApp = "";
            // Dispatch only after the user chooses an action. Nested UI message
            // loops during handle creation must not drop a fast local reply.
            var pending = new List<Dictionary<string, object>>();
            _opening.Add(reqId, pending);
            ResultWindowForm win = null;
            try
            {
                SendJson(ResultWindowForm.InitialRunPayload(reqId, actionId, selectedText, runOverride, app, _config.Optimization));
                win = new ResultWindowForm(_config, actionId, selectedText, reqId, runOverride, adjusted,
                    HandleRefreshRequested, HandleWindowClosedAndWiped) { SelectionTruncated = truncated, RequestStart = started };
                win.Connect(SendJson, _catalog, origin, app);
                if (_isShuttingDown) { win.Dispose(); return; }
                _resultWindows.Add(win);
                _windowsByRequest[reqId] = win;
                win.ShowWindow();
            }
            catch
            {
                if (win != null) win.Dispose();
                else SendJson(new Dictionary<string, object> { { "type", "cancel" }, { "requestId", reqId } });
                throw;
            }
            finally { _opening.Remove(reqId); }
            foreach (var frame in pending) HandleHostMessageOnUi(frame);
        }

        private void HandleRefreshRequested(ResultWindowForm win)
        {
            if (_isShuttingDown || win.IsWiped) return;
            string oldReqId = win.RequestId;
            if (!string.IsNullOrEmpty(oldReqId))
            {
                _windowsByRequest.Remove(oldReqId);
                SendJson(new Dictionary<string, object>
                {
                    { "type", "cancel" },
                    { "requestId", oldReqId }
                });
            }

            string newReqId = Guid.NewGuid().ToString("N");
            _windowsByRequest[newReqId] = win;
            win.BeginStreamingState(newReqId);

            SendJson(win.RunPayload());
        }

        private void HandleWindowClosedAndWiped(ResultWindowForm win)
        {
            _resultWindows.Remove(win);
            string reqId = win.RequestId;
            if (!string.IsNullOrEmpty(reqId))
            {
                _windowsByRequest.Remove(reqId);
                SendJson(new Dictionary<string, object>
                {
                    { "type", "cancel" },
                    { "requestId", reqId }
                });
            }
            TrimIfIdle();
        }

        private void StartStdinReader()
        {
            var t = new Thread(() =>
            {
                var readerJson = new JavaScriptSerializer { MaxJsonLength = _json.MaxJsonLength };
                try
                {
                    using (var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                    {
                        string line;
                        while (!_isShuttingDown && (line = reader.ReadLine()) != null)
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            try
                            {
                                var msg = readerJson.Deserialize<Dictionary<string, object>>(line);
                                if (msg != null)
                                {
                                    RunOnUi(() => HandleHostMessageOnUi(msg));
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                finally
                {
                    RunOnUi(Shutdown);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void HandleHostMessageOnUi(Dictionary<string, object> msg)
        {
            if (_isShuttingDown) return;
            object typeObj;
            string type = msg.TryGetValue("type", out typeObj) ? (typeObj as string) : null;
            if (string.IsNullOrEmpty(type)) return;

            if (type == "shutdown")
            {
                Shutdown();
                return;
            }

            if (type == "config")
            {
                Interlocked.Increment(ref _selectionGen);
                _dirtySinceTrim = true;
                _config.ApplyFromDictionary(msg);
                if (_settingsWindow != null && !_settingsWindow.IsClosed) _settingsWindow.ReceiveSettingsReceipt(msg);
                if (HelperConfig.Flag(msg, "saveFailed") && HelperConfig.Flag(msg, "fromDrawer"))
                    _toolbar.Drawer.ModelSaveFailed(_config);
                _hasHostConfig = true;
                var failed = _shortcuts.Apply(_config);
                SendJson(new Dictionary<string, object> { { "type", "shortcutStatus" }, { "failures", failed } });
                ApplyThemeToAllWindows();
                return;
            }

            if (type == "models")
            {
                _dirtySinceTrim = true;
                _catalog.ApplyFromDictionary(msg);
                _toolbar.RefreshThemeAndModels(_config, _catalog);
                if (_settingsWindow != null && !_settingsWindow.IsClosed)
                {
                    _settingsWindow.SyncFromHost(_config, _catalog);
                }
                TrimIfIdle();
                return;
            }

            if (type == "preview")
            {
                object actObj, textObj;
                string act = msg.TryGetValue("action", out actObj) ? (actObj as string) : "translate";
                string txt = msg.TryGetValue("text", out textObj) ? (textObj as string) : "DeepSeek Harness ephemeral selection preview.";
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                var centerAnchor = new Point(area.Left + (area.Width - 380) / 2, area.Top + (area.Height - 200) / 2);
                _origin = null;
                _sourceApp = "";
                HandleActionSelected(string.IsNullOrWhiteSpace(act) ? "translate" : act, txt, centerAnchor, null);
                return;
            }

            object reqObj;
            string reqId = msg.TryGetValue("requestId", out reqObj) ? (reqObj as string) : null;
            if (string.IsNullOrEmpty(reqId)) return;

            List<Dictionary<string, object>> pending;
            if (_opening.TryGetValue(reqId, out pending)) { pending.Add(msg); return; }
            ResultWindowForm win;
            if (!_windowsByRequest.TryGetValue(reqId, out win) || win.IsWiped) return;

            if (type == "reasoning")
            {
                win.AppendReasoning();
            }
            else if (type == "delta")
            {
                object textObj;
                string delta = msg.TryGetValue("text", out textObj) ? (textObj as string) : "";
                win.AppendDelta(delta);
            }
            else if (type == "done")
            {
                win.CompleteTurn(msg);
            }
            else if (type == "workspaces") win.ChooseWorkspace(msg);
            else if (type == "progress") win.ReportProgress(HelperConfig.Field(msg, "message"));
            else if (type == "saved") win.Saved(msg);
            else if (type == "error")
            {
                object errObj;
                string errMsg = msg.TryGetValue("message", out errObj) ? (errObj as string) : "生成失败";
                win.MarkError(errMsg);
            }
        }

        private void StartParentWatchdog()
        {
            if (_parentPid <= 0) return;
            try
            {
                // Event-driven OS kernel handle wait: 0 periodic polling timers, 0% idle CPU
                _parentProcess = Process.GetProcessById(_parentPid);
                _parentProcess.EnableRaisingEvents = true;
                _parentProcess.Exited += (s, e) => RunOnUi(Shutdown);
                if (_parentProcess.HasExited)
                {
                    RunOnUi(Shutdown);
                }
            }
            catch
            {
                RunOnUi(Shutdown);
            }
        }

        public void Shutdown()
        {
            if (_isShuttingDown) return;
            _isShuttingDown = true;

            try { SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged; } catch { }
            try { if (_parentProcess != null) { _parentProcess.Dispose(); _parentProcess = null; } } catch { }

            _shortcuts.Dispose();
            _idleTrim.Dispose();
            UninstallHooks();
            try { _toolbar.HideAndWipe(); _toolbar.Dispose(); } catch { }
            try { if (_settingsWindow != null && !_settingsWindow.IsClosed) _settingsWindow.CloseWindow(); } catch { }

            foreach (var win in new List<ResultWindowForm>(_resultWindows))
            {
                win.CloseAndWipe();
            }
            _resultWindows.Clear();
            _windowsByRequest.Clear();

            try { _marshalHost.Dispose(); } catch { }
            ExitThread();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            NativeMethods.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            int parentPid = 0;
            string instanceKey = "default";
            string renderPreviewDir = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--parent-pid" && i + 1 < args.Length)
                    {
                        int parsed;
                        if (int.TryParse(args[i + 1], out parsed)) parentPid = parsed;
                        i++;
                    }
                    else if (args[i] == "--instance-key" && i + 1 < args.Length)
                    {
                        instanceKey = args[i + 1];
                        i++;
                    }
                    else if (args[i] == "--render-preview" && i + 1 < args.Length)
                    {
                        renderPreviewDir = args[i + 1];
                        i++;
                    }
                }
            }

            if (!string.IsNullOrEmpty(renderPreviewDir))
            {
                PreviewRenderer.RenderAll(renderPreviewDir);
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\DshSelectHelper_" + instanceKey, out createdNew))
            {
                if (!createdNew)
                {
                    Console.WriteLine("{\"type\":\"startupError\",\"reason\":\"instance\"}");
                    Environment.ExitCode = 1;
                    return;
                }
                try
                {
                    var ctx = new DshSelectAppContext(parentPid);
                    Application.Run(ctx);
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    // Report startup failure through the pipe even without a desktop or console.
                    var error = new Dictionary<string, object> {
                        { "type", "startupError" }, { "code", ex.NativeErrorCode }
                    };
                    Console.WriteLine(new JavaScriptSerializer().Serialize(error));
                    Environment.ExitCode = 1;
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }
    }
}
