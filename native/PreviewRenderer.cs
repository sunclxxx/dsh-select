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
                var pal = new ThemePalette(dark);

                // 1. Capsule toolbar (collapsed ">" and expanded downward "v")
                using (var tb = new SelectionToolbarForm(cfg, sampleCatalog, (a, b, c, d, e) => { }, () => { }, (a, b, c) => { }, () => { }, o => { }))
                {
                    tb.ShowForSelection("sample", new Point(-5000, -5000), false);
                    using (var raw = tb.RenderCapsuleBitmap())
                    using (var canvas = new Bitmap(raw.Width + 24, raw.Height + 24, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(canvas))
                    {
                        g.Clear(dark ? Color.FromArgb(14, 14, 18) : Color.FromArgb(242, 243, 247));
                        g.DrawImage(raw, 12, 12);
                        canvas.Save(Path.Combine(outDir, "capsule_" + mode + ".png"), ImageFormat.Png);
                    }
                    tb.SetDrawerOpenForPreview(true);
                    using (var rawExp = tb.RenderCapsuleBitmap())
                    using (var canvas = new Bitmap(rawExp.Width + 24, rawExp.Height + 24, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(canvas))
                    {
                        g.Clear(dark ? Color.FromArgb(14, 14, 18) : Color.FromArgb(242, 243, 247));
                        g.DrawImage(rawExp, 12, 12);
                        canvas.Save(Path.Combine(outDir, "capsule_expanded_" + mode + ".png"), ImageFormat.Png);
                    }
                    tb.HideAndWipe();
                }

                // 2. Quick model/effort drawer (no "默认", pixel gear top-right, 图3 6-stop slider + open dropdown + locked 1-stop model)
                using (var drawer = new ModelQuickPanelForm(pal, sampleCatalog, () => { }, (a, b, c) => { }, () => { }, o => { }))
                {
                    drawer.SyncFromHost(cfg, sampleCatalog, pal);
                    drawer.SetEffortForPreview(dark ? "xhigh" : "off");
                    using (var bmp = new Bitmap(drawer.Width, drawer.Height, PixelFormat.Format32bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        drawer.RenderToGraphics(g);
                        bmp.Save(Path.Combine(outDir, "drawer_" + mode + ".png"), ImageFormat.Png);
                    }
                    if (!dark)
                    {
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

                // 3. Native lightweight SettingsWindowForm (exercises ShowAndFocus + SyncFromHost to catch R1/R2 regressions)
                using (var sw = new SettingsWindowForm(cfg, sampleCatalog, p => { }, () => { }, a => { }, () => { }))
                {
                    sw.Location = new Point(-4200, -4200);
                    sw.ShowAndFocus();
                    sw.Location = new Point(-4200, -4200);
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
                using (var win = new ResultWindowForm(cfg, "translate", "sample", "p1", null, new Point(-4800, -4800), w => { }, w => { }))
                {
                    string sampleText = dark
                        ? "## 流式翻译\n模型逐段返回译文，结果窗会随之更新。\n- 点击复制可保留当前正文\n- 点击图钉可固定结果，对照原文阅读\n- 关闭窗口会取消仍在生成的请求"
                        : "Open Settings → Text Selection Tool, and you can select any available model in DSH.";
                    win.Show();
                    win.Location = new Point(-4800, -4800);
                    win.SetPreviewState(sampleText, dark);
                    win.Invalidate(true);
                    win.Update();
                    Application.DoEvents();
                    Thread.Sleep(50);
                    Application.DoEvents();
                    using (var bmp = new Bitmap(win.Width, win.Height, PixelFormat.Format32bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            NativeMethods.PrintWindow(win.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                            NativeMethods.PrintWindow(win.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                        }
                        finally
                        {
                            g.ReleaseHdc(hdc);
                        }
                        bmp.Save(Path.Combine(outDir, "result_" + mode + ".png"), ImageFormat.Png);
                    }
                    win.CloseAndWipe();
                }
            }
        }
    }
}
