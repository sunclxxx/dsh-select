using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DshSelect
{
    internal static class PreviewRenderer
    {
        public static void RenderAll(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var sampleCatalog = new ModelCatalogCache
            {
                DefaultProvider = "deepseek-official",
                DefaultModel = "deepseek-chat",
                Models = new List<CatalogModelItem>
                {
                    new CatalogModelItem
                    {
                        Provider = "deepseek-official",
                        ProviderName = "DeepSeek",
                        Id = "deepseek-chat",
                        Name = "DeepSeek-V4.1-Flash",
                        Efforts = new List<ReasoningEffortItem>
                        {
                            new ReasoningEffortItem { Id = "off", Name = "Off" },
                            new ReasoningEffortItem { Id = "low", Name = "Low" },
                            new ReasoningEffortItem { Id = "medium", Name = "Medium" },
                            new ReasoningEffortItem { Id = "high", Name = "High" },
                            new ReasoningEffortItem { Id = "xhigh", Name = "XHigh" },
                            new ReasoningEffortItem { Id = "max", Name = "Max" }
                        }
                    },
                    new CatalogModelItem
                    {
                        Provider = "workbuddy",
                        ProviderName = "WorkBuddy",
                        Id = "hy4flash-free",
                        Name = "Hy4 flash",
                        Efforts = new List<ReasoningEffortItem>
                        {
                            new ReasoningEffortItem { Id = "high", Name = "High" }
                        }
                    },
                    new CatalogModelItem
                    {
                        Provider = "workbuddy",
                        ProviderName = "WorkBuddy",
                        Id = "claude-sonnet-4",
                        Name = "Claude Sonnet 4"
                    }
                }
            };

            foreach (bool dark in new[] { false, true })
            {
                string mode = dark ? "dark" : "light";
                var cfg = new HelperConfig
                {
                    DshThemeMode = mode,
                    FontSize = 13,
                    ReasoningEffort = dark ? "xhigh" : "high"
                };
                cfg.ActionConfigs["translate"].Speed = "fast";
                var pal = new ThemePalette(dark);

                // 1. Capsule toolbar (collapsed ">" and expanded downward "v")
                using (var tb = new SelectionToolbarForm(cfg, sampleCatalog, (a, b, c, d, e) => { }, () => { }, (a, b, c) => { }, () => { }, o => { }))
                {
                    tb.PreparePreview();
                    using (var raw = tb.RenderCapsuleBitmap())
                    using (var canvas = new Bitmap(raw.Width + 24, raw.Height + 24, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(canvas))
                    {
                        g.Clear(dark ? Color.FromArgb(18, 18, 18) : Color.FromArgb(246, 246, 246));
                        g.DrawImage(raw, 12, 12);
                        canvas.Save(Path.Combine(outDir, "capsule_" + mode + ".png"), ImageFormat.Png);
                    }
                    tb.SetDrawerOpenForPreview(true);
                    using (var rawExp = tb.RenderCapsuleBitmap())
                    using (var canvas = new Bitmap(rawExp.Width + 24, rawExp.Height + 24, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(canvas))
                    {
                        g.Clear(dark ? Color.FromArgb(18, 18, 18) : Color.FromArgb(246, 246, 246));
                        g.DrawImage(rawExp, 12, 12);
                        canvas.Save(Path.Combine(outDir, "capsule_expanded_" + mode + ".png"), ImageFormat.Png);
                    }
                    tb.HideAndWipe();
                }

                // 2. Model and effort control with six stops, model list and single fixed tier.
                using (var drawer = new ModelQuickPanelForm(pal, sampleCatalog, () => { }, (a, b, c) => { }, () => { }, o => { }))
                {
                    drawer.SyncFromHost(cfg, sampleCatalog, pal);
                    drawer.SetEffortForPreview("xhigh");
                    using (var bmp = new Bitmap(drawer.Width, drawer.Height, PixelFormat.Format32bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        drawer.RenderToGraphics(g);
                        bmp.Save(Path.Combine(outDir, "drawer_" + mode + ".png"), ImageFormat.Png);
                    }
                    if (!dark)
                    {
                        drawer.SetEffortForPreview("off");
                        drawer.SetModelListOpenForPreview(true);
                        using (var bmp = new Bitmap(drawer.Width, drawer.Height, PixelFormat.Format32bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            drawer.RenderToGraphics(g);
                            bmp.Save(Path.Combine(outDir, "drawer_open_light.png"), ImageFormat.Png);
                        }
                        drawer.SetModelListOpenForPreview(false);
                        drawer.SetModelForPreview("workbuddy", "hy4flash-free");
                        using (var bmp = new Bitmap(drawer.Width, drawer.Height, PixelFormat.Format32bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            drawer.RenderToGraphics(g);
                            bmp.Save(Path.Combine(outDir, "drawer_locked_light.png"), ImageFormat.Png);
                        }
                    }
                }

                // 3. Render settings off screen without calling the foreground activation path.
                using (var sw = new SettingsWindowForm(cfg, sampleCatalog, (p, id) => { }, () => { }, a => { }, () => { }))
                {
                    sw.StartPosition = FormStartPosition.Manual;
                    sw.Location = new Point(-4200, -4200);
                    sw.Show();
                    sw.SyncFromHost(cfg, sampleCatalog);
                    Application.DoEvents();
                    using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        sw.RenderToGraphics(g);
                        bmp.Save(Path.Combine(outDir, "settings_" + mode + ".png"), ImageFormat.Png);
                    }
                    if (!dark)
                    {
                        sw.SetDropdownOpenForPreview(true);
                        using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            sw.RenderToGraphics(g);
                            bmp.Save(Path.Combine(outDir, "settings_dropdown_light.png"), ImageFormat.Png);
                        }
                        sw.SetDropdownOpenForPreview(false);
                    }
                    sw.SetTabForPreview(1);
                    sw.Invalidate();
                    sw.Update();
                    Application.DoEvents();
                    Thread.Sleep(40);
                    Application.DoEvents();
                    using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                            NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                        }
                        finally { g.ReleaseHdc(hdc); }
                        bmp.Save(Path.Combine(outDir, "settings_actions_" + mode + ".png"), ImageFormat.Png);
                    }
                    if (!dark)
                    {
                        // Render template dropdown with sample modified built-in + custom template + restore row
                        ActionConfigEntry trEntry;
                        if (cfg.ActionConfigs.TryGetValue("translate", out trEntry) && trEntry != null)
                        {
                            trEntry.CustomTemplates = new List<PromptTemplateEntry>
                            {
                                new PromptTemplateEntry
                                {
                                    Id = "tech",
                                    Label = "代码技术",
                                    Description = "地道计算机术语",
                                    Prompt = "技术与代码翻译（自定义修订版）。{{TARGET_RULE}}\n直接输出译文。"
                                },
                                new PromptTemplateEntry
                                {
                                    Id = "tpl_demo_1",
                                    Label = "小红书文案",
                                    Description = "自定义场景模板",
                                    Prompt = "将文本润色翻译为轻松自然的双语种草短句，直接输出结果。"
                                }
                            };
                        }
                        sw.SetTemplateDropdownOpenForPreview(true);
                        using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            sw.RenderToGraphics(g);
                            bmp.Save(Path.Combine(outDir, "settings_tpl_dropdown_light.png"), ImageFormat.Png);
                        }
                        sw.SetTemplateDropdownOpenForPreview(false);

                        // Render inline template Add/Edit bar (real PrintWindow to verify crisp ClearType TextBox)
                        sw.SetTemplateEditModeForPreview(1, "周报润色翻译");
                        sw.Invalidate();
                        sw.Update();
                        Application.DoEvents();
                        Thread.Sleep(40);
                        Application.DoEvents();
                        using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            IntPtr hdc = g.GetHdc();
                            try
                            {
                                NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                                NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                            }
                            finally { g.ReleaseHdc(hdc); }
                            bmp.Save(Path.Combine(outDir, "settings_tpl_edit_light.png"), ImageFormat.Png);
                        }

                        if (trEntry != null) trEntry.CustomTemplates = new List<PromptTemplateEntry>();
                        sw.SetActionForPreview("optimize", "deepseek-official", "deepseek-chat", "high");
                        sw.Invalidate();
                        sw.Update();
                        Application.DoEvents();
                        Thread.Sleep(40);
                        Application.DoEvents();
                        using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            IntPtr hdc = g.GetHdc();
                            try
                            {
                                NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                                NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                            }
                            finally { g.ReleaseHdc(hdc); }
                            bmp.Save(Path.Combine(outDir, "settings_actions_slider_light.png"), ImageFormat.Png);
                        }
                    }
                    sw.SetTabForPreview(2);
                    sw.Invalidate();
                    sw.Update();
                    Application.DoEvents();
                    Thread.Sleep(40);
                    Application.DoEvents();
                    using (var bmp = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                            NativeMethods.PrintWindow(sw.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                        }
                        finally { g.ReleaseHdc(hdc); }
                        bmp.Save(Path.Combine(outDir, "settings_excluded_" + mode + ".png"), ImageFormat.Png);
                    }
                    sw.CloseWindow();
                }

                // 4. Result window (real PrintWindow capture including RICHEDIT50W & pixel footer)
                using (var win = new ResultWindowForm(cfg, dark ? "translate" : "optimize",
                    dark ? "Streaming translation" : "把这份项目说明整理一下，保留目标、约束、数值和文件路径。不要自行补充未知条件。", "p1", null, new Point(-4800, -4800), w => { }, w => { }))
                {
                    string sampleText = dark
                        ? "## 流式翻译\n模型逐段返回译文，结果窗会随之更新。\n- 点击复制可保留当前正文\n- 点击图钉可固定结果，对照原文阅读\n- 关闭窗口会取消仍在生成的请求"
                        : "请审阅这份项目说明，归纳目标与现有约束，保留所有数值和文件路径。遇到未确认的事项，请单独列出，不自行补充实现条件。";
                    win.StartPosition = FormStartPosition.Manual;
                    win.Location = new Point(-4800, -4800);
                    win.Show();
                    win.SetPreviewState(sampleText, dark);
                    win.Invalidate(true);
                    win.Update();
                    Application.DoEvents();
                    Thread.Sleep(50);
                    Application.DoEvents();
                    Capture(win, outDir, "result_" + mode);
                    win.RenderSecondaryViews(outDir, mode, sampleCatalog);
                    win.CloseAndWipe();
                }
            }
        }
        private static void PrintNative(Control control, Bitmap bmp)
        {
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    NativeMethods.PrintWindow(control.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                    NativeMethods.PrintWindow(control.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                }
                finally { g.ReleaseHdc(hdc); }
            }
        }

        internal static void Capture(Control control, string directory, string name)
        {
            using (var bmp = new Bitmap(control.Width, control.Height, PixelFormat.Format32bppRgb))
            {
                if (control is ResultWindowForm) PrintNative(control, bmp);
                else
                {
                    control.DrawToBitmap(bmp, control.ClientRectangle);
                    // RichEdit does not implement WM_PRINT for DrawToBitmap.
                    foreach (var rich in control.Controls.Find("transcript", true))
                    using (var text = new Bitmap(rich.Width, rich.Height, PixelFormat.Format32bppRgb))
                    using (var graphics = Graphics.FromImage(bmp))
                    {
                        PrintNative(rich, text);
                        graphics.DrawImageUnscaled(text, control.PointToClient(rich.PointToScreen(Point.Empty)));
                    }
                }
                bmp.Save(Path.Combine(directory, name + ".png"), ImageFormat.Png);
            }
        }
    }

    internal sealed partial class ResultWindowForm
    {
        private Action<Form> _captureDialog;
        private Action<ContextMenuStrip> _captureMenu;

        // Exercise the real controls offline. No workspace or model requests leave this fixture.
        internal void RenderSecondaryViews(string directory, string theme, ModelCatalogCache catalog)
        {
            Connect(data => { }, catalog, null, "example.exe");
            string name = "";
            _captureDialog = window => {
                window.StartPosition = FormStartPosition.Manual;
                window.Location = new Point(-4800, -4800);
                window.Shown += (s, e) => {
                    window.Update();
                    PreviewRenderer.Capture(window, directory, name + "_" + theme);
                    window.DialogResult = DialogResult.Cancel;
                };
            };
            _captureMenu = menu => {
                if (name == "options")
                {
                    foreach (ToolStripItem item in menu.Items)
                    {
                        var branch = item as ToolStripMenuItem;
                        if (branch == null || !branch.HasDropDownItems) continue;
                        var child = branch.DropDown;
                        child.Size = child.GetPreferredSize(Size.Empty);
                        using (var shot = new Bitmap(child.Width, child.Height))
                        {
                            child.DrawToBitmap(shot, child.ClientRectangle);
                            string key = ((MenuEntry)item).Icon;
                            shot.Save(Path.Combine(directory, "submenu_" + key + "_" + theme + ".png"), ImageFormat.Png);
                        }
                    }
                    menu.Items[1].Select();
                }
                menu.Size = menu.GetPreferredSize(Size.Empty);
                using (var image = new Bitmap(menu.Width, menu.Height))
                {
                    menu.DrawToBitmap(image, menu.ClientRectangle);
                    image.Save(Path.Combine(directory, name + "_" + theme + ".png"), ImageFormat.Png);
                }
            };
            name = "options"; ShowOptions();
            name = "suggest"; ShowSuggestions();
            if (_actionId == "optimize")
            {
                _config.Modes["faithful"] = "严格保真";
                _config.Modes["polish"] = "轻度润色";
                _config.Modes["standard"] = "标准优化";
                _config.Modes["structure"] = "深度重构";
                _config.Modes["shorten"] = "极简压缩";
                _config.Modes["review"] = "需求检查";
                name = "modes"; ShowModes();
            }
            name = "context"; EditContext();
            name = "save"; RequestSave();
            ChooseWorkspace(new Dictionary<string, object> { { "workspaces", new object[] {
                new Dictionary<string, object> { { "id", "demo" }, { "title", "示例项目" }, { "path", @"D:\Projects\Example" } }
            } } });
            name = "history"; ShowTranscript(true);
            name = "compare"; ShowTranscript(false);
            if (_actionId == "optimize") { name = "protect"; ProtectPhrases(); }
            Connect(data => { }, catalog, new SelectionOrigin(), "example.exe");
            Width = MinimumSize.Width;
            Update();
            PreviewRenderer.Capture(this, directory, "compact_" + theme);
            name = "replace"; ReplaceOriginal();
            _captureMenu = null;
            _captureDialog = null;
        }
    }
}
