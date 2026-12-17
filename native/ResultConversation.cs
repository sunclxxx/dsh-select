using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DshSelect
{
    internal sealed partial class ResultWindowForm
    {
        private readonly DoubleBufferedPanel _commandBar = new DoubleBufferedPanel(), _composer = new DoubleBufferedPanel();
        private readonly Label _hint = new Label { Text = "Enter 发送 · Shift + Enter 换行" };
        private readonly TextBox _question = new TextBox();
        private MenuRenderer _menuRenderer;
        private readonly ContextMenuStrip _popup = new ContextMenuStrip();
        private readonly List<Dictionary<string, string>> _turns = new List<Dictionary<string, string>>();
        private const string SaveLabel = "保存到对话";
        private UiButton _close, _ask, _compare, _save, _modeButton, _replace, _more, _submit, _suggest;
        private Action<Dictionary<string, object>> _send;
        private ModelCatalogCache _catalog;
        private SelectionOrigin _origin;
        private Font _commandsFont;
        private string _mode, _status = "", _audit = "", _app = "", _context = "", _template = "";
        private string _pendingQuestion = "", _saveId = "", _savedId = "";
        private bool _editingLast, _stopped, _saveBusy, _modal, _composerOpen, _replacing, _released;
        private const int MaxTurns = 32;
        private const int MaxConversationLength = 256000;
        private bool CanAppendTurn { get { return _turns.Count < MaxTurns; } }
        private bool _segmented, _omitted, _useConfiguredModel;
        private string[] _preserve = new string[0];
        private readonly Timer _saveTimer = new Timer { Interval = 15000 };
        private int ComposerHeight { get { return _composerOpen ? _composer.Height : 0; } }
        public bool Interacting { get { return _modal || _popup.Visible || _replacing || _saveBusy; } }
        internal int TurnCount { get { return _turns.Count; } }
        private int Px(int n) { return NativeMethods.Scale(n, _scale); }
        private string ModeName { get { string label; return _config.Modes.TryGetValue(_mode, out label) ? label : "严格保真"; } }

        public void Connect(Action<Dictionary<string, object>> send, ModelCatalogCache catalog, SelectionOrigin origin, string app)
        {
            _catalog = catalog;
            _send = send;
            _origin = origin;
            _app = app;
            UpdateCommands();
        }

        private UiButton Command(Panel parent, string label, Action callback)
        {
            var b = new UiButton(_palette, _scale) { Text = label, ForeColor = _palette.TextSecondary };
            b.Click += (sender, args) => { if (!_wiped) callback(); };
            parent.Controls.Add(b);
            return b;
        }

        private void InitConversation()
        {
            _mode = _config.Optimization;
            _saveTimer.Tick += (s, e) => {
                _saveTimer.Stop();
                if (!_saveBusy || _wiped) return;
                _saveBusy = false;
                Status("保存状态未知，请在 DSH 中核对后重试");
                UpdateCommands();
            };
            _commandBar.Dock = DockStyle.Top;
            _composer.Dock = DockStyle.Bottom;
            _composer.Visible = false;
            _modeButton = Command(_commandBar, "优化模式", ShowModes);
            _compare = Command(_commandBar, "对照", () => ShowTranscript(false));
            _ask = Command(_commandBar, "追问", () => { if (_isStreaming) StopGeneration(); else ShowComposer(!_composerOpen); });
            _save = Command(_commandBar, SaveLabel, RequestSave);
            _replace = Command(_commandBar, "替换", ReplaceOriginal);
            _more = Command(_commandBar, "更多", ShowOptions);
            _submit = Command(_composer, "发送", () => Ask(_question.Text));
            _suggest = Command(_composer, "快捷追问", ShowSuggestions);
            _close = Command(_commandBar, "关闭", CloseAndWipe);
            _close.IconOnly = _more.IconOnly = true;
            _close.Icon = "close";
            _more.Icon = "more";
            _compare.Icon = "compare";
            _save.Icon = "save";
            _modeButton.Soft = true;
            _submit.Primary = _suggest.Outline = true;
            _submit.Icon = "send";
            _commandBar.MouseDown += DragSurface_MouseDown;
            _commandBar.ShouldPassThroughHitTest = _contentHost.ShouldPassThroughHitTest;
            _composer.ShouldPassThroughHitTest = _contentHost.ShouldPassThroughHitTest;
            _commandBar.Paint += (s, e) => {
                using (var line = new Pen(_palette.Separator))
                    e.Graphics.DrawLine(line, 0, _commandBar.Height - 1, _commandBar.Width, _commandBar.Height - 1);
            };
            _composer.Paint += (s, e) => {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var bounds = Rectangle.Inflate(_question.Bounds, Px(10), Px(8));
                PixelIcons.Box(e.Graphics, bounds, Px(10), _palette.SurfaceSubtle,
                    _question.Focused ? _palette.Accent : _palette.Border);
            };
            _question.GotFocus += (s, e) => { _composer.Invalidate(); _hint.Hide(); };
            _question.LostFocus += (s, e) => { _composer.Invalidate(); _hint.Visible = _question.TextLength == 0; };
            _question.TextChanged += (s, e) => { _hint.Visible = !_question.Focused && _question.TextLength == 0; };
            _hint.Click += (s, e) => _question.Focus();
            _question.Multiline = true;
            _question.AcceptsReturn = true;
            _question.MaxLength = 4000;
            _question.BorderStyle = BorderStyle.None;
            _question.AccessibleName = "临时追问，Enter 发送，Shift + Enter 换行";
            _question.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Ask(_question.Text); }
            };
            _composer.Controls.Add(_hint);
            _composer.Controls.Add(_question);
            _close.AccessibleDescription = "Esc 关闭结果窗";
            _more.AccessibleDescription = "问答记录、模型、模板与上下文";
            _compare.AccessibleDescription = "对照原文与当前结果";
            _save.AccessibleDescription = "选择 DSH 工作区并确认后，新建对话";
            _replace.AccessibleDescription = "核对原选区并确认替换，可在原应用撤销";
            _question.AccessibleDescription = "追问沿用首轮和最近 5 轮问答";
            _footerPanel.AccessibleName = "复制、重新生成、置顶";
            Controls.Add(_composer);
            _composer.BringToFront();
            _contentHost.BringToFront();
            Controls.Add(_commandBar);
            _commandBar.SizeChanged += (s, e) => ArrangeCommands();
            _composer.SizeChanged += (s, e) => ArrangeCommands();
        }

        private void ArrangeCommands()
        {
            if (_released || _submit == null) return;
            // Lay out from the right so optional replacement and long mode names never cover close.
            int x = _commandBar.Width - Px(7);
            bool compact = _commandBar.Width < Px(_origin == null ? 418 : 462);
            _ask.Icon = compact || _isStreaming ? "" : "chat";
            _compare.Icon = compact ? "" : "compare";
            _save.Icon = compact ? "" : "save";
            foreach (var b in new[] { _close, _more, _save, _replace, _compare, _ask })
            {
                if (b == _replace && _origin == null) continue;
                int w = Px(b.IconOnly ? 26 : b == _save ? (compact ? 81 : 101) :
                    b == _replace ? 38 : compact ? 39 : 57);
                x -= w;
                b.SetBounds(x, Px(7), w, Px(28));
                x -= Px(2);
            }
            _modeButton.SetBounds(Px(9), Px(7), Math.Max(1, Math.Min(Px(_actionId == "translate" || _actionId == "explain" ? 66 : 108), x - Px(11))), Px(28));
            int right = _composer.Width - Px(90);
            _question.SetBounds(Px(19), Px(13), Math.Max(20, right - Px(36)), Px(47));
            _hint.SetBounds(_question.Left, _question.Top, _question.Width, Px(23));
            _suggest.SetBounds(right, Px(5), Px(78), Px(28));
            _submit.SetBounds(right, Px(39), Px(78), Px(29));
        }

        private void StyleConversation()
        {
            var prior = _commandsFont;
            _commandsFont = new Font("Microsoft YaHei UI", 13f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _commandBar.Height = Px(42);
            _composer.Height = Px(73);
            foreach (var panel in new[] { _commandBar, _composer })
            {
                panel.BackColor = _palette.Surface;
                foreach (Control c in panel.Controls)
                {
                    c.Font = _commandsFont;
                    c.ForeColor = c == _hint ? _palette.TextMuted : c == _question ? _palette.TextPrimary : _palette.TextSecondary;
                    c.BackColor = c == _question || c == _hint ? _palette.SurfaceSubtle : _palette.Surface;
                    var b = c as UiButton;
                    if (b != null) { b.Palette = _palette; b.ScaleFactor = _scale; b.Invalidate(); }
                }
            }
            _popup.Font = _commandsFont;
            _menuRenderer = new MenuRenderer(_palette, _scale);
            if (prior != null) prior.Dispose();
            ArrangeCommands();
            UpdateCommands();
        }

        private void UpdateCommands()
        {
            if (_wiped) return;
            bool available = !_saveBusy && !_replacing;
            bool complete = !_isStreaming && !_isError && !_stopped && _turns.Count > 0;
            bool modes = _actionId == "optimize";
            _modeButton.Icon = modes ? "optimize" : _actionId == "translate" || _actionId == "explain" ? _actionId : "";
            _modeButton.Caption = !modes;
            _modeButton.TabStop = _modeButton.Dropdown = modes;
            _modeButton.AccessibleRole = modes ? AccessibleRole.ButtonDropDown : AccessibleRole.StaticText;
            _modeButton.Text = modes ? ModeName : _config.ActionLabel(_actionId);
            _modeButton.Enabled = modes && available && !_isStreaming && CanAppendTurn;
            _modeButton.AccessibleDescription = modes ? "切换优化模式，或指定逐字保留的片段" : null;
            _ask.Primary = !_isStreaming && !_composerOpen;
            _ask.Soft = _composerOpen || _isStreaming;
            _ask.Text = _isStreaming ? "停止" : _composerOpen ? "收起" : "追问";
            _ask.Enabled = available && (_isStreaming || _composerOpen || (_turns.Count > 0 && CanAppendTurn));
            _ask.ForeColor = _isStreaming ? _palette.ErrorFg : _palette.Accent;
            _compare.Enabled = !_isStreaming && _hasTextDelta;
            _compare.Text = _audit.Length > 0 ? "核对" : "对照";
            _compare.ForeColor = _audit.Length > 0 ? _palette.ErrorFg : _palette.TextPrimary;
            _more.Enabled = available && !_isStreaming;
            _replace.Visible = _origin != null;
            ArrangeCommands();
            _replace.Enabled = complete && available && _origin != null && !_omitted && !SelectionTruncated && (_actionId != "optimize" || _mode != "review");
            _save.Text = _saveBusy ? "保存中…" : _savedId.Length > 0 ? "已保存" : SaveLabel;
            _save.Enabled = available && !_isStreaming && _turns.Count > 0 && _savedId.Length == 0;
            _suggest.Enabled = _submit.Enabled = !_isStreaming && available && _turns.Count > 0 && CanAppendTurn;
            _commandBar.Invalidate(true);
            _footerPanel.Invalidate();
        }

        public void ReportProgress(string text)
        {
            if (_isStreaming && !_stopped && !_wiped) Status(text);
        }

        private void Status(string text)
        {
            _status = text;
            _footerPanel.AccessibleDescription = text;
            _footerPanel.Invalidate();
        }

        private void ShowComposer(bool open)
        {
            int old = ComposerHeight;
            _composerOpen = open;
            _composer.Visible = open;
            int delta = ComposerHeight - old;
            _targetAutoHeight += delta;
            int h = Height + delta;
            UpdateSizeLimitsForCurrentScreen();
            var area = Screen.FromControl(this).WorkingArea;
            Height = Math.Min(area.Height, h);
            if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            UpdateCommands();
            if (open) _question.Focus();
        }

        private void StopGeneration()
        {
            if (!_isStreaming || _wiped) return;
            _send(new Dictionary<string, object> { { "type", "cancel" }, { "requestId", _requestId } });
            _stopped = true;
            _isStreaming = false;
            _renderTimer.Stop();
            RenderCurrent();
            Status("已停止 · 本轮未加入对话");
            UpdateCommands();
        }

        internal void Ask(string text)
        {
            if (_wiped || _isStreaming || _saveBusy || _turns.Count == 0 || string.IsNullOrWhiteSpace(text)) return;
            if (!CanAppendTurn) { Status("已达 32 轮，请新建选区"); return; }
            _useConfiguredModel = false;
            _pendingQuestion = text.Trim();
            _editingLast = false;
            _question.Clear();
            _audit = "";
            _onRefreshRequested(this);
        }

        private void Regenerate()
        {
            if (_isStreaming) StopGeneration();
            else if (!_stopped && !_isError && _turns.Count > 0) _editingLast = true;
            _audit = "";
            _onRefreshRequested(this);
        }

        // The first request needs no UI state. It can travel through the pipe
        // while WinForms creates the window and loads RichEdit for the first time.
        internal static Dictionary<string, object> InitialRunPayload(string id, string action, string source,
            RunModelOverride once, string app, string mode)
        {
            var payload = new Dictionary<string, object> {
                { "type", "run" }, { "requestId", id }, { "action", action }, { "text", source },
                { "app", app }, { "mode", mode }
            };
            if (once != null) payload["override"] = once.ToPayload();
            return payload;
        }

        public Dictionary<string, object> RunPayload()
        {
            var payload = InitialRunPayload(_requestId, _actionId, _sourceText, _runOverride, _app, _mode);
            payload["templateId"] = _template;
            payload["context"] = _context;
            payload["preserve"] = _preserve;
            payload["segmented"] = _segmented;
            if (_pendingQuestion.Length > 0)
            {
                payload["turns"] = _turns.Take(_turns.Count - (_editingLast ? 1 : 0)).ToArray();
                payload["followup"] = _pendingQuestion;
                if (_useConfiguredModel && _runOverride == null) payload["useConfiguredModel"] = true;
            }
            return payload;
        }

        public void CompleteTurn(Dictionary<string, object> msg)
        {
            if (_wiped || !_isStreaming || _stopped) return;
            string provider = HelperConfig.Field(msg, "provider"), model = HelperConfig.Field(msg, "model");
            string question = _pendingQuestion;
            if (question.Length == 0)
            {
                string label = _config.ActionLabel(_actionId) + (_actionId == "optimize" ? " · " + ModeName : "");
                question = "【" + label + "】\n" + _sourceText;
                if (_context.Length > 0) question += "\n\n补充语境\n" + _context;
                if (_preserve.Length > 0) question += "\n\n逐字保留\n" + string.Join("\n", _preserve);
            }
            int keep = _turns.Count - (_editingLast ? 1 : 0);
            int retained = _turns.Take(keep).Sum(t => t["question"].Length + t["answer"].Length);
            if (retained + question.Length + _fullBuffer.Length > MaxConversationLength)
            {
                MarkError("对话超过 256000 字符，本轮仅供查看和复制。请保存之前的问答并新建选区。");
                return;
            }
            var turn = new Dictionary<string, string> {
                { "question", question }, { "answer", _fullBuffer.ToString() }, { "provider", provider }, { "model", model }
            };
            if (_editingLast && _turns.Count > 0) _turns[_turns.Count - 1] = turn;
            else _turns.Add(turn);
            _editingLast = false;
            _saveId = Guid.NewGuid().ToString("N");
            _savedId = "";
            _audit = AuditText(msg);
            _omitted = _preserve.Any(phrase => !turn["answer"].Contains(phrase));
            if (_pendingQuestion.Length == 0 && _mode != "review" && _omitted && _audit.Length == 0)
                _audit = "指定片段缺失，已禁用替换。";
            string status = "第 " + _turns.Count + " 轮";
            if (_firstPaintMs >= 0) status += "  ·  首字 " + _firstPaintMs + " ms";
            else if (msg.ContainsKey("firstTextMs")) status += "  ·  首字 " + msg["firstTextMs"] + " ms";
            var item = _catalog == null ? null : _catalog.FindModel(provider, model);
            status += "  ·  " + (item == null || string.IsNullOrWhiteSpace(item.Name) ? model : item.Name);
            if (!CanAppendTurn) status = "已达 32 轮  ·  可保存对话或新建选区";
            Status((_audit.Length > 0 ? "请核对约束  ·  " : "") + status);
            MarkDone();
        }

        internal static string AuditText(Dictionary<string, object> msg)
        {
            object value;
            if (!msg.TryGetValue("audit", out value)) return "";
            var data = value as Dictionary<string, object>;
            if (data == null) return "";
            var hints = new List<string>();
            foreach (string key in new[] { "omitted", "missing", "added" })
            {
                if (!data.TryGetValue(key, out value) || !(value is System.Collections.IEnumerable)) continue;
                var items = ((System.Collections.IEnumerable)value).Cast<object>().OfType<string>().ToArray();
                if (items.Length > 0) hints.Add((key == "omitted" ? "未保留指定片段，已禁用替换  " :
                    key == "missing" ? "可能遗漏或改写  " : "新增或改写  ") + string.Join("  ·  ", items));
            }
            return string.Join("\n", hints);
        }

        private void RestartOriginal()
        {
            if (!CanAppendTurn) { Status("已达 32 轮，请新建选区"); return; }
            _pendingQuestion = "";
            _audit = "";
            _editingLast = false;
            _onRefreshRequested(this);
        }

        private void AddOption(ToolStripItemCollection list, string label, Action action, bool check = false, string icon = "", string detail = "")
        {
            var item = new MenuEntry(label, icon, detail) { Checked = check };
            item.Click += (s, e) => { if (!_wiped && !_isStreaming && !_saveBusy) action(); };
            list.Add(item);
        }

        private void OpenMenu(Button anchor)
        {
            StyleMenu(_popup);
            if (_captureMenu != null) { _captureMenu(_popup); return; }
            int left = anchor == _more || anchor == _suggest ? anchor.Width - _popup.MinimumSize.Width : 0;
            _popup.Show(anchor, new Point(left, anchor.Height + Px(4)));
        }

        private void StyleMenu(ToolStripDropDown menu)
        {
            _menuRenderer.Apply(menu, _commandsFont);
        }

        private void ResetMenu()
        {
            while (_popup.Items.Count > 0) { var first = _popup.Items[0]; _popup.Items.RemoveAt(0); first.Dispose(); }
        }

        private void ShowModes()
        {
            if (!CanAppendTurn) return;
            ResetMenu();
            foreach (var entry in _config.Modes)
            {
                var mode = entry;
                AddOption(_popup.Items, mode.Value, () => { _mode = mode.Key; RestartOriginal(); }, mode.Key == _mode);
            }
            _popup.Items.Add(new ToolStripSeparator());
            AddOption(_popup.Items, "逐字保留…", ProtectPhrases, icon: "context");
            OpenMenu(_modeButton);
        }

        private void ProtectPhrases()
        {
            using (var window = Dialog("逐字保留 · 提示词优化", 470, 345))
            {
                var original = Editor(_sourceText, true);
                var phrases = Editor(string.Join("\n", _preserve), false);
                window.Controls.Add(Field(phrases, "需原样保留的片段"));
                window.Controls.Add(Note("需原样保留的片段\n每行一个，最多 16 行，每行 180 字。若结果遗漏片段，将禁用替换。", 60));
                window.Controls.Add(Field(original, "原文", 88));
                window.Controls.Add(Note("原文", 24));
                var ok = ConfirmButton(window, "保留并重新优化");
                phrases.TextChanged += (s, e) => {
                    var list = phrases.Lines.Where(line => line.Trim().Length > 0).ToArray();
                    ok.Enabled = list.Length <= 16 && list.All(line => line.Length <= 180 && _sourceText.Contains(line));
                    ok.Text = ok.Enabled ? "保留并重新优化" : "请核对原文和长度";
                };
                if (ShowOwned(window) != DialogResult.OK || _wiped) return;
                _preserve = phrases.Lines.Where(line => line.Trim().Length > 0).Distinct().ToArray();
                if (_mode == "review") _mode = "faithful";
                RestartOriginal();
            }
        }

        private void ShowSuggestions()
        {
            ResetMenu();
            var questions = _actionId == "optimize"
                ? new[] { "在保留全部硬约束的前提下再精简", "只列出遗漏、冲突和待确认需求", "保留原意，改成可直接执行的分步提示词" }
                : _actionId == "translate" ? new[] { "换成自然的学术表达", "解释关键术语和语法", "更简洁，保留原始数字和单位" }
                : new[] { "用更通俗的语言解释", "举一个具体例子", "有哪些常见误区？" };
            foreach (var q in questions) { string question = q; AddOption(_popup.Items, q, () => Ask(question)); }
            OpenMenu(_suggest);
        }

        private void ShowOptions()
        {
            ResetMenu();
            if (_turns.Count > 0)
                AddOption(_popup.Items, "问答记录", () => ShowTranscript(true), icon: "history", detail: _turns.Count + " 轮");
            if (CanAppendTurn) AddOption(_popup.Items, "补充语境…", EditContext, icon: "context");
            if (CanAppendTurn && _actionId == "translate" && _sourceText.Length > 1800)
                AddOption(_popup.Items, _segmented ? "改为单次翻译" : "分段翻译原文（逐段调用模型）", () => {
                    _segmented = !_segmented;
                    RestartOriginal();
                }, icon: "split");
            var choices = _config.GetTemplatesForAction(_actionId);
            bool hasTemplates = CanAppendTurn && choices.Count > 0 && _config.ActionConfigs.ContainsKey(_actionId);
            if (hasTemplates || (_catalog != null && _catalog.Models.Count > 0))
                _popup.Items.Add(new ToolStripSeparator());
            if (hasTemplates)
            {
                var templates = new MenuEntry("切换模板", "templates");
                string active = _template.Length == 0 ? _config.ActionConfigs[_actionId].TemplateId : _template;
                foreach (var entry in choices)
                {
                    var tpl = entry;
                    AddOption(templates.DropDownItems, tpl.Label, () => { _template = tpl.Id; RestartOriginal(); }, tpl.Id == active);
                }
                _popup.Items.Add(templates);
            }
            if (_catalog != null && _catalog.Models.Count > 0)
            {
                var models = new MenuEntry("换模型重试", "refresh");
                var comparison = CanAppendTurn && _turns.Count > 0 ? new MenuEntry("对比模型结果", "compare") : null;
                AddOption(models.DropDownItems, "使用默认模型", () => {
                    _runOverride = null;
                    _useConfiguredModel = true;
                    Regenerate();
                }, _runOverride == null);
                models.DropDownItems.Add(new ToolStripSeparator());
                var names = _catalog.Models.ToLookup(m => new { m.ProviderName, m.Name });
                foreach (var entry in _catalog.Models)
                {
                    var model = entry;
                    bool duplicate = names[new { model.ProviderName, model.Name }].Count() > 1;
                    string label = string.IsNullOrEmpty(model.Name) || duplicate ? model.Id : model.Name;
                    string provider = string.IsNullOrEmpty(model.ProviderName) ? model.Provider : model.ProviderName;
                    AddOption(models.DropDownItems, label, () => {
                        _runOverride = new RunModelOverride { Provider = model.Provider, Model = model.Id };
                        Regenerate();
                    }, _runOverride != null && _runOverride.Provider == model.Provider && _runOverride.Model == model.Id,
                        detail: provider);
                    if (comparison == null) continue;
                    AddOption(comparison.DropDownItems, label, () => {
                        _runOverride = new RunModelOverride { Provider = model.Provider, Model = model.Id };
                        RestartOriginal();
                    }, detail: provider);
                }
                _popup.Items.Add(models);
                if (comparison != null) _popup.Items.Add(comparison);
            }
            OpenMenu(_more);
        }

        private sealed class DialogWindow : Form
        {
            public int Edge;
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != NativeMethods.WM_NCHITTEST || Edge == 0) return;
                var pt = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                bool left = pt.X < Edge, right = pt.X >= Width - Edge;
                if (pt.Y < Edge)
                    m.Result = (IntPtr)(left ? NativeMethods.HTTOPLEFT : right ? NativeMethods.HTTOPRIGHT : NativeMethods.HTTOP);
                else if (pt.Y >= Height - Edge)
                    m.Result = (IntPtr)(left ? NativeMethods.HTBOTTOMLEFT : right ? NativeMethods.HTBOTTOMRIGHT : NativeMethods.HTBOTTOM);
                else if (left || right) m.Result = (IntPtr)(left ? NativeMethods.HTLEFT : NativeMethods.HTRIGHT);
            }
        }

        private Form Dialog(string title, int width, int height)
        {
            var area = Screen.FromControl(this).WorkingArea;
            var size = new Size(Math.Min(area.Width - 32, Px(width)), Math.Min(area.Height - 32, Px(height + 62)));
            var window = new DialogWindow {
                Text = title, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Edge = Px(6),
                FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None, ClientSize = size,
                MinimumSize = new Size(Math.Min(size.Width, Px(385)), size.Height), BackColor = _palette.Surface,
                ForeColor = _palette.TextPrimary, Font = _commandsFont, TopMost = true, KeyPreview = true,
                Padding = new Padding(Px(16), Px(6), Px(16), Px(12))
            };
            window.Paint += (s, e) => {
                using (var pen = new Pen(_palette.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, window.Width - 1, window.Height - 1);
            };
            window.Resize += (s, e) => window.Invalidate();
            window.HandleCreated += (s, e) => NativeMethods.ApplyWindowChrome(window.Handle, _palette);
            return window;
        }

        private DialogResult ShowOwned(Form window)
        {
            var header = new DoubleBufferedPanel { Dock = DockStyle.Top, Height = Px(46) };
            var close = Command(header, "关闭", () => window.DialogResult = DialogResult.Cancel);
            close.TabStop = false;
            close.Icon = "close";
            close.IconOnly = true;
            close.SetBounds(header.Width - Px(26), Px(4), Px(26), Px(26));
            close.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            header.Paint += (s, e) => {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                PixelIcons.Box(e.Graphics, new Rectangle(0, Px(4), Px(26), Px(26)), Px(7), _palette.AccentSoft, Color.Empty);
                PixelIcons.DrawWhale(e.Graphics, new Rectangle(Px(4), Px(8), Px(18), Px(18)), _palette.Accent, _palette.AccentTrackFill);
                using (var heading = new Font(NativeMethods.UiFontName, 14 * _scale, FontStyle.Bold, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(e.Graphics, window.Text, heading, new Rectangle(Px(32), 0, header.Width - Px(64), Px(34)),
                        _palette.TextPrimary, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                using (var line = new Pen(_palette.Separator))
                    e.Graphics.DrawLine(line, 0, Px(40), header.Width, Px(40));
            };
            header.MouseDown += (s, e) => {
                if (e.Button != MouseButtons.Left) return;
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(window.Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
            };
            window.Controls.Add(header);
            window.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) window.DialogResult = DialogResult.Cancel; };
            _modal = true;
            try
            {
                if (_captureDialog != null) _captureDialog(window);
                return window.ShowDialog(this);
            }
            finally { _modal = false; }
        }

        private Button ConfirmButton(Form window, string label)
        {
            var panel = new DoubleBufferedPanel { Dock = DockStyle.Bottom, Height = Px(47) };
            var ok = Command(panel, label, () => window.DialogResult = DialogResult.OK);
            ok.Primary = true;
            int width = Px(Math.Max(98, label.Length * 14 + 28));
            ok.SetBounds(panel.Width - width, Px(14), width, Px(30));
            ok.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            var cancel = Command(panel, "取消", () => window.DialogResult = DialogResult.Cancel);
            cancel.Outline = true;
            cancel.SetBounds(ok.Left - Px(72), Px(14), Px(64), Px(30));
            cancel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            window.CancelButton = cancel;
            window.Controls.Add(panel);
            return ok;
        }

        private TextBox Editor(string text, bool readOnly)
        {
            var textBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.None,
                Text = SelectionOrigin.Normalize(text).Replace("\n", "\r\n"), ReadOnly = readOnly,
                TabStop = !readOnly, WordWrap = true, BorderStyle = BorderStyle.None, BackColor = _palette.SurfaceSubtle,
                ForeColor = _palette.TextPrimary, HideSelection = false };
            EventHandler fit = (s, e) => {
                if (!textBox.IsHandleCreated || textBox.Width < Px(32) || textBox.Height < Px(18)) return;
                int lines = textBox.GetLineFromCharIndex(textBox.TextLength) + 1;
                var bars = lines * textBox.Font.Height > textBox.ClientSize.Height ? ScrollBars.Vertical : ScrollBars.None;
                if (textBox.ScrollBars != bars) textBox.ScrollBars = bars;
            };
            textBox.HandleCreated += fit;
            textBox.SizeChanged += fit;
            textBox.TextChanged += fit;
            return textBox;
        }

        private Panel Field(Control input, string name, int height = 0)
        {
            var panel = new DoubleBufferedPanel {
                Dock = height > 0 ? DockStyle.Top : DockStyle.Fill, Height = Px(height),
                Padding = new Padding(Px(10), Px(8), Px(10), Px(8))
            };
            input.AccessibleName = name;
            if (input is TextBoxBase)
                input.HandleCreated += (s, e) => NativeMethods.ApplyTextTheme((TextBoxBase)input, _palette);
            input.Dock = DockStyle.Fill;
            input.BackColor = _palette.SurfaceSubtle;
            panel.Controls.Add(input);
            panel.Paint += (s, e) => {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                PixelIcons.Box(e.Graphics, panel.ClientRectangle, Px(9), _palette.SurfaceSubtle,
                    input.Focused ? _palette.Accent : _palette.Border);
            };
            input.GotFocus += (s, e) => panel.Invalidate();
            input.LostFocus += (s, e) => panel.Invalidate();
            return panel;
        }

        private Label Note(string text, int height)
        {
            return new Label { Text = text, UseMnemonic = false, Dock = DockStyle.Top, Height = Px(height),
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = _palette.TextSecondary };
        }

        private UiButton Choice(List<string> items, int selected, Action<int> select)
        {
            var button = new UiButton(_palette, _scale) {
                Text = selected < 0 ? "请选择工作区" : items[selected], Dropdown = true, Outline = true,
                LeftAligned = true, Height = Px(33), Dock = DockStyle.Top, ForeColor = _palette.TextPrimary
            };
            var menu = new ContextMenuStrip();
            button.ContextMenuStrip = menu;
            button.Disposed += (s, e) => menu.Dispose();
            for (int i = 0; i < items.Count; ++i)
            {
                int index = i;
                var option = new MenuEntry(items[i]) { Checked = selected == i };
                menu.Items.Add(option);
                option.Click += (s, e) => {
                    if (selected >= 0) ((ToolStripMenuItem)menu.Items[selected]).Checked = false;
                    selected = index;
                    ((ToolStripMenuItem)menu.Items[index]).Checked = true;
                    button.Text = items[index];
                    select(index);
                };
            }
            menu.Opening += (s, e) => _menuRenderer.Apply(menu, button.Font, button.Width);
            button.Click += (s, e) => {
                menu.Show(button, new Point(0, button.Height + Px(3)));
            };
            button.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Down) { e.Handled = true; button.PerformClick(); }
            };
            return button;
        }

        private static void AppendTranscript(RichTextBox log, string text, Font font, Color ink)
        {
            log.Select(log.TextLength, 0);
            log.SelectionColor = ink;
            log.SelectionFont = font;
            log.SelectedText = text + "\n";
        }

        private void ShowTranscript(bool history)
        {
            using (var window = Dialog(history ? "问答记录" : "原文与结果对照", history ? 490 : 674, history ? 338 : 360))
            {
                if (history)
                {
                    var log = new RichTextBox { Name = "transcript", BorderStyle = BorderStyle.None, DetectUrls = false, Font = _commandsFont,
                        ReadOnly = true, ScrollBars = RichTextBoxScrollBars.Vertical, HideSelection = false };
                    window.Controls.Add(Field(log, "问答记录"));
                    using (var bold = new Font(_commandsFont, FontStyle.Bold))
                    {
                        int number = 0;
                        foreach (var pair in _turns)
                        {
                            AppendTranscript(log, "第 " + (++number) + " 轮   ·   你", bold, _palette.Accent);
                            AppendTranscript(log, pair["question"] + "\n", _commandsFont, _palette.TextPrimary);
                            AppendTranscript(log, pair["model"], bold, _palette.SuccessFg);
                            AppendTranscript(log, pair["answer"] + "\n", _commandsFont, _palette.TextPrimary);
                        }
                    }
                    log.Select(0, 0);
                    log.ScrollToCaret();
                    string state = _savedId.Length > 0 ? "已保存，可在 DSH 工作区继续"
                        : "仅本窗口保留，可在关闭前选择「" + SaveLabel + "」";
                    window.Controls.Add(Note("共 " + _turns.Count + " 轮  ·  " + state, 30));
                }
                else
                {
                    var split = new SplitContainer { TabStop = false, Dock = DockStyle.Fill, Size = window.ClientSize, SplitterWidth = Px(10) };
                    split.SplitterDistance = split.Width / 2;
                    var reference = Editor(_sourceText, true);
                    split.Panel1.Controls.Add(Field(reference, "对照内容"));
                    var sources = new List<string> { "原文  ·  " + _sourceText.Length + " 字符" };
                    for (int i = 0; i < _turns.Count - (_isError || _stopped ? 0 : 1); i++)
                        sources.Add("第 " + (i + 1) + " 轮  ·  " + _turns[i]["model"]);
                    var previous = Choice(sources, 0, i => {
                        reference.Text = SelectionOrigin.Normalize(i > 0 ? _turns[i - 1]["answer"] : _sourceText).Replace("\n", "\r\n");
                    });
                    split.Panel1.Controls.Add(Note("", 8));
                    if (sources.Count > 1) split.Panel1.Controls.Add(previous);
                    else { previous.Dispose(); split.Panel1.Controls.Add(Note(sources[0], 33)); }
                    split.Panel2.Controls.Add(Field(Editor(_fullBuffer.ToString(), true), "当前结果"));
                    split.Panel2.Controls.Add(Note("", 8));
                    split.Panel2.Controls.Add(Note("当前结果  ·  " + _fullBuffer.Length + " 字符", 33));
                    window.Controls.Add(split);
                    if (_actionId == "optimize")
                    {
                        var info = Editor("\n" + (_audit.Length > 0 ? _audit + "\n" : "") +
                            "本地核对仅提示数字、单位、标识符、路径和部分限制词的变化。请自行确认语义及新增要求。", true);
                        info.Dock = DockStyle.Bottom;
                        info.BackColor = _palette.Surface;
                        info.ForeColor = _palette.TextMuted;
                        info.Height = Px(_audit.Length > 0 ? 102 : 62);
                        if (_audit.Length > 0)
                        {
                            info.ForeColor = _palette.ErrorFg;
                            info.TabStop = true;
                            info.AccessibleName = "核对提示";
                        }
                        window.Controls.Add(info);
                    }
                }
                ShowOwned(window);
            }
        }

        private void EditContext()
        {
            using (var window = Dialog("补充语境", 452, 233))
            {
                var box = Editor(_context, false);
                box.MaxLength = 2000;
                window.Controls.Add(Field(box, "补充语境"));
                window.Controls.Add(Note("确认后，以下背景信息将与原选区一起发送给模型。", 44));
                if (_origin != null)
                {
                    var read = new UiButton(_palette, _scale) { Text = "从原文本框读取选区所在行供预览",
                        Dock = DockStyle.Top, Soft = true, Height = Px(34) };
                    read.Click += async (s, e) => {
                        read.Enabled = false;
                        string line = await _origin.VerifyAsync(_sourceText, true);
                        if (window.IsDisposed || _wiped) return;
                        if (!string.IsNullOrEmpty(line)) box.Text = line;
                        else read.Text = "无法核验原选区，请手动填写";
                    };
                    window.Controls.Add(read);
                }
                ConfirmButton(window, "确认并重新生成");
                if (ShowOwned(window) == DialogResult.OK && !_wiped) { _context = box.Text.Trim(); RestartOriginal(); }
            }
        }

        private async void ReplaceOriginal()
        {
            if (_origin == null || _replacing || _wiped || !_replace.Enabled) return;
            using (var window = Dialog("确认替换原选区", 468, 256))
            {
                string text = _fullBuffer.ToString();
                window.Controls.Add(Field(Editor(text, true), "替换内容"));
                if (_audit.Length > 0)
                {
                    var issues = Editor(_audit, true);
                    issues.Dock = DockStyle.Top;
                    issues.Height = Px(64);
                    issues.AccessibleName = "替换前核对";
                    issues.TabStop = true;
                    issues.BackColor = _palette.Surface;
                    issues.ForeColor = _palette.ErrorFg;
                    window.Controls.Add(issues);
                }
                window.Controls.Add(Note("目标  " + _app + "  ·  只替换原选区，不发送消息。", 32));
                ConfirmButton(window, "核验并替换");
                if (ShowOwned(window) != DialogResult.OK || _wiped) return;
                var target = _origin;
                _replacing = true;
                UpdateCommands();
                string verified = await target.VerifyAsync(_sourceText, false);
                if (_wiped) return;
                bool replaced = verified != null && target.ReplaceVerified(text);
                _origin = null;
                _replacing = false;
                Status(replaced ? "已替换 · 可在原应用撤销" : "无法确认替换，请核对原文后手动复制");
                UpdateCommands();
            }
        }

        internal void RequestSave()
        {
            if (_saveBusy || _isStreaming || _saveId.Length == 0 || _savedId.Length > 0) return;
            _saveBusy = true;
            _saveTimer.Start();
            UpdateCommands();
            _send(new Dictionary<string, object> { { "type", "workspaces" }, { "requestId", _requestId } });
        }

        public void ChooseWorkspace(Dictionary<string, object> message)
        {
            if (!_saveBusy || _wiped) return;
            _saveTimer.Stop();
            object items;
            var rows = message.TryGetValue("workspaces", out items) ? items as System.Collections.IEnumerable : null;
            var workspaces = rows == null ? null : rows.OfType<Dictionary<string, object>>().ToList();
            if (workspaces == null || workspaces.Count == 0)
            {
                _saveBusy = false;
                Status("未找到 DSH 工作区，请先在 DSH 中打开工作区");
                UpdateCommands();
                return;
            }
            using (var window = Dialog(SaveLabel, 420, 236))
            {
                var title = new TextBox { Text = "划词 · " + _config.ActionLabel(_actionId) + "  " + DateTime.Now.ToString("MM-dd HH:mm"),
                    Dock = DockStyle.Top, MaxLength = 80, BackColor = _palette.SurfaceSubtle, ForeColor = _palette.TextPrimary };
                title.BorderStyle = BorderStyle.None;
                int selected = workspaces.Count == 1 ? 0 : -1;
                Button ok = null;
                var labels = workspaces.Select(w => HelperConfig.Field(w, "title") + "  ·  " + HelperConfig.Field(w, "path")).ToList();
                var list = Choice(labels, selected, index => { selected = index; ok.Enabled = true; });
                window.Controls.Add(list);
                window.Controls.Add(Note("目标工作区", 32));
                window.Controls.Add(Field(title, "对话标题", 35));
                window.Controls.Add(Note("对话标题", 28));
                window.Controls.Add(Note("将在 DSH 工作区新建对话，含 " + _turns.Count + " 轮问答及语境。\n不保存思考过程、草稿和失败的回答。", 46));
                ok = ConfirmButton(window, SaveLabel);
                ok.Enabled = selected >= 0;
                if (ShowOwned(window) != DialogResult.OK || selected < 0 || _wiped)
                {
                    _saveBusy = false;
                    UpdateCommands();
                    return;
                }
                _saveTimer.Start();
                _send(new Dictionary<string, object> {
                    { "type", "saveConversation" }, { "confirmed", true }, { "requestId", _requestId },
                    { "saveId", _saveId }, { "workspaceId", HelperConfig.Field(workspaces[selected], "id") },
                    { "title", title.Text.Trim() }, { "turns", _turns.ToArray() }
                });
            }
        }

        public void Saved(Dictionary<string, object> msg)
        {
            if (_wiped || !_saveBusy) return;
            _saveTimer.Stop();
            _saveBusy = false;
            _savedId = HelperConfig.Field(msg, "id");
            Status(_savedId.Length > 0 ? "已保存到对话 · " + _turns.Count + " 轮" : HelperConfig.Field(msg, "error"));
            UpdateCommands();
        }

        private void DisposeConversation()
        {
            if (_released) return;
            _released = true;
            _turns.Clear();
            _preserve = new string[0];
            _saveTimer.Dispose();
            _pendingQuestion = _context = _status = _audit = "";
            _question.Clear();
            _question.ClearUndo();
            _origin = null;
            _catalog = null;
            _send = null;
            _popup.Dispose();
            if (_commandsFont != null) _commandsFont.Dispose();
        }
    }
}
