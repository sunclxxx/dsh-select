using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace DshSelect
{
    internal sealed partial class ResultWindowForm
    {
        internal string FooterForTest { get { return _footerPanel.AccessibleDescription; } }
        internal void SetPaintTimeForTest(long elapsed) { _firstPaintMs = elapsed; }

        internal MenuEntry[] OptionsForTest()
        {
            _captureMenu = menu => {};
            try { ShowOptions(); return _popup.Items.OfType<MenuEntry>().ToArray(); }
            finally { _captureMenu = null; }
        }
    }

    internal sealed partial class SettingsWindowForm
    {
        internal void CheckReceipts()
        {
            var patch = new Dictionary<string, object> {
                { "excludedApps", "draft.exe" }, { "actions", new Dictionary<string, object> {
                    { "translate", new Dictionary<string, object> { { "prompt", "draft" } } }
                } }
            };
            _promptDrafts["translate"] = "draft";
            _excludedDraft = "draft.exe";
            EmitPatch(patch, "saved");
            string firstId = _lastChangeId;
            ReceiveSettingsReceipt(new Dictionary<string, object> { { "changeId", "" } });
            SyncFromHost(_config, _catalog);
            if (_feedback != Feedback.Pending || _promptBox.Text != "draft" || _excludedBox.Text != "draft.exe")
                throw new InvalidOperationException("unrelated config refresh lost a draft");
            EmitPatch(patch, "retry");
            ReceiveSettingsReceipt(new Dictionary<string, object> { { "changeId", firstId } });
            if (_feedback != Feedback.Pending) throw new InvalidOperationException("stale receipt changed the current save");
            ReceiveSettingsReceipt(new Dictionary<string, object> { { "changeId", _lastChangeId }, { "saveFailed", true } });
            SyncFromHost(_config, _catalog);
            if (_feedback != Feedback.Warning || _promptBox.Text != "draft" || _excludedBox.Text != "draft.exe")
                throw new InvalidOperationException("failed save lost the prompt or exclusion list");
            EmitPatch(patch, "saved");
            ReceiveSettingsReceipt(new Dictionary<string, object> { { "changeId", _lastChangeId } });
            if (_feedback != Feedback.Saved || _toastText != "saved")
                throw new InvalidOperationException("successful save missing confirmation");
        }
    }

    internal static class NativeChecks
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "pipe")
                {
                    // Never present test previews or install test hooks on the interactive desktop.
                    IntPtr isolated = CreateDesktop("DshSelectPreview-" + Guid.NewGuid().ToString("N"),
                        IntPtr.Zero, IntPtr.Zero, 0, 0x1ff, IntPtr.Zero);
                    if (isolated == IntPtr.Zero && Marshal.GetLastWin32Error() == 5) return 77;
                    if (isolated == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                    // The main STA may already own a COM window and cannot switch desktops.
                    Exception failure = null;
                    var preview = new Thread(() => {
                        try
                        {
                            if (!SetThreadDesktop(isolated)) throw new Win32Exception(Marshal.GetLastWin32Error());
                            NativeMethods.EnableDpiAwareness();
                            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                            Application.EnableVisualStyles();
                            Application.SetCompatibleTextRenderingDefault(false);
                            using (var app = new DshSelectAppContext(0)) Application.Run(app);
                        }
                        catch (Exception ex) { failure = ex; }
                    });
                    preview.SetApartmentState(ApartmentState.STA);
                    preview.Start();
                    // Keep the original STA responsive to WinForms teardown messages.
                    while (!preview.Join(10)) Application.DoEvents();
                    if (failure != null) throw failure;
                    return 0;
                }
                if (args.Length == 1 && args[0] == "selection")
                {
                    CheckSelection();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "render")
                {
                    CheckSteadyPreview();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "slider")
                {
                    CheckReasoningSlider();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "menus")
                {
                    CheckMenus();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "settings")
                {
                    using (var settings = new SettingsWindowForm(new HelperConfig(), new ModelCatalogCache(),
                        (patch, id) => {}, () => {}, action => {}, () => {})) settings.CheckReceipts();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "window")
                {
                    CheckTemplates();
                    CheckPartialResult();
                    CheckFollowups();
                    var once = new RunModelOverride {
                        Provider = "fixture", Model = "m", HasEffortOverride = true, ReasoningEffort = "high"
                    };
                    var early = ResultWindowForm.InitialRunPayload("id", "optimize", " sample ", once, "demo.exe", "review");
                    var route = (Dictionary<string, object>)early["override"];
                    Check((string)early["text"] == " sample " && (string)early["app"] == "demo.exe" &&
                        (string)early["mode"] == "review" && (string)route["model"] == "m" &&
                        (string)route["reasoningEffort"] == "high", "early dispatch preserves the manual choice and context");
                    Check(EffortLabels.IsDefaultEffort("automatic", "") && EffortLabels.IsDefaultEffort("auto", "自动")
                        && !EffortLabels.IsDefaultEffort("off", "关闭"), "concrete slider stops only");
                    var defaults = new HelperConfig();
                    Check(!defaults.HotkeysEnabled && defaults.Actions.Count == 3, "no default global shortcuts or extra actions");
                    defaults.ApplyFromDictionary(new Dictionary<string, object> {
                        { "appRules", new object[] { new Dictionary<string, object> {
                            { "exe", "code.exe" }, { "noCopy", true }, { "trigger", "keys" }
                        } } }
                    });
                    Check(defaults.Rules["CODE.EXE"].NoCopy && defaults.Rules["code.exe"].Trigger == "keys", "application rules");
                    Check(DshSelectAppContext.DismissSelectionOnKey(NativeMethods.VK_ESCAPE, 0), "Escape cancels pending capture");
                    Check(DshSelectAppContext.DismissSelectionOnKey(NativeMethods.VK_C, 0), "physical copy cancels pending capture");
                    Check(!DshSelectAppContext.DismissSelectionOnKey(NativeMethods.VK_C, NativeMethods.LLKHF_INJECTED), "fallback can complete");
                    Check(!DshSelectAppContext.DismissSelectionOnKey(0xA2, 0), "modifier alone keeps selection");
                    Check(ClipboardHelper.IsExpectedCopy(42, 42, 10, 10), "expected copy");
                    Check(!ClipboardHelper.IsExpectedCopy(42, 42, 10, 11), "newer copy");
                    Check(!ClipboardHelper.IsExpectedCopy(42, 43, 10, 10), "different writer");
                    Check(!ClipboardHelper.CanRestoreFormat(2) && !ClipboardHelper.CanRestoreFormat(15), "bitmap and files");
                    bool truncated;
                    var limit = new HelperConfig { MaxChars = 3 };
                    Check(SelectionCapturer.NormalizeCaptured("AB🌱more", limit, out truncated) == "AB" && truncated, "selection limit preserves emoji");
                    Check(SelectionCapturer.NormalizeCaptured("AB", limit, out truncated) == "AB" && !truncated, "complete selection");
                    Check(SelectionCapturer.NormalizeCaptured("  x\r\n", new HelperConfig(), out truncated) == "  x\n", "indentation and trailing newline");
                    return 0;
                }
                // Window stations have independent clipboards. Never run these checks
                // on the interactive station, even when isolation is unavailable.
                // A system-assigned name works for standard users. CREATE_ONLY
                // guarantees we cannot attach to a station used by another process.
                IntPtr station = CreateWindowStation(null, 1, 0x37f, IntPtr.Zero);
                if (station == IntPtr.Zero)
                    station = CreateWindowStation("DshSelectTest-" + Guid.NewGuid().ToString("N"), 1, 0x37f, IntPtr.Zero);
                if (station == IntPtr.Zero)
                {
                    int code = Marshal.GetLastWin32Error();
                    if (code != 5 && code != 183) throw new Win32Exception(code, "CreateWindowStation");
                    Console.Error.WriteLine("CreateWindowStation " + code);
                    return 77;
                }
                if (!SetProcessWindowStation(station)) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetProcessWindowStation");
                IntPtr desktop = CreateDesktop("test", IntPtr.Zero, IntPtr.Zero, 0, 0x1ff, IntPtr.Zero);
                if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDesktop");
                if (!SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetThreadDesktop");
                using (var window = new Form()) CheckClipboard(window.Handle);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        // Query only handles created by this test. Never inspect the user's focused
        // window or change focus. UI Automation must run off the window's UI thread.
        private static SelectionCapturer.UiaResult ReadControl(Control control, int limit, Control pointed = null)
        {
            IntPtr handle = control.Handle;
            IntPtr target = pointed == null ? IntPtr.Zero : pointed.Handle;
            SelectionCapturer.UiaResult selection = null;
            Exception failure = null;
            var reader = new Thread(() =>
            {
                try
                {
                    var element = AutomationElement.FromHandle(handle);
                    selection = pointed == null ? SelectionCapturer.ReadElement(element, limit) :
                        SelectionCapturer.ReadSelection(element, limit, () => AutomationElement.FromHandle(target), () => true);
                }
                catch (Exception ex) { failure = ex; }
            }) { IsBackground = true };
            reader.SetApartmentState(ApartmentState.MTA);
            reader.Start();
            var watch = Stopwatch.StartNew();
            while (!reader.Join(5))
            {
                Application.DoEvents();
                if (watch.ElapsedMilliseconds > 3000) throw new TimeoutException("UI Automation");
            }
            if (failure != null) throw failure;
            return selection;
        }

        private static void CheckSelection()
        {
            using (var window = new Form())
            using (var editor = new TextBox { Parent = window, Text = "ABC 选择文本 XYZ" })
            using (var button = new Button { Parent = window, Text = "No text selection here" })
            using (var password = new TextBox { Parent = window, UseSystemPasswordChar = true, Text = "fixture" })
            {
                GC.KeepAlive(window.Handle);
                GC.KeepAlive(editor.Handle);
                editor.Select(4, 4);
                var selection = ReadControl(editor, 16);
                Check(selection != null && selection.SelectedText == "选择文本", "UI Automation reads just the selection");
                Check(ReadControl(editor, 2).SelectedText == "选择", "bounded UI Automation read");
                var viaPointer = ReadControl(button, 16, editor);
                Check(viaPointer != null && viaPointer.Route == "pointer" && viaPointer.SelectedText == "选择文本",
                    "a focused button must not hide the selection at the mouse press");
                Check(ReadControl(password, 16, editor) == null && ReadControl(button, 16, password) == null,
                    "no fallback through a password field");
                var origin = SelectionOrigin.ForEditor(window.Handle, editor.Handle);
                Check(origin != null, "classic editor origin " + NativeMethods.GetWindowClassName(editor.Handle));
                var verified = origin.VerifyAsync("选择文本", false);
                while (!verified.IsCompleted) { Application.DoEvents(); Thread.Sleep(4); }
                Check(verified.Result == "选择文本", "verified origin text");
                var bad = origin.VerifyAsync("错误文本", false);
                while (!bad.IsCompleted) { Application.DoEvents(); Thread.Sleep(4); }
                Check(bad.Result == null, "different selection content rejected");
                editor.Select(1, 2);
                Check(!origin.ReplaceVerified("new") && editor.Text == "ABC 选择文本 XYZ", "reject changed selection");
                editor.Select(4, 4);
                Check(origin.ReplaceVerified("替换") && editor.Text == "ABC 替换 XYZ", "replace only selected range");
                Check(!origin.ReplaceVerified("again"), "single-use origin");
                editor.Undo();
                Check(editor.Text == "ABC 选择文本 XYZ", "original application can undo");
                editor.ReadOnly = true;
                Check(SelectionOrigin.ForEditor(window.Handle, editor.Handle) == null, "read-only origin");
                editor.ReadOnly = false;
                editor.Select(4, 0);
                var caret = ReadControl(editor, 16);
                Check(caret != null && !caret.CanCopy && string.IsNullOrEmpty(caret.SelectedText), "do not copy an unselected line");
                password.SelectAll();
                Check(ReadControl(password, 16) == null, "password field excluded");
                Check(SelectionOrigin.ForEditor(window.Handle, password.Handle) == null, "password cannot be replaced");
            }
        }

        private sealed class RedrawCounter : NativeWindow
        {
            public int Changes;
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WM_SETREDRAW) Changes++;
                base.WndProc(ref m);
            }
        }

        private static void Pump(int milliseconds)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < milliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(4);
            }
        }

        private static void CheckSteadyPreview()
        {
            using (var win = new ResultWindowForm(new HelperConfig(), "translate", "fixture", "preview", null,
                Point.Empty, w => {}, w => {}))
            {
                var body = win.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<RichTextBox>()).Single();
                var counter = new RedrawCounter();
                counter.AssignHandle(body.Handle);
                try
                {
                    win.BeginStreamingState("first");
                    Check(body.Text.Contains("生成中"), "initial status");
                    int initial = counter.Changes;
                    Pump(260);
                    Check(counter.Changes == initial, "no timer repaint while waiting");
                    win.AppendDelta("\n  ");
                    Check(counter.Changes == initial && body.Text.Contains("生成中"), "whitespace is not first text");
                    win.AppendReasoning();
                    Check(body.Text.Contains("思考中"), "reasoning status");
                    int reasoning = counter.Changes;
                    win.AppendReasoning();
                    Pump(210);
                    Check(counter.Changes == reasoning, "reasoning does not flicker");
                    win.AppendDelta("首字");
                    Check(body.Text.Contains("首字"), "first delta rendered immediately");
                    int first = counter.Changes;
                    for (int i = 0; i < 30; i++) win.AppendDelta("文");
                    Pump(210);
                    Check(counter.Changes == first + 2 && body.Text.Contains(new string('文', 30)),
                        "one redraw transaction for a burst of deltas");
                    win.AppendDelta("**结束**");
                    win.MarkDone();
                    Check(body.Text.Contains("结束") && !body.Text.Contains("**"), "final delta and Markdown");
                    int complete = counter.Changes;
                    Pump(200);
                    Check(counter.Changes == complete, "no queued repaint after completion");
                    win.BeginStreamingState("second");
                    win.AppendDelta("暂存");
                    win.AppendDelta("旧结果");
                    win.BeginStreamingState("third");
                    Pump(160);
                    Check(body.Text.Contains("生成中") && !body.Text.Contains("旧结果"), "no stale frame after refresh");
                }
                finally { counter.ReleaseHandle(); }
            }
        }

        private static string CurrentText(IntPtr owner)
        {
            Check(NativeMethods.OpenClipboard(owner), "open for verification");
            try
            {
                IntPtr data = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                IntPtr ptr = NativeMethods.GlobalLock(data);
                try { return Marshal.PtrToStringUni(ptr); }
                finally { NativeMethods.GlobalUnlock(data); }
            }
            finally { NativeMethods.CloseClipboard(); }
        }

        private static void CheckClipboard(IntPtr owner)
        {
            string original = "原剪贴板 🌱";
            Check(ClipboardHelper.SetEphemeralText(owner, original), "copy result with a valid window owner");
            Check(CurrentText(owner) == original, "Unicode result");
            uint history = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
            Check(NativeMethods.IsClipboardFormatAvailable(history), "clipboard history exclusion");
            var slots = new List<ClipboardHelper.ClipSlot>();
            uint sequence;
            uint pid = (uint)Process.GetCurrentProcess().Id;
            try
            {
                Check(ClipboardHelper.TrySnapshot(owner, slots, out sequence), "snapshot all text formats");
                Check(ClipboardHelper.SetEphemeralText(owner, "copied selection"), "source copy");
                uint copied = NativeMethods.GetClipboardSequenceNumber();
                Check(ClipboardHelper.SetEphemeralText(owner, "newer clipboard"), "concurrent copy");
                Check(ClipboardHelper.ReadAndRestore(owner, pid, copied, 100, slots, () => true) == "", "reject stale sequence");
                Check(CurrentText(owner) == "newer clipboard", "newer clipboard survived");
                copied = NativeMethods.GetClipboardSequenceNumber();
                Check(ClipboardHelper.ReadAndRestore(owner, pid + 1, copied, 100, slots, () => true) == "", "reject other writer");
                Check(CurrentText(owner) == "newer clipboard", "other writer survived");
                copied = NativeMethods.GetClipboardSequenceNumber();
                Check(ClipboardHelper.ReadAndRestore(owner, pid, copied, 5, slots, () => true) == "newer", "bounded capture");
                Check(CurrentText(owner) == original, "original text restored");
            }
            finally
            {
                foreach (var slot in slots) if (slot.Data != IntPtr.Zero) NativeMethods.GlobalFree(slot.Data);
            }

            uint privateFormat = NativeMethods.RegisterClipboardFormat("DshSelectTest-PrivateObject");
            Check(NativeMethods.OpenClipboard(owner), "open for private format");
            try
            {
                Check(NativeMethods.EmptyClipboard(), "empty private clipboard");
                IntPtr data = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr(4));
                Check(NativeMethods.SetClipboardData(privateFormat, data) != IntPtr.Zero, "set private format");
            }
            finally { NativeMethods.CloseClipboard(); }
            Check(!ClipboardHelper.TrySnapshot(owner, new List<ClipboardHelper.ClipSlot>(), out sequence), "skip unsupported format");
            Check(NativeMethods.IsClipboardFormatAvailable(privateFormat), "private format survived");
        }

        private static void CheckReasoningSlider()
        {
            var stops = new[] { "off", "low", "medium", "high", "xhigh", "max" }
                .Select(id => new SliderStopItem { Id = id, Label = EffortLabels.Format(id, id) }).ToList();
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                var header = Rectangle.Round(new RectangleF(6 * scale, 0, 230 * scale, 44 * scale));
                var track = new RectangleF(6 * scale, 55 * scale, 230 * scale, 24 * scale);
                Check(ReasoningSliderPainter.ModelButton(header, scale).Bottom < track.Top, "model picker stays above track");
                foreach (int count in new[] { 2, 3, 6, 8 })
                {
                    for (int i = 0; i < count; ++i)
                    {
                        float x = ReasoningSliderPainter.GetStopX(track, count, i);
                        Check(ReasoningSliderPainter.MapClientXToStop(track, count, (int)Math.Round(x)) == i, "stop hit testing");
                    }
                    float previous = ReasoningSliderPainter.ComputeMagneticDragX(track, count, -10);
                    for (int x = 0; x <= track.Right + 10; ++x)
                    {
                        float next = ReasoningSliderPainter.ComputeMagneticDragX(track, count, x);
                        Check(next >= previous && next - previous < 1.5f, "drag cannot jump between steps");
                        previous = next;
                    }
                    Check(Math.Abs(previous - 223 * scale) < 0.01f, "thumb stops 13 dip from right end");
                }
                foreach (bool dark in new[] { false, true })
                using (var bmp = new Bitmap((int)(245 * scale), (int)(86 * scale)))
                using (var g = Graphics.FromImage(bmp))
                {
                    var theme = new ThemePalette(dark);
                    g.Clear(theme.Surface);
                    ReasoningSliderPainter.Draw(g, header, track, stops, 4, -1, false, -1, theme, scale, 0, "Test model", false, false);
                    for (int left = 0; left < 23 * scale; ++left)
                        for (int top = 0; top < 22 * scale; ++top)
                            Check(bmp.GetPixel(left, top).ToArgb() == theme.Surface.ToArgb(), "no speed control in the effort header");
                    int y = (int)(67 * scale);
                    var blue = Color.FromArgb(2, 133, 255).ToArgb();
                    Check(bmp.GetPixel((int)(45 * scale), y).ToArgb() == blue, "filled track color");
                    Check(bmp.GetPixel((int)(182 * scale), y).ToArgb() == Color.White.ToArgb(), "white thumb at fifth stop");
                    Check(bmp.GetPixel((int)(211 * scale), y).ToArgb() != blue, "unfilled tail");
                    Check(bmp.GetPixel((int)(60 * scale), y).ToArgb() != blue, "filled stop dot");
                    Check(bmp.GetPixel((int)(45 * scale), (int)(57 * scale)).ToArgb() == blue, "24 dip capsule");
                    g.Clear(theme.Surface);
                    ReasoningSliderPainter.Draw(g, header, track, stops.Take(1).ToList(), 0, -1, false, -1, theme, scale, 0, "Fixed", false, false);
                    Check(bmp.GetPixel((int)(19 * scale), y).ToArgb() == Color.White.ToArgb(), "fixed off stays at the left");
                }
            }
        }

        private static void CheckMenus()
        {
            foreach (bool dark in new[] { false, true })
            {
                var palette = new ThemePalette(dark);
                foreach (var field in typeof(ThemePalette).GetFields().Where(f => f.FieldType == typeof(Color)))
                {
                    var color = (Color)field.GetValue(palette);
                    Check(color.R == color.G && color.G == color.B, "non-neutral theme color " + field.Name);
                }
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                using (var font = new Font(NativeMethods.UiFontName, 13 * scale, GraphicsUnit.Pixel))
                using (var menu = new ContextMenuStrip())
                {
                    var renderer = new MenuRenderer(palette, scale);
                    var history = new MenuEntry("问答记录", "history", "32 轮");
                    var context = new MenuEntry("补充语境…", "context");
                    var templates = new MenuEntry("切换模板", "templates");
                    var active = new MenuEntry("A&B") { Checked = true };
                    var other = new MenuEntry(new string('文', 60));
                    bool clicked = false;
                    other.Click += (s, e) => clicked = true;
                    templates.DropDownItems.AddRange(new ToolStripItem[] { active, other });
                    menu.Items.AddRange(new ToolStripItem[] { history, context, new ToolStripSeparator(), templates });
                    renderer.Apply(menu, font);
                    menu.Size = menu.GetPreferredSize(Size.Empty);
                    Check(!menu.ShowImageMargin && !menu.ShowCheckMargin && history.ReserveIcon, "single shared icon column");
                    Check(history.DetailWidth > 0 && menu.Width <= 190 * scale && menu.Region != null, "compact menu and turn count");
                    Check(templates.DropDown.Renderer == renderer && other.ReserveIcon && other.AccessibleName == other.Label,
                        "submenu uses the same renderer and preserves accessible names");
                    Check(!menu.ShowItemToolTips && !templates.DropDown.ShowItemToolTips, "no system popups on long menu entries");
                    using (var label = MiniTooltipForm.RenderLabel("翻译", palette, scale, 320))
                    using (var longLabel = MiniTooltipForm.RenderLabel("仅处理开头\r\n" + other.Label, palette, scale, 160))
                    {
                        Check(longLabel.Width <= 160 && label.Height == longLabel.Height, "icon labels stay on one line");
                        Check(label.GetPixel(0, 0).A == 0, "rounded transparent label corners");
                        Check(label.GetPixel((int)(9 * scale), label.Height / 2).ToArgb() == palette.Surface.ToArgb(),
                            "label follows the current theme surface");
                        var area = new Rectangle(-800, 0, 800, 600);
                        var edge = new Rectangle(-35, 560, 32, 35);
                        var bounds = MiniTooltipForm.LabelBounds(edge, Rectangle.Empty, area, longLabel.Size, scale);
                        Check(area.Contains(bounds) && bounds.Bottom < edge.Top, "label flips at the lower screen edge");
                        var slot = new Rectangle(-800, 100, 32, 35);
                        var drawer = new Rectangle(-800, 140, 240, 150);
                        bounds = MiniTooltipForm.LabelBounds(slot, drawer, area, longLabel.Size, scale);
                        Check(!bounds.IsEmpty && area.Contains(bounds) && !bounds.IntersectsWith(drawer), "label avoids the model drawer");
                    }
                    Check(active.Checked && active.AccessibleName == "A&B", "active option with literal ampersand");
                    context.Select();
                    using (var image = new Bitmap(menu.Width, menu.Height))
                    {
                        menu.DrawToBitmap(image, menu.ClientRectangle);
                        int y = context.Bounds.Top + context.Height / 2;
                        foreach (int x in new[] { 2, menu.Width - 3 })
                            Check(image.GetPixel(x, y).ToArgb() == palette.Surface.ToArgb(), "inset highlight");
                        Check(image.GetPixel((int)(9 * scale), y).ToArgb() == palette.HoverBg.ToArgb(), "neutral highlight");
                    }
                    other.PerformClick();
                    Check(clicked, "submenu click");
                    renderer.Apply(menu, font, (int)(380 * scale));
                    Check(menu.MinimumSize.Width == (int)(380 * scale), "workspace menu follows the field");
                }
            }
        }

        private static void CheckTemplates()
        {
            var config = new HelperConfig();
            foreach (string action in new[] { "translate", "explain", "optimize" })
            {
                var templates = config.GetTemplatesForAction(action);
                Check(templates.Count == 5 && templates.Select(t => t.Id).Distinct().Count() == 5, action + " embedded templates");
                Check(templates.All(t => t.IsBuiltin && t.Label.Length > 0 && t.Description.Length > 0 && t.Prompt.Length > 0), action + " content");
                Check(templates[0].Id == "general" && config.ActionConfigs[action].Prompt == templates[0].Prompt, action + " default");
            }
            var original = config.FindBuiltInTemplate("translate", "general");
            Check(original.Label == "通用翻译" && original.Prompt.Contains("{{TARGET_RULE}}"), "Chinese labels and target rule");
            config.ActionConfigs["translate"].CustomTemplates.Add(new PromptTemplateEntry
            {
                Id = "general", Label = "自定义", Prompt = "自己的模板"
            });
            var edited = config.FindTemplate("translate", "general");
            Check(edited.IsModified && edited.Prompt == "自己的模板" && edited.Description == original.Description, "template override");
            Check(config.FindBuiltInTemplate("translate", "general").Prompt != edited.Prompt, "built-in remains unchanged");
        }

        private static void CheckFollowups()
        {
            var config = new HelperConfig();
            var replies = new List<Dictionary<string, object>>();
            int requests = 0;
            using (var win = new ResultWindowForm(config, "optimize", "第一段", "run0", null,
                new Point(20, 20), w => w.BeginStreamingState("run" + (++requests)), w => {}))
            {
                win.Connect(replies.Add, new ModelCatalogCache(), null, "demo.exe");
                var done = new Dictionary<string, object> { { "provider", "p" }, { "model", "m" }, { "firstTextMs", 300 } };
                win.AppendDelta("初稿");
                win.SetPaintTimeForTest(320);
                win.CompleteTurn(done);
                win.CompleteTurn(done);
                win.ReportProgress("late progress");
                Check(win.FooterForTest.Contains("首字 320 ms"), "show actual first paint and ignore stale progress");
                Check(win.TurnCount == 1 && replies.Count == 0, "no automatic save");
                win.Ask("精简");
                var payload = win.RunPayload();
                Check((string)payload["followup"] == "精简" && ((Array)payload["turns"]).Length == 1, "follow-up pairs");
                win.AppendDelta("修改稿");
                win.CompleteTurn(done);
                Check(win.FooterForTest.Contains("首字 300 ms"), "clear first paint on follow-up and fall back to host time");
                Check(win.TurnCount == 2, "two turns");
                var controls = win.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<Button>());
                Check(controls.Any(b => b.Text == "保存到对话") && controls.Any(b => b.Text == "追问"), "window commands");
                var save = controls.Single(b => b.Text == "保存到对话");
                Check(save.AccessibleDescription.Contains("工作区"), "workspace destination is accessible");
                win.Connect(replies.Add, new ModelCatalogCache(), new SelectionOrigin(), "demo.exe");
                int normal = win.Width;
                foreach (var width in new[] { win.MinimumSize.Width, normal, normal + 200 })
                {
                    win.Width = width;
                    var bar = controls.Single(b => b.Text == "关闭").Parent;
                    var buttons = bar.Controls.OfType<Button>().OrderBy(b => b.Left).ToArray();
                    Check(buttons.Length == 7, "command count with editable selection");
                    int edge = 0;
                    foreach (var b in buttons)
                    {
                        Check(b.Left >= edge && b.Right <= bar.Width && b.Height > 0, "commands must not overlap " + b.Text);
                        Check(b.AccessibleName == b.Text, "accessible name follows current state");
                        edge = b.Right;
                    }
                }
                win.Width = normal;
                var targets = new Dictionary<string, object> { { "workspaces", new object[] {
                    new Dictionary<string, object> { { "id", "other" }, { "title", "其他" }, { "path", "other" } },
                    new Dictionary<string, object> { { "id", "w" }, { "title", "测试" }, { "path", "sample" } }
                } } };
                foreach (bool confirm in new[] { false, true })
                {
                    win.RequestSave();
                    Check(!save.Enabled && save.Text == "保存中…", "pending save feedback");
                    Check(replies.Count == 1 && (string)replies[0]["type"] == "workspaces" && !replies[0].ContainsKey("turns"), "query workspaces without text");
                    replies.Clear();
                    using (var check = new System.Windows.Forms.Timer { Interval = 40 })
                    {
                        check.Tick += (s, e) => {
                            var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "保存到对话");
                            if (dialog == null) return;
                            check.Stop();
                            Check(dialog.Controls.OfType<Label>().Any(l => l.Text.Contains("DSH 工作区") && l.Text.Contains("2 轮")),
                                "save destination and scope in the confirmation dialog");
                            var button = dialog.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<Button>())
                                .Single(b => b.Text == (confirm ? "保存到对话" : "取消"));
                            if (confirm)
                            {
                                var picker = dialog.Controls.OfType<UiButton>().Single(b => b.Dropdown);
                                Check(!button.Enabled, "require an explicit workspace when several exist");
                                picker.ContextMenuStrip.Items[1].PerformClick();
                                Check(button.Enabled && picker.Text.Contains("测试"), "enable saving after selection");
                                Check(picker.Bottom <= button.Parent.Top, "workspace picker must not collide with buttons");
                            }
                            button.PerformClick();
                        };
                        check.Start();
                        win.ChooseWorkspace(targets);
                    }
                    Check(replies.Count == (confirm ? 1 : 0), "confirmation gate");
                    if (!confirm) Check(save.Enabled && save.Text == "保存到对话", "cancel restores save command");
                }
                Check((string)replies[0]["workspaceId"] == "w" && ((Array)replies[0]["turns"]).Length == 2, "save both completed turns");
                win.Saved(new Dictionary<string, object> { { "id", "saved" } });
                Check(!save.Enabled && save.Text == "已保存", "successful save feedback");
                win.RequestSave();
                Check(replies.Count == 1, "prevent duplicate save");
                replies.Clear();

                var catalog = new ModelCatalogCache();
                catalog.Models.Add(new CatalogModelItem { Provider = "other", ProviderName = "other", Id = "other", Name = "other" });
                win.Connect(replies.Add, catalog, null, "demo.exe");
                win.OptionsForTest().Single(b => b.Label == "换模型重试").DropDownItems[0].PerformClick();
                Check((bool)win.RunPayload()["useConfiguredModel"], "default model retry must bypass previous route");
                win.AppendDelta("默认模型结果");
                win.CompleteTurn(done);
                Check(win.TurnCount == 2, "retry replaces the last turn");
                for (int i = 2; i < 32; i++)
                {
                    win.Ask("追问");
                    Check(!win.RunPayload().ContainsKey("useConfiguredModel"), "normal follow-up stays on its model");
                    win.AppendDelta("答");
                    win.CompleteTurn(done);
                }
                int before = requests;
                win.Ask("越界");
                Check(requests == before && win.TurnCount == 32, "do not issue a 33rd request");
                var options = win.OptionsForTest().Select(b => b.Label).ToArray();
                Check(options.SequenceEqual(new[] { "问答记录", "换模型重试" }), "keep history and retry at limit");
                Check(!controls.Single(b => b.Text == "追问").Enabled && controls.Single(b => b.Text == "保存到对话").Enabled,
                    "full conversations stay saveable");
                win.CloseAndWipe();
                Check(win.TurnCount == 0 && win.SourceText == null && replies.Count == 0, "clears temporary history");
            }
        }

        private static void CheckPartialResult()
        {
            var config = new HelperConfig();
            int closed = 0;
            using (var win = new ResultWindowForm(config, "translate", "sample", "fixture", null,
                new Point(20, 20), w => {}, w => closed++))
            {
                var body = win.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<RichTextBox>()).Single();
                GC.KeepAlive(body.Handle); // Render into a hidden RichEdit without taking desktop focus.
                win.AppendDelta("Partial translation");
                win.MarkError("Output limit");
                win.RefreshTheme(config);
                Check(body.Text.Contains("Partial translation") && body.Text.Contains("Output limit"), "partial result and status");
                win.CloseAndWipe();
                Check(win.IsWiped && win.SourceText == null && closed == 1, "close cancels and releases text once");
            }
        }
    }
}
