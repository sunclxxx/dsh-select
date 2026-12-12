using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DshSelect
{
    internal sealed partial class ResultWindowForm
    {
        private readonly Panel _commandBar = new Panel(), _composer = new Panel();
        private readonly TextBox _question = new TextBox();
        private readonly ContextMenuStrip _popup = new ContextMenuStrip();
        private readonly List<Dictionary<string, string>> _turns = new List<Dictionary<string, string>>();
        private readonly ToolTip _tips = new ToolTip();
        private Button _ask, _compare, _save, _modeButton, _replace, _more, _submit, _suggest;
        private Action<Dictionary<string, object>> _send;
        private ModelCatalogCache _catalog;
        private SelectionOrigin _origin;
        private Font _commandsFont;
        private string _mode, _status = "", _audit = "", _app = "", _context = "", _template = "";
        private string _pendingQuestion = "", _saveId = "", _savedId = "";
        private bool _editingLast, _stopped, _saveBusy, _modal, _composerOpen, _replacing, _released;
        private bool _segmented, _omitted;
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

        private Button Command(Panel parent, string label, Action callback)
        {
            var b = new Button { Text = label, FlatStyle = FlatStyle.Flat, TabStop = true, UseMnemonic = false,
                Cursor = Cursors.Hand, AccessibleName = label, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderSize = 0;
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
            _save = Command(_commandBar, "保存到 DSH", RequestSave);
            _replace = Command(_commandBar, "替换", ReplaceOriginal);
            _more = Command(_commandBar, "更多", ShowOptions);
            _submit = Command(_composer, "发送", () => Ask(_question.Text));
            _suggest = Command(_composer, "快捷追问", ShowSuggestions);
            _question.Multiline = true;
            _question.AcceptsReturn = true;
            _question.MaxLength = 4000;
            _question.BorderStyle = BorderStyle.FixedSingle;
            _question.ScrollBars = ScrollBars.Vertical;
            _question.AccessibleName = "临时追问，Enter 发送，Shift + Enter 换行";
            _question.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Ask(_question.Text); }
            };
            _composer.Controls.Add(_question);
            Controls.Add(_composer);
            _footerPanel.BringToFront();
            _contentHost.BringToFront();
            Controls.Add(_commandBar);
            _commandBar.SizeChanged += (s, e) => ArrangeCommands();
            _composer.SizeChanged += (s, e) => ArrangeCommands();
            _tips.SetToolTip(_compare, "对照原文和当前结果，检查参数变化");
            _tips.SetToolTip(_save, "选择工作区，另存完整问答到 DSH。默认只在此窗口保留");
            _tips.SetToolTip(_more, "问答记录、模型、模板与上下文");
            _tips.SetToolTip(_question, "Enter 发送，Shift + Enter 换行。追问使用首轮和最近 5 轮。");
        }

        private void ArrangeCommands()
        {
            if (_released || _submit == null) return;
            int x = Px(8);
            foreach (var b in new[] { _modeButton, _ask, _compare, _replace, _save, _more })
            {
                if ((b == _modeButton && _actionId != "optimize") || (b == _replace && _origin == null)) continue;
                int w = Px(b == _save ? 93 : b == _modeButton ? 90 : 48);
                b.SetBounds(x, Px(5), w, Px(27));
                x += w + Px(1);
            }
            _more.Left = Math.Max(_more.Left, _commandBar.Width - _more.Width - Px(8));
            int right = _composer.Width - Px(88);
            _question.SetBounds(Px(12), Px(4), Math.Max(20, right - Px(19)), Px(57));
            _suggest.SetBounds(right, Px(4), Px(78), Px(26));
            _submit.SetBounds(right, Px(34), Px(78), Px(27));
        }

        private void StyleConversation()
        {
            var prior = _commandsFont;
            _commandsFont = new Font("Microsoft YaHei UI", 12f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _commandBar.Height = Px(37);
            _composer.Height = Px(67);
            foreach (var panel in new[] { _commandBar, _composer })
            {
                panel.BackColor = _palette.Surface;
                foreach (Control c in panel.Controls)
                {
                    c.Font = _commandsFont;
                    c.ForeColor = _palette.TextPrimary;
                    c.BackColor = c == _question ? _palette.SurfaceSubtle : _palette.Surface;
                    var b = c as Button;
                    if (b != null) b.FlatAppearance.MouseOverBackColor = _palette.HoverBg;
                }
            }
            _popup.Font = _commandsFont;
            if (prior != null) prior.Dispose();
            ArrangeCommands();
            UpdateCommands();
        }

        private void UpdateCommands()
        {
            if (_wiped) return;
            bool available = !_saveBusy && !_replacing;
            bool complete = !_isStreaming && !_isError && !_stopped && _turns.Count > 0;
            _modeButton.Visible = _actionId == "optimize";
            _modeButton.Text = ModeName + " ▾";
            _modeButton.BackColor = _palette.SurfaceSubtle;
            _modeButton.Enabled = available && !_isStreaming;
            _ask.Text = _isStreaming ? "停止" : _composerOpen ? "收起" : "追问";
            _ask.Enabled = available && (_isStreaming || _turns.Count > 0);
            _ask.ForeColor = _isStreaming ? _palette.ErrorFg : _palette.AccentBlue;
            _compare.Enabled = !_isStreaming && _hasTextDelta;
            _compare.Text = _audit.Length > 0 ? "核对" : "对照";
            _compare.ForeColor = _audit.Length > 0 ? _palette.ErrorFg : _palette.TextPrimary;
            _more.Enabled = available && !_isStreaming;
            _replace.Visible = _origin != null;
            ArrangeCommands();
            _replace.Enabled = complete && available && _origin != null && !_omitted && !SelectionTruncated && (_actionId != "optimize" || _mode != "review");
            _tips.SetToolTip(_replace, _origin == null ? "仅支持可验证的标准文本框，其他应用请使用复制" : "核对原选区并确认替换，可在原应用撤销");
            _save.Text = _saveBusy ? "保存中…" : _savedId.Length > 0 ? "已保存" : "保存到 DSH";
            _save.Enabled = available && !_isStreaming && _turns.Count > 0 && _savedId.Length == 0;
            _suggest.Enabled = _submit.Enabled = !_isStreaming && available && _turns.Count > 0;
            _submit.BackColor = _palette.ActivePillBg;
            _submit.ForeColor = _palette.ActivePillFg;
            _footerPanel.Invalidate();
        }

        public void Status(string text)
        {
            _status = text;
            _tips.SetToolTip(_footerPanel, text);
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
            _revealedLength = _fullBuffer.Length;
            RenderTextSnapshot(_hasTextDelta ? _fullBuffer.ToString() : "已停止生成，可点击刷新重试。", 0, true);
            Status("已停止 · 本轮未加入对话");
            UpdateCommands();
        }

        internal void Ask(string text)
        {
            if (_wiped || _isStreaming || _saveBusy || _turns.Count == 0 || string.IsNullOrWhiteSpace(text)) return;
            if (_turns.Count >= 32) { Status("已达 32 轮，请先保存"); return; }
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

        public Dictionary<string, object> RunPayload()
        {
            var payload = new Dictionary<string, object> {
                { "type", "run" }, { "requestId", _requestId }, { "action", _actionId }, { "text", _sourceText },
                { "app", _app }, { "mode", _mode }, { "templateId", _template }, { "context", _context },
                { "preserve", _preserve }, { "segmented", _segmented }
            };
            if (_runOverride != null) payload["override"] = _runOverride.ToPayload();
            if (_pendingQuestion.Length > 0)
            {
                payload["turns"] = _turns.Take(_turns.Count - (_editingLast ? 1 : 0)).ToArray();
                payload["followup"] = _pendingQuestion;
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
            object ms;
            string status = "第 " + _turns.Count + " 轮  ·  " + model;
            if (msg.TryGetValue("firstTextMs", out ms)) status += "  ·  首字 " + ms + " ms";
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
            if (_turns.Count >= 32) { Status("请先保存对话"); return; }
            _pendingQuestion = "";
            _audit = "";
            _editingLast = false;
            _onRefreshRequested(this);
        }

        private void AddOption(ToolStripItemCollection list, string label, Action action, bool check = false)
        {
            var item = new ToolStripMenuItem(label.Replace("&", "&&")) { Checked = check };
            item.Click += (s, e) => { if (!_wiped && !_isStreaming && !_saveBusy) action(); };
            list.Add(item);
        }

        private void OpenMenu(Button anchor)
        {
            _popup.Show(anchor, new Point(0, anchor.Height));
        }

        private void ResetMenu()
        {
            while (_popup.Items.Count > 0) { var first = _popup.Items[0]; _popup.Items.RemoveAt(0); first.Dispose(); }
        }

        private void ShowModes()
        {
            ResetMenu();
            foreach (var entry in _config.Modes)
            {
                var mode = entry;
                AddOption(_popup.Items, mode.Value, () => { _mode = mode.Key; RestartOriginal(); }, mode.Key == _mode);
            }
            _popup.Items.Add(new ToolStripSeparator());
            AddOption(_popup.Items, "指定逐字保留的片段…", ProtectPhrases);
            OpenMenu(_modeButton);
        }

        private void ProtectPhrases()
        {
            using (var window = Dialog("逐字保留 · 提示词优化", 540, 400))
            {
                var original = Editor(_sourceText, true);
                original.Dock = DockStyle.Top;
                original.Height = Px(128);
                var phrases = Editor(string.Join("\n", _preserve), false);
                window.Controls.Add(phrases);
                window.Controls.Add(Note("\n每行一个原文片段，最多 16 行、每行 180 字。若输出遗漏指定片段，将禁用替换。", 60, false));
                window.Controls.Add(original);
                window.Controls.Add(Note("原文", 24, false));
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
            if (_turns.Count > 0) AddOption(_popup.Items, "查看问答记录  ·  " + _turns.Count + " 轮", () => ShowTranscript(true));
            AddOption(_popup.Items, "补充语境并重新生成…", EditContext);
            if (_actionId == "translate" && _sourceText.Length > 1800)
                AddOption(_popup.Items, _segmented ? "改为单次翻译" : "分段翻译原文（逐段调用模型）", () => {
                    _segmented = !_segmented;
                    RestartOriginal();
                });
            if (_config.ActionConfigs.ContainsKey(_actionId))
            {
                var templates = new ToolStripMenuItem("用其他模板处理原文");
                foreach (var entry in _config.GetTemplatesForAction(_actionId))
                {
                    var tpl = entry;
                    AddOption(templates.DropDownItems, tpl.Label, () => { _template = tpl.Id; RestartOriginal(); }, tpl.Id == _template);
                }
                _popup.Items.Add(templates);
            }
            if (_catalog != null && _catalog.Models.Count > 0)
            {
                var models = new ToolStripMenuItem("切换模型并重试本轮");
                var comparison = new ToolStripMenuItem("另用模型处理原文并保留两版");
                AddOption(models.DropDownItems, "恢复功能默认模型", () => { _runOverride = null; Regenerate(); });
                foreach (var entry in _catalog.Models)
                {
                    var model = entry;
                    AddOption(models.DropDownItems, model.ProviderName + "  /  " + model.Name, () => {
                        _runOverride = new RunModelOverride { Provider = model.Provider, Model = model.Id };
                        Regenerate();
                    });
                    AddOption(comparison.DropDownItems, model.ProviderName + "  /  " + model.Name, () => {
                        _runOverride = new RunModelOverride { Provider = model.Provider, Model = model.Id };
                        RestartOriginal();
                    });
                }
                _popup.Items.Add(models);
                if (_turns.Count > 0) _popup.Items.Add(comparison);
            }
            OpenMenu(_more);
        }

        private Form Dialog(string title, int width, int height)
        {
            var area = Screen.FromControl(this).WorkingArea;
            var size = new Size(Math.Min(area.Width - 36, Px(width)), Math.Min(area.Height - 76, Px(height)));
            return new Form { Text = title, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                ClientSize = size, MinimumSize = new Size(size.Width, size.Height), BackColor = _palette.Surface,
                ForeColor = _palette.TextPrimary, Font = _commandsFont, TopMost = true, KeyPreview = true,
                Padding = new Padding(Px(14)), MinimizeBox = false };
        }

        private DialogResult ShowOwned(Form window)
        {
            _modal = true;
            window.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) window.DialogResult = DialogResult.Cancel; };
            try { return window.ShowDialog(this); }
            finally { _modal = false; }
        }

        private Button ConfirmButton(Form window, string label)
        {
            var panel = new Panel { Dock = DockStyle.Bottom, Height = Px(43) };
            var ok = Command(panel, label, () => window.DialogResult = DialogResult.OK);
            ok.BackColor = _palette.ActivePillBg;
            ok.ForeColor = _palette.ActivePillFg;
            ok.SetBounds(panel.Width - Px(152), Px(8), Px(150), Px(33));
            ok.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            var cancel = Command(panel, "取消", () => window.DialogResult = DialogResult.Cancel);
            cancel.SetBounds(panel.Width - Px(231), Px(8), Px(70), Px(33));
            cancel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            window.CancelButton = cancel;
            window.Controls.Add(panel);
            return ok;
        }

        private TextBox Editor(string text, bool readOnly)
        {
            return new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
                Text = SelectionOrigin.Normalize(text).Replace("\n", "\r\n"), ReadOnly = readOnly,
                WordWrap = true, BorderStyle = BorderStyle.FixedSingle, BackColor = _palette.SurfaceSubtle,
                ForeColor = _palette.TextPrimary, HideSelection = false };
        }

        private Label Note(string text, int height, bool issue)
        {
            return new Label { Text = text, UseMnemonic = false, Dock = DockStyle.Top, Height = Px(height),
                ForeColor = issue ? _palette.ErrorFg : _palette.TextSecondary, AutoEllipsis = true };
        }

        private void ShowTranscript(bool history)
        {
            using (var window = Dialog(history ? "问答记录 · 仅本窗口" : "原文与结果对照", 800, 476))
            {
                if (history)
                {
                    var log = new StringBuilder();
                    foreach (var pair in _turns)
                        log.AppendLine("你").AppendLine(pair["question"]).AppendLine().AppendLine(pair["model"]).AppendLine(pair["answer"]).AppendLine().AppendLine("────────────────────").AppendLine();
                    window.Controls.Add(Editor(log.ToString(), true));
                    window.Controls.Add(Note("共 " + _turns.Count + " 轮完整问答。保存到 DSH 后，可在指定工作区继续。", 30, false));
                }
                else
                {
                    var split = new SplitContainer { Dock = DockStyle.Fill, Size = window.ClientSize, SplitterWidth = Px(10) };
                    split.SplitterDistance = split.Width / 2;
                    var reference = Editor(_sourceText, true);
                    split.Panel1.Controls.Add(reference);
                    var previous = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
                    previous.Items.Add("原文  ·  " + _sourceText.Length + " 字符");
                    for (int i = 0; i < _turns.Count - (_isError || _stopped ? 0 : 1); i++)
                        previous.Items.Add("第 " + (i + 1) + " 轮  ·  " + _turns[i]["model"]);
                    previous.SelectedIndex = 0;
                    previous.SelectedIndexChanged += (s, e) => {
                        int i = previous.SelectedIndex;
                        reference.Text = SelectionOrigin.Normalize(i > 0 ? _turns[i - 1]["answer"] : _sourceText).Replace("\n", "\r\n");
                    };
                    split.Panel1.Controls.Add(previous);
                    split.Panel2.Controls.Add(Editor(_fullBuffer.ToString(), true));
                    split.Panel2.Controls.Add(Note("当前结果  ·  " + _fullBuffer.Length + " 字符", 26, false));
                    window.Controls.Add(split);
                    if (_actionId == "optimize")
                    {
                        var info = Editor((_audit.Length > 0 ? _audit + "\n" : "") +
                            "本地核对仅提示数字、单位、标识符、路径和部分限制词变化。请自行确认语义及新增要求。", true);
                        info.Dock = DockStyle.Bottom;
                        info.Height = Px(_audit.Length > 0 ? 88 : 43);
                        if (_audit.Length > 0) info.ForeColor = _palette.ErrorFg;
                        window.Controls.Add(info);
                    }
                }
                ShowOwned(window);
            }
        }

        private void EditContext()
        {
            using (var window = Dialog("补充语境", 520, 276))
            {
                var box = Editor(_context, false);
                box.MaxLength = 2000;
                window.Controls.Add(box);
                window.Controls.Add(Note("可填写背景或粘贴上下文。确认后，语境和原选区将一起发送给模型。", 34, false));
                if (_origin != null)
                {
                    var read = new Button { Text = "从原文本框读取选区所在行供预览", Dock = DockStyle.Top,
                        FlatStyle = FlatStyle.Flat, Height = Px(30) };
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
            using (var window = Dialog("确认替换原选区", 540, 334))
            {
                string text = _fullBuffer.ToString();
                window.Controls.Add(Editor(text, true));
                window.Controls.Add(Note("目标  " + _app + "  ·  只替换原选区，不发送消息。\n" + _audit, _audit.Length > 0 ? 82 : 32, _audit.Length > 0));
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
            using (var window = Dialog("保存对话到 DSH", 490, 255))
            {
                var title = new TextBox { Text = "划词 · " + _config.ActionLabel(_actionId) + "  " + DateTime.Now.ToString("MM-dd HH:mm"),
                    Dock = DockStyle.Top, MaxLength = 80, BackColor = _palette.SurfaceSubtle, ForeColor = _palette.TextPrimary };
                var list = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var w in workspaces) list.Items.Add(HelperConfig.Field(w, "title") + "  ·  " + HelperConfig.Field(w, "path"));
                list.SelectedIndex = workspaces.Count == 1 ? 0 : -1;
                window.Controls.Add(list);
                window.Controls.Add(Note("\n目标工作区", 45, false));
                window.Controls.Add(title);
                window.Controls.Add(Note("会创建一个新会话，包含 " + _turns.Count + " 轮完整问答及已提交的语境。不会保存思考过程、草稿或失败的回答。\n\n会话标题", 72, false));
                var ok = ConfirmButton(window, "保存到 DSH");
                ok.Enabled = list.SelectedIndex >= 0;
                list.SelectedIndexChanged += (s, e) => ok.Enabled = list.SelectedIndex >= 0;
                if (ShowOwned(window) != DialogResult.OK || list.SelectedIndex < 0 || _wiped)
                {
                    _saveBusy = false;
                    UpdateCommands();
                    return;
                }
                _saveTimer.Start();
                _send(new Dictionary<string, object> {
                    { "type", "saveConversation" }, { "confirmed", true }, { "requestId", _requestId },
                    { "saveId", _saveId }, { "workspaceId", HelperConfig.Field(workspaces[list.SelectedIndex], "id") },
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
            Status(_savedId.Length > 0 ? "已保存至 DSH · " + _turns.Count + " 轮" : HelperConfig.Field(msg, "error"));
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
            _tips.Dispose();
            if (_commandsFont != null) _commandsFont.Dispose();
        }
    }
}
