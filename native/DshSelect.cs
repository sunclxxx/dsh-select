using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DshSelect
{
    internal sealed class ActionDescriptor
    {
        public string Id;
        public string Label;
    }

    internal sealed class PromptTemplateEntry
    {
        public string Id = "";
        public string Label = "";
        public string Description = "";
        public string Prompt = "";
        public bool IsBuiltin = true;
        public bool IsModified;
        public bool IsCustom;
    }

    internal sealed class ActionConfigEntry
    {
        public string Id = "";
        public string Label = "";
        public bool Enabled = true;
        public string Provider = "";
        public string Model = "";
        public string ReasoningEffort = "";
        public string TemplateId = "general";
        public string Prompt = "";
        public List<PromptTemplateEntry> CustomTemplates = new List<PromptTemplateEntry>();
        public List<string> HiddenTemplates = new List<string>();
    }

    internal sealed class ReasoningEffortItem
    {
        public string Id;
        public string Name;
    }

    internal sealed class CatalogModelItem
    {
        public string Provider;
        public string ProviderName;
        public string Id;
        public string Name;
        public List<ReasoningEffortItem> Efforts = new List<ReasoningEffortItem>();
        public string DefaultEffort = "";
    }

    internal sealed class ModelCatalogCache
    {
        public string DefaultProvider = "";
        public string DefaultModel = "";
        public string DefaultEffort = "";
        public string ConfiguredProvider = "";
        public string ConfiguredModel = "";
        public string ConfiguredEffort = "";
        public List<CatalogModelItem> Models = new List<CatalogModelItem>();

        public CatalogModelItem FindModel(string provider, string model)
        {
            if (string.IsNullOrEmpty(provider) || string.IsNullOrEmpty(model)) return null;
            foreach (var m in Models)
            {
                if (string.Equals(m.Provider, provider, StringComparison.Ordinal) &&
                    string.Equals(m.Id, model, StringComparison.Ordinal))
                {
                    return m;
                }
            }
            return null;
        }

        public string ResolveDisplayName(string provider, string modelId)
        {
            if (string.IsNullOrEmpty(modelId)) return "";
            var exact = FindModel(provider, modelId);
            if (exact != null && !string.IsNullOrEmpty(exact.Name)) return exact.Name;
            foreach (var m in Models)
            {
                if (string.Equals(m.Id, modelId, StringComparison.Ordinal))
                {
                    return !string.IsNullOrEmpty(m.Name) ? m.Name : m.Id;
                }
            }
            return modelId;
        }

        public void ApplyFromDictionary(Dictionary<string, object> msg)
        {
            if (msg == null) return;
            object v;
            if (msg.TryGetValue("configured", out v))
            {
                var cfgMap = v as Dictionary<string, object>;
                if (cfgMap != null)
                {
                    ConfiguredProvider = GetStr(cfgMap, "provider");
                    ConfiguredModel = GetStr(cfgMap, "model");
                    ConfiguredEffort = GetStr(cfgMap, "reasoningEffort");
                }
            }
            if (!msg.TryGetValue("catalog", out v)) return;
            var cat = v as Dictionary<string, object>;
            if (cat == null) return;

            DefaultProvider = "";
            DefaultModel = "";
            DefaultEffort = "";
            object defObj;
            if (cat.TryGetValue("defaultSelection", out defObj))
            {
                var defMap = defObj as Dictionary<string, object>;
                if (defMap != null)
                {
                    DefaultProvider = GetStr(defMap, "provider");
                    DefaultModel = GetStr(defMap, "model");
                    DefaultEffort = GetStr(defMap, "reasoningEffort");
                }
            }

            var nextModels = new List<CatalogModelItem>();
            object groupsObj;
            if (cat.TryGetValue("groups", out groupsObj))
            {
                foreach (var gObj in ToObjectArray(groupsObj))
                {
                    var gMap = gObj as Dictionary<string, object>;
                    if (gMap == null) continue;
                    string pid = GetStr(gMap, "id");
                    string pname = GetStr(gMap, "name");
                    if (string.IsNullOrEmpty(pname)) pname = pid;

                    object modelsObj;
                    if (!gMap.TryGetValue("models", out modelsObj)) continue;
                    foreach (var mObj in ToObjectArray(modelsObj))
                    {
                        var mMap = mObj as Dictionary<string, object>;
                        if (mMap == null) continue;
                        string mid = GetStr(mMap, "id");
                        string mname = GetStr(mMap, "name");
                        if (string.IsNullOrEmpty(mid)) continue;
                        if (string.IsNullOrEmpty(mname)) mname = mid;

                        var item = new CatalogModelItem
                        {
                            Provider = pid,
                            ProviderName = pname,
                            Id = mid,
                            Name = mname
                        };

                        object rObj;
                        if (mMap.TryGetValue("reasoning", out rObj))
                        {
                            var rMap = rObj as Dictionary<string, object>;
                            if (rMap != null)
                            {
                                item.DefaultEffort = GetStr(rMap, "defaultEffort");
                                object efObj;
                                if (rMap.TryGetValue("efforts", out efObj))
                                {
                                    foreach (var eItem in ToObjectArray(efObj))
                                    {
                                        var eMap = eItem as Dictionary<string, object>;
                                        if (eMap == null) continue;
                                        string eid = GetStr(eMap, "id");
                                        string ename = GetStr(eMap, "name");
                                        if (!EffortLabels.IsDefaultEffort(eid, ename))
                                        {
                                            bool dup = false;
                                            foreach (var ex in item.Efforts)
                                            {
                                                if (string.Equals(ex.Id, eid, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                                            }
                                            if (!dup)
                                            {
                                                item.Efforts.Add(new ReasoningEffortItem
                                                {
                                                    Id = eid,
                                                    Name = string.IsNullOrEmpty(ename) ? eid : ename
                                                });
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        nextModels.Add(item);
                    }
                }
            }
            Models = nextModels;
        }

        private static string GetStr(Dictionary<string, object> map, string key)
        {
            object o;
            return map != null && map.TryGetValue(key, out o) && o is string ? ((string)o).Trim() : "";
        }

        private static object[] ToObjectArray(object obj)
        {
            if (obj is object[]) return (object[])obj;
            if (obj is System.Collections.ArrayList) return ((System.Collections.ArrayList)obj).ToArray();
            return new object[0];
        }
    }

    internal sealed class RunModelOverride
    {
        public string Provider = "";
        public string Model = "";
        public string ReasoningEffort = "";
        public bool FollowDshDefault;
        public bool HasEffortOverride;

        public Dictionary<string, object> ToPayload()
        {
            var dict = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(Provider) && !string.IsNullOrEmpty(Model))
            {
                dict["provider"] = Provider;
                dict["model"] = Model;
            }
            if (FollowDshDefault)
            {
                dict["followDshDefault"] = true;
            }
            if (HasEffortOverride)
            {
                dict["reasoningEffort"] = ReasoningEffort ?? "";
            }
            return dict;
        }
    }

    internal sealed class HelperConfig
    {
        public bool Enabled = true;
        public string TriggerMode = "auto"; // auto | ctrl | alt
        public string DshThemeMode = "system"; // system | dark | light
        public string Provider = "";
        public string Model = "";
        public string ReasoningEffort = "";
        public string TranslateTarget = "auto"; // auto | zh | en | ja
        public int FontSize = 13;
        public int MinChars = 1;
        public int MaxChars = 8000;
        public bool ClipboardFallback = true;
        public bool FastMode = true;
        public HashSet<string> ExcludedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> ExcludedAppsList = new List<string>
        {
            "mstsc.exe", "vmware.exe", "VirtualBoxVM.exe", "SnippingTool.exe", "ScreenClippingHost.exe"
        };
        public List<ActionDescriptor> Actions = new List<ActionDescriptor>
        {
            new ActionDescriptor { Id = "translate", Label = "翻译" },
            new ActionDescriptor { Id = "explain", Label = "解释" },
            new ActionDescriptor { Id = "optimize", Label = "优化提示词" }
        };
        public Dictionary<string, ActionConfigEntry> ActionConfigs = new Dictionary<string, ActionConfigEntry>(StringComparer.Ordinal);
        public Dictionary<string, string> DefaultPrompts = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, List<PromptTemplateEntry>> PromptTemplates = CreateBuiltInTemplates();

        private static readonly Dictionary<string, string> LegacyDefaultPrompts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            {
                "translate",
                "你是一名精准、简洁的专业翻译助手。\n" +
                "{{TARGET_RULE}}\n" +
                "要求：\n" +
                "1. 直接输出翻译结果，不要包含“好的”“翻译如下”等开场白或额外解释。\n" +
                "2. 若输入仅为单个单词或短语词条，可简要给出词性与核心释义（最多 3-4 行）；若为句子或段落，直接给出流畅准确的译文。\n" +
                "3. 保留专业术语、代码标识符、变量名与原有换行结构。"
            },
            {
                "explain",
                "你是一名清晰、克制的知识与代码解释助手。\n" +
                "请用简洁易懂的简体中文解释用户选中的内容（可能是术语、概念、外语句子、报错信息或代码片段）。\n" +
                "要求：\n" +
                "1. 第一句直接点明核心含义或作用，不要寒暄或复述问题。\n" +
                "2. 随后用简明要点补充关键原理、常见场景或注意事项；若是代码/命令，简要拆解关键部分。\n" +
                "3. 控制篇幅紧凑，适合在轻量浮窗内快速阅读。"
            },
            {
                "optimize",
                "你是一名资深的 Prompt 工程师。\n" +
                "请将用户选中的原始文本改写为更清晰、结构化、高信噪比的 AI 提示词。\n" +
                "要求：\n" +
                "1. 保持用户原有语言（中文保持中文，英文保持英文）与核心意图，不凭空捏造事实。\n" +
                "2. 补齐清晰的任务目标、必要背景、约束条件与期望输出格式，消除歧义与冗余。\n" +
                "3. 只输出可直接复制使用的最终提示词正文，不要添加任何前后说明、点评或外层代码块包裹。"
            }
        };

        public HelperConfig()
        {
            foreach (var def in Actions)
            {
                List<PromptTemplateEntry> list;
                string generalPrompt = "";
                if (PromptTemplates.TryGetValue(def.Id, out list) && list != null && list.Count > 0)
                {
                    generalPrompt = list[0].Prompt;
                }
                DefaultPrompts[def.Id] = generalPrompt;
                ActionConfigs[def.Id] = new ActionConfigEntry
                {
                    Id = def.Id,
                    Label = def.Label,
                    Enabled = true,
                    TemplateId = "general",
                    Prompt = generalPrompt
                };
            }
        }

        public static string NormalizePrompt(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }

        public static Dictionary<string, List<PromptTemplateEntry>> CreateBuiltInTemplates()
        {
            var map = new Dictionary<string, List<PromptTemplateEntry>>(StringComparer.Ordinal);
            map["translate"] = new List<PromptTemplateEntry>
            {
                new PromptTemplateEntry
                {
                    Id = "general",
                    Label = "通用翻译",
                    Description = "兼顾单词词性与段落译文，快速直出",
                    Prompt = "专业翻译。{{TARGET_RULE}}\n直接输出译文，禁止寒暄、解释或反复推敲；单词/短语仅给词性与核心释义（≤3行）；保留术语、代码标识符与换行。"
                },
                new PromptTemplateEntry
                {
                    Id = "tech",
                    Label = "代码技术",
                    Description = "地道计算机术语，保留代码块与 API 标识符",
                    Prompt = "技术与代码文档翻译。{{TARGET_RULE}}\n直接输出译文，禁用寒暄；使用地道计算机术语；原样保留代码块、命令、参数名、变量/API标识符及Markdown格式。"
                },
                new PromptTemplateEntry
                {
                    Id = "academic",
                    Label = "学术论文",
                    Description = "严谨期刊风格，保留公式、LaTeX 与引用标记",
                    Prompt = "学术论文翻译。{{TARGET_RULE}}\n直接输出译文，行文严谨客观、符合期刊表达；精准译出学科术语，原样保留公式、LaTeX符号、统计值与文献引用标记。"
                },
                new PromptTemplateEntry
                {
                    Id = "office",
                    Label = "日常办公",
                    Description = "自然得体，贴合邮件、即时沟通与汇报",
                    Prompt = "商务与日常办公翻译。{{TARGET_RULE}}\n直接输出译文，语言自然得体、简明清晰，贴合邮件、即时沟通与汇报语境；避免生硬直译与多余说明。"
                },
                new PromptTemplateEntry
                {
                    Id = "ui",
                    Label = "界面文案",
                    Description = "精炼贴合控件展示，原样保留占位符",
                    Prompt = "软件界面与本地化翻译。{{TARGET_RULE}}\n直接输出最简练自然的UI文案；原样保留占位符（如{name}、%s、{{var}}）与标签，长度紧凑贴合控件展示。"
                }
            };

            map["explain"] = new List<PromptTemplateEntry>
            {
                new PromptTemplateEntry
                {
                    Id = "general",
                    Label = "通用解释",
                    Description = "首句直给核心含义，2-4 条要点快速说明",
                    Prompt = "简洁解释助手。用简体中文解释选中内容。\n首句直给核心含义，随后用2-4条精简要点说明原理、用法或关键代码；无寒暄，篇幅紧凑，快速直出。"
                },
                new PromptTemplateEntry
                {
                    Id = "tech",
                    Label = "代码诊断",
                    Description = "拆解代码逻辑、命令参数或报错根因与修复",
                    Prompt = "资深开发助手。用简体中文精准解析选中代码、命令或报错信息。\n首句点明功能或根因，随后分2-4条拆解关键逻辑、参数作用与修复/避坑建议；无寒暄，直出结论。"
                },
                new PromptTemplateEntry
                {
                    Id = "academic",
                    Label = "学术概念",
                    Description = "通俗定义加符号含义、推导直觉与应用场景",
                    Prompt = "学术概念解析助手。用简体中文解读选中的术语、定理或公式。\n首句给出通俗核心定义，随后用2-4条说明推导直觉、关键符号含义及典型应用场景；严谨精炼。"
                },
                new PromptTemplateEntry
                {
                    Id = "office",
                    Label = "职场文档",
                    Description = "提炼制度、邮件、条款或行业黑话关键诉求",
                    Prompt = "办公与商务文本解读助手。用简体中文提炼选中内容（制度、邮件、条款或行业黑话）。\n首句直白点明核心诉求，随后用2-3条列出关键影响、权责要点或潜在注意点。"
                },
                new PromptTemplateEntry
                {
                    Id = "ai_prompt",
                    Label = "指令拆解",
                    Description = "分析角色设定、约束逻辑、歧义与执行预期",
                    Prompt = "Prompt与Agent指令分析助手。用简体中文拆解选中提示词或工作流。\n首句概括意图，随后分条说明角色设定、约束逻辑、潜在歧义及模型执行时的预期行为。"
                }
            };

            map["optimize"] = new List<PromptTemplateEntry>
            {
                new PromptTemplateEntry
                {
                    Id = "general",
                    Label = "通用优化",
                    Description = "补齐目标、约束与输出格式，输出纯净正文",
                    Prompt = "Prompt 工程师。将原文改写为清晰、结构化、高信噪比的提示词。\n保持原语言与核心意图，补齐目标、约束与输出格式；仅输出可直接复制的正文，无说明或外层代码块，快速直出。"
                },
                new PromptTemplateEntry
                {
                    Id = "ai_eng",
                    Label = "AI指令工程",
                    Description = "重构为工业级 System/Task Prompt 规范结构",
                    Prompt = "资深 AI 指令工程师。将原文重构为工业级结构化 System/Task Prompt（明确角色、目标、输入上下文、核心约束、边界条件与输出规范）。\n保持原语言与意图，不捏造需求；仅输出可直接复制的正文，无多余解释或外层代码块。"
                },
                new PromptTemplateEntry
                {
                    Id = "coding",
                    Label = "开发指令",
                    Description = "补齐模块约束、异常处理、非目标与验收标准",
                    Prompt = "资深软件工程 Prompt 架构师。将开发需求改写为可直接驱动编程助手的精准指令。\n保持原语言，补齐目标模块/技术约束、边界与异常处理、非目标及验收标准；仅输出正文，无解释或外层代码块。"
                },
                new PromptTemplateEntry
                {
                    Id = "academic",
                    Label = "学术写作",
                    Description = "明确研究语境、论证标准、语体与禁编造要求",
                    Prompt = "学术写作与科研 Prompt 专家。将科研/论文需求改写为严谨高效的学术提示词。\n保持原语言，明确研究语境、论证标准、学术语体、禁编造引用与结构化输出要求；仅输出正文，无说明或外层代码块。"
                },
                new PromptTemplateEntry
                {
                    Id = "office",
                    Label = "办公沟通",
                    Description = "明确受众、沟通语气、要点与条理化输出格式",
                    Prompt = "高效办公文案 Prompt 顾问。将日常工作诉求改写为结构清晰的指令（明确受众、沟通语气、核心要点、篇幅与条理化格式）。\n保持原语言与真实信息；仅输出可直接复制的正文，无解释或外层代码块。"
                }
            };
            return map;
        }

        public List<PromptTemplateEntry> GetBuiltInTemplatesForAction(string actionId)
        {
            List<PromptTemplateEntry> list;
            if (!string.IsNullOrEmpty(actionId) && PromptTemplates.TryGetValue(actionId, out list) && list != null && list.Count > 0)
            {
                return list;
            }
            return new List<PromptTemplateEntry>();
        }

        public bool HasBuiltInTemplateChanges(string actionId)
        {
            ActionConfigEntry cfg;
            if (string.IsNullOrEmpty(actionId) || !ActionConfigs.TryGetValue(actionId, out cfg) || cfg == null) return false;
            if (cfg.HiddenTemplates != null && cfg.HiddenTemplates.Count > 0) return true;
            var builtins = GetBuiltInTemplatesForAction(actionId);
            if (cfg.CustomTemplates != null)
            {
                foreach (var ct in cfg.CustomTemplates)
                {
                    if (ct == null) continue;
                    foreach (var b in builtins)
                    {
                        if (string.Equals(b.Id, ct.Id, StringComparison.Ordinal)) return true;
                    }
                }
            }
            return false;
        }

        public List<PromptTemplateEntry> GetTemplatesForAction(string actionId)
        {
            var builtins = GetBuiltInTemplatesForAction(actionId);
            var result = new List<PromptTemplateEntry>();
            if (builtins.Count == 0) return result;

            ActionConfigEntry cfg = null;
            if (!string.IsNullOrEmpty(actionId)) ActionConfigs.TryGetValue(actionId, out cfg);

            var builtinIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in builtins) builtinIds.Add(b.Id);

            var overrides = new Dictionary<string, PromptTemplateEntry>(StringComparer.Ordinal);
            var extraCustom = new List<PromptTemplateEntry>();
            if (cfg != null && cfg.CustomTemplates != null)
            {
                foreach (var ct in cfg.CustomTemplates)
                {
                    if (ct == null || string.IsNullOrWhiteSpace(ct.Id) || string.IsNullOrWhiteSpace(ct.Label)) continue;
                    string np = NormalizePrompt(ct.Prompt);
                    if (string.IsNullOrEmpty(np) || string.Equals(ct.Id, "custom", StringComparison.OrdinalIgnoreCase)) continue;
                    if (builtinIds.Contains(ct.Id))
                    {
                        overrides[ct.Id] = ct;
                    }
                    else
                    {
                        extraCustom.Add(new PromptTemplateEntry
                        {
                            Id = ct.Id,
                            Label = ct.Label.Trim(),
                            Description = string.IsNullOrWhiteSpace(ct.Description) ? "自定义场景模板" : ct.Description.Trim(),
                            Prompt = np,
                            IsBuiltin = false,
                            IsModified = false,
                            IsCustom = true
                        });
                    }
                }
            }

            var hidden = new HashSet<string>(StringComparer.Ordinal);
            if (cfg != null && cfg.HiddenTemplates != null)
            {
                foreach (string hid in cfg.HiddenTemplates)
                {
                    if (!string.IsNullOrWhiteSpace(hid) && builtinIds.Contains(hid.Trim()) && !overrides.ContainsKey(hid.Trim()))
                    {
                        hidden.Add(hid.Trim());
                    }
                }
            }

            foreach (var b in builtins)
            {
                if (hidden.Contains(b.Id)) continue;
                PromptTemplateEntry ov;
                if (overrides.TryGetValue(b.Id, out ov))
                {
                    result.Add(new PromptTemplateEntry
                    {
                        Id = b.Id,
                        Label = ov.Label.Trim(),
                        Description = string.IsNullOrWhiteSpace(ov.Description) ? b.Description : ov.Description.Trim(),
                        Prompt = NormalizePrompt(ov.Prompt),
                        IsBuiltin = true,
                        IsModified = true,
                        IsCustom = false
                    });
                }
                else
                {
                    result.Add(new PromptTemplateEntry
                    {
                        Id = b.Id,
                        Label = b.Label,
                        Description = b.Description,
                        Prompt = b.Prompt,
                        IsBuiltin = true,
                        IsModified = false,
                        IsCustom = false
                    });
                }
            }

            foreach (var ec in extraCustom) result.Add(ec);

            if (result.Count == 0)
            {
                var first = builtins[0];
                result.Add(new PromptTemplateEntry
                {
                    Id = first.Id,
                    Label = first.Label,
                    Description = first.Description,
                    Prompt = first.Prompt,
                    IsBuiltin = true,
                    IsModified = false,
                    IsCustom = false
                });
            }
            return result;
        }

        public PromptTemplateEntry FindTemplate(string actionId, string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return null;
            foreach (var tpl in GetTemplatesForAction(actionId))
            {
                if (string.Equals(tpl.Id, templateId, StringComparison.Ordinal)) return tpl;
            }
            return null;
        }

        public PromptTemplateEntry FindBuiltInTemplate(string actionId, string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return null;
            foreach (var tpl in GetBuiltInTemplatesForAction(actionId))
            {
                if (string.Equals(tpl.Id, templateId, StringComparison.Ordinal)) return tpl;
            }
            return null;
        }

        public string InferTemplateId(string actionId, string promptText)
        {
            string normalized = NormalizePrompt(promptText);
            var list = GetTemplatesForAction(actionId);
            string fallbackId = list.Count > 0 ? list[0].Id : "general";
            foreach (var t in list) { if (t.Id == "general") { fallbackId = "general"; break; } }

            if (string.IsNullOrEmpty(normalized)) return fallbackId;
            string legacy;
            if (LegacyDefaultPrompts.TryGetValue(actionId ?? "", out legacy) &&
                string.Equals(normalized, NormalizePrompt(legacy), StringComparison.Ordinal))
            {
                return fallbackId;
            }
            foreach (var tpl in list)
            {
                if (string.Equals(normalized, NormalizePrompt(tpl.Prompt), StringComparison.Ordinal))
                {
                    return tpl.Id;
                }
            }
            return "custom";
        }

        public static List<Dictionary<string, object>> SerializeCustomTemplates(List<PromptTemplateEntry> list)
        {
            var outList = new List<Dictionary<string, object>>();
            if (list == null) return outList;
            foreach (var ct in list)
            {
                if (ct == null || string.IsNullOrWhiteSpace(ct.Id) || string.IsNullOrWhiteSpace(ct.Label)) continue;
                string np = NormalizePrompt(ct.Prompt);
                if (string.IsNullOrEmpty(np)) continue;
                var d = new Dictionary<string, object>();
                d["id"] = ct.Id.Trim();
                d["label"] = ct.Label.Trim();
                if (!string.IsNullOrWhiteSpace(ct.Description)) d["desc"] = ct.Description.Trim();
                d["prompt"] = np;
                outList.Add(d);
            }
            return outList;
        }

        public bool ResolveDarkMode()
        {
            if (string.Equals(DshThemeMode, "dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(DshThemeMode, "light", StringComparison.OrdinalIgnoreCase)) return false;
            return NativeMethods.IsSystemDarkMode();
        }

        private static object[] ToObjectArray(object obj)
        {
            if (obj is object[]) return (object[])obj;
            if (obj is System.Collections.ArrayList) return ((System.Collections.ArrayList)obj).ToArray();
            return null;
        }

        public void ApplyFromDictionary(Dictionary<string, object> dict)
        {
            if (dict == null) return;
            object v;
            if (dict.TryGetValue("enabled", out v) && v is bool) Enabled = (bool)v;
            if (dict.TryGetValue("triggerMode", out v) && v is string)
            {
                string tm = ((string)v).Trim().ToLowerInvariant();
                if (tm == "auto" || tm == "ctrl" || tm == "alt") TriggerMode = tm;
            }
            if (dict.TryGetValue("dshThemeMode", out v) && v is string)
            {
                string dm = ((string)v).Trim().ToLowerInvariant();
                if (dm == "system" || dm == "dark" || dm == "light") DshThemeMode = dm;
            }
            if (dict.TryGetValue("provider", out v) && v is string) Provider = ((string)v).Trim();
            if (dict.TryGetValue("model", out v) && v is string) Model = ((string)v).Trim();
            if (dict.TryGetValue("reasoningEffort", out v) && v is string)
            {
                string ef = ((string)v).Trim();
                ReasoningEffort = EffortLabels.IsDefaultEffort(ef, "") ? "" : ef;
            }
            if (dict.TryGetValue("translateTarget", out v) && v is string)
            {
                string tt = ((string)v).Trim().ToLowerInvariant();
                if (tt == "auto" || tt == "zh" || tt == "en" || tt == "ja") TranslateTarget = tt;
            }
            if (dict.TryGetValue("fontSize", out v))
            {
                int fs;
                if (TryToInt(v, out fs) && fs >= 11 && fs <= 18) FontSize = fs;
            }
            if (dict.TryGetValue("minChars", out v))
            {
                int mc;
                if (TryToInt(v, out mc) && mc >= 1 && mc <= 50) MinChars = mc;
            }
            if (dict.TryGetValue("maxChars", out v))
            {
                int mx;
                if (TryToInt(v, out mx) && mx >= 200 && mx <= 32000) MaxChars = mx;
            }
            if (dict.TryGetValue("clipboardFallback", out v) && v is bool)
            {
                ClipboardFallback = (bool)v;
            }
            if (dict.TryGetValue("fastMode", out v) && v is bool)
            {
                FastMode = (bool)v;
            }
            if (dict.TryGetValue("excludedApps", out v))
            {
                var nextExcluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var nextList = new List<string>();
                var arr = ToObjectArray(v);
                if (arr != null)
                {
                    foreach (object item in arr)
                    {
                        string s = item as string;
                        if (string.IsNullOrWhiteSpace(s)) continue;
                        string clean = s.Trim();
                        nextList.Add(clean);
                        nextExcluded.Add(clean);
                        if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            nextExcluded.Add(clean.Substring(0, clean.Length - 4));
                        }
                        else
                        {
                            nextExcluded.Add(clean + ".exe");
                        }
                    }
                }
                ExcludedApps = nextExcluded;
                ExcludedAppsList = nextList;
            }
            if (dict.TryGetValue("promptTemplates", out v))
            {
                var ptMap = v as Dictionary<string, object>;
                if (ptMap != null)
                {
                    foreach (var kv in ptMap)
                    {
                        var arr = ToObjectArray(kv.Value);
                        if (arr == null) continue;
                        var parsed = new List<PromptTemplateEntry>();
                        foreach (object item in arr)
                        {
                            var tm = item as Dictionary<string, object>;
                            if (tm == null) continue;
                            object o;
                            string tid = tm.TryGetValue("id", out o) && o is string ? ((string)o).Trim() : "";
                            string tlabel = tm.TryGetValue("labelZh", out o) && o is string
                                ? ((string)o).Trim()
                                : (tm.TryGetValue("label", out o) && o is string ? ((string)o).Trim() : "");
                            string tdesc = tm.TryGetValue("descZh", out o) && o is string
                                ? ((string)o).Trim()
                                : (tm.TryGetValue("description", out o) && o is string ? ((string)o).Trim() : "");
                            string tprompt = tm.TryGetValue("prompt", out o) && o is string ? NormalizePrompt((string)o) : "";
                            if (string.IsNullOrEmpty(tid) || string.IsNullOrEmpty(tprompt)) continue;
                            if (string.IsNullOrEmpty(tlabel)) tlabel = tid;
                            parsed.Add(new PromptTemplateEntry
                            {
                                Id = tid,
                                Label = tlabel,
                                Description = tdesc,
                                Prompt = tprompt
                            });
                        }
                        if (parsed.Count > 0) PromptTemplates[kv.Key] = parsed;
                    }
                }
            }
            if (dict.TryGetValue("defaultPrompts", out v))
            {
                var dpMap = v as Dictionary<string, object>;
                if (dpMap != null)
                {
                    foreach (var kv in dpMap)
                    {
                        if (kv.Value is string) DefaultPrompts[kv.Key] = NormalizePrompt((string)kv.Value);
                    }
                }
            }
            if (dict.TryGetValue("actionConfigs", out v))
            {
                var acMap = v as Dictionary<string, object>;
                if (acMap != null)
                {
                    foreach (var kv in acMap)
                    {
                        var em = kv.Value as Dictionary<string, object>;
                        if (em == null) continue;
                        object o;
                        string rawPrompt = em.TryGetValue("prompt", out o) && o is string ? NormalizePrompt((string)o) : "";
                        string rawTplId = em.TryGetValue("templateId", out o) && o is string ? ((string)o).Trim() : "";
                        string re = em.TryGetValue("reasoningEffort", out o) && o is string ? ((string)o).Trim() : "";

                        var customTpls = new List<PromptTemplateEntry>();
                        if (em.TryGetValue("customTemplates", out o))
                        {
                            var ctArr = o as object[];
                            if (ctArr == null && o is System.Collections.ArrayList) ctArr = ((System.Collections.ArrayList)o).ToArray();
                            if (ctArr != null)
                            {
                                foreach (object item in ctArr)
                                {
                                    var cm = item as Dictionary<string, object>;
                                    if (cm == null) continue;
                                    object co;
                                    string cid = cm.TryGetValue("id", out co) && co is string ? ((string)co).Trim() : "";
                                    string clbl = cm.TryGetValue("label", out co) && co is string ? ((string)co).Trim() : "";
                                    if (string.IsNullOrEmpty(clbl) && cm.TryGetValue("labelZh", out co) && co is string) clbl = ((string)co).Trim();
                                    string cdesc = cm.TryGetValue("desc", out co) && co is string ? ((string)co).Trim() : "";
                                    string cp = cm.TryGetValue("prompt", out co) && co is string ? NormalizePrompt((string)co) : "";
                                    if (!string.IsNullOrEmpty(cid) && !string.Equals(cid, "custom", StringComparison.OrdinalIgnoreCase) &&
                                        !string.IsNullOrEmpty(clbl) && !string.IsNullOrEmpty(cp))
                                    {
                                        customTpls.Add(new PromptTemplateEntry
                                        {
                                            Id = cid,
                                            Label = clbl,
                                            Description = cdesc,
                                            Prompt = cp,
                                            IsBuiltin = false,
                                            IsCustom = true
                                        });
                                    }
                                }
                            }
                        }

                        var hiddenTpls = new List<string>();
                        if (em.TryGetValue("hiddenTemplates", out o))
                        {
                            var hArr = o as object[];
                            if (hArr == null && o is System.Collections.ArrayList) hArr = ((System.Collections.ArrayList)o).ToArray();
                            if (hArr != null)
                            {
                                foreach (object item in hArr)
                                {
                                    string hs = item as string;
                                    if (!string.IsNullOrWhiteSpace(hs)) hiddenTpls.Add(hs.Trim());
                                }
                            }
                        }

                        var entry = new ActionConfigEntry
                        {
                            Id = kv.Key,
                            Label = em.TryGetValue("label", out o) && o is string ? ((string)o).Trim() : kv.Key,
                            Enabled = !(em.TryGetValue("enabled", out o) && o is bool) || (bool)o,
                            Provider = em.TryGetValue("provider", out o) && o is string ? ((string)o).Trim() : "",
                            Model = em.TryGetValue("model", out o) && o is string ? ((string)o).Trim() : "",
                            ReasoningEffort = EffortLabels.IsDefaultEffort(re, "") ? "" : re,
                            CustomTemplates = customTpls,
                            HiddenTemplates = hiddenTpls
                        };
                        // Store early so FindTemplate/InferTemplateId sees this action's custom & hidden lists
                        ActionConfigs[kv.Key] = entry;

                        if (string.IsNullOrEmpty(rawPrompt))
                        {
                            var matched = FindTemplate(kv.Key, rawTplId);
                            if (matched != null) rawPrompt = matched.Prompt;
                            else if (DefaultPrompts.ContainsKey(kv.Key)) rawPrompt = DefaultPrompts[kv.Key];
                        }

                        string resolvedTplId = rawTplId;
                        if (string.IsNullOrEmpty(resolvedTplId) ||
                            (!string.Equals(resolvedTplId, "custom", StringComparison.Ordinal) && FindTemplate(kv.Key, resolvedTplId) == null))
                        {
                            resolvedTplId = InferTemplateId(kv.Key, rawPrompt);
                        }
                        else
                        {
                            var matched = FindTemplate(kv.Key, resolvedTplId);
                            if (matched != null && !string.Equals(matched.Prompt, rawPrompt, StringComparison.Ordinal))
                            {
                                resolvedTplId = InferTemplateId(kv.Key, rawPrompt);
                            }
                        }

                        entry.TemplateId = resolvedTplId;
                        entry.Prompt = rawPrompt;
                    }
                }
            }
            if (dict.TryGetValue("actions", out v))
            {
                var nextActions = new List<ActionDescriptor>();
                var arr = ToObjectArray(v);
                if (arr != null)
                {
                    foreach (object item in arr)
                    {
                        var map = item as Dictionary<string, object>;
                        if (map == null) continue;
                        object idObj, labelObj;
                        string id = map.TryGetValue("id", out idObj) ? (idObj as string) : null;
                        string label = map.TryGetValue("label", out labelObj) ? (labelObj as string) : null;
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(label))
                        {
                            nextActions.Add(new ActionDescriptor { Id = id.Trim(), Label = label.Trim() });
                        }
                    }
                }
                if (nextActions.Count > 0) Actions = nextActions;
            }
        }

        private static bool TryToInt(object v, out int result)
        {
            result = 0;
            if (v is int) { result = (int)v; return true; }
            if (v is long) { result = (int)(long)v; return true; }
            if (v is double) { result = (int)Math.Round((double)v); return true; }
            if (v is decimal) { result = (int)Math.Round((decimal)v); return true; }
            return v != null && int.TryParse(v.ToString(), out result);
        }
    }

    // Codex monochrome neutral palette matching dsh-lite exact dark/light tones
    internal sealed class ThemePalette
    {
        public readonly bool Dark;
        public readonly Color Surface;
        public readonly Color SurfaceSubtle;
        public readonly Color Border;
        public readonly Color Separator;
        public readonly Color HoverBg;
        public readonly Color ActivePillBg;
        public readonly Color ActivePillFg;
        public readonly Color TextPrimary;
        public readonly Color TextSecondary;
        public readonly Color TextMuted;
        public readonly Color PixelInk;
        public readonly Color PixelMid;
        public readonly Color PixelMuted;
        public readonly Color SuccessFg;
        public readonly Color ErrorFg;
        public readonly Color CodeFg;
        public readonly Color TooltipBg;
        public readonly Color TooltipFg;
        public readonly Color AccentBlue;
        public readonly Color AccentTrackFill;
        public readonly Color SliderTrackBg;
        public readonly Color SliderThumbBg;
        public readonly Color SliderThumbBorder;
        public readonly Color SliderDotFilled;
        public readonly Color SliderDotUnfilled;

        public ThemePalette(bool dark)
        {
            Dark = dark;
            if (dark)
            {
                Surface = Color.FromArgb(24, 24, 28);           // #18181C
                SurfaceSubtle = Color.FromArgb(32, 32, 38);     // #202026
                Border = Color.FromArgb(50, 50, 58);            // #32323A
                Separator = Color.FromArgb(40, 40, 47);         // #28282F
                HoverBg = Color.FromArgb(43, 43, 51);           // #2B2B33
                ActivePillBg = Color.FromArgb(240, 242, 246);   // Inverted crisp off-white
                ActivePillFg = Color.FromArgb(18, 18, 22);      // Deep ink
                TextPrimary = Color.FromArgb(242, 242, 246);    // #F2F2F6
                TextSecondary = Color.FromArgb(170, 170, 182);  // #AAAAB6
                TextMuted = Color.FromArgb(124, 124, 138);      // #7C7C8A
                PixelInk = Color.FromArgb(240, 242, 246);       // Exact dsh-lite dark whaleDark
                PixelMid = Color.FromArgb(198, 204, 216);       // Exact dsh-lite dark whaleMid
                PixelMuted = Color.FromArgb(150, 152, 164);     // Muted dark icon
                SuccessFg = Color.FromArgb(74, 222, 128);       // #4ADE80
                ErrorFg = Color.FromArgb(248, 113, 113);        // #F87171
                CodeFg = Color.FromArgb(212, 216, 226);         // Clean monochrome code tint
                TooltipBg = Color.FromArgb(38, 38, 45);
                TooltipFg = Color.FromArgb(240, 242, 246);
                AccentBlue = Color.FromArgb(79, 156, 249);      // #4F9CF9
                AccentTrackFill = Color.FromArgb(47, 129, 247); // #2F81F7
                SliderTrackBg = Color.FromArgb(43, 44, 53);     // #2B2C35
                SliderThumbBg = Color.FromArgb(248, 250, 252);  // #F8FAFC
                SliderThumbBorder = Color.FromArgb(71, 75, 89); // #474B59
                SliderDotFilled = Color.FromArgb(160, 255, 255, 255);
                SliderDotUnfilled = Color.FromArgb(107, 109, 124); // #6B6D7C
            }
            else
            {
                Surface = Color.FromArgb(255, 255, 255);        // #FFFFFF
                SurfaceSubtle = Color.FromArgb(245, 245, 248);  // #F5F5F8
                Border = Color.FromArgb(222, 222, 230);         // #DEDEE6
                Separator = Color.FromArgb(236, 236, 241);      // #ECECF1
                HoverBg = Color.FromArgb(240, 240, 244);        // #F0F0F4
                ActivePillBg = Color.FromArgb(28, 32, 41);      // Exact dsh-lite ink pill
                ActivePillFg = Color.FromArgb(255, 255, 255);   // Pure white
                TextPrimary = Color.FromArgb(24, 24, 28);       // #18181C
                TextSecondary = Color.FromArgb(92, 92, 104);    // #5C5C68
                TextMuted = Color.FromArgb(110, 112, 126);      // #6E707E (>= 4.5:1 contrast on light surfaces)
                PixelInk = Color.FromArgb(28, 32, 41);          // Exact dsh-lite light whaleDark
                PixelMid = Color.FromArgb(62, 70, 86);          // Exact dsh-lite light whaleMid
                PixelMuted = Color.FromArgb(88, 94, 108);       // Subtle dark gray icon
                SuccessFg = Color.FromArgb(22, 163, 74);        // #16A34A
                ErrorFg = Color.FromArgb(220, 38, 38);          // #DC2626
                CodeFg = Color.FromArgb(52, 58, 72);            // Clean monochrome code ink
                TooltipBg = Color.FromArgb(24, 26, 32);
                TooltipFg = Color.FromArgb(250, 250, 252);
                AccentBlue = Color.FromArgb(25, 118, 210);      // #1976D2
                AccentTrackFill = Color.FromArgb(25, 118, 210); // #1976D2
                SliderTrackBg = Color.FromArgb(229, 231, 235);  // #E5E7EB
                SliderThumbBg = Color.FromArgb(255, 255, 255);  // #FFFFFF
                SliderThumbBorder = Color.FromArgb(209, 213, 219); // #D1D5DB
                SliderDotFilled = Color.FromArgb(110, 12, 45, 95);
                SliderDotUnfilled = Color.FromArgb(156, 163, 175); // #9CA3AF
            }
        }

        public static Color Blend(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(255, Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, bl)));
        }
    }

    internal static class NativeMethods
    {
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        public const int WH_MOUSE_LL = 14;
        public const int WH_KEYBOARD_LL = 13;

        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_LBUTTONUP = 0x0202;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_SYSKEYDOWN = 0x0104;

        public const int WM_NCCALCSIZE = 0x0083;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_NCLBUTTONDOWN = 0x00A1;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const int WM_SETREDRAW = 0x000B;
        public const int WM_ERASEBKGND = 0x0014;
        public const int WM_COPY = 0x0301;

        public const int WS_THICKFRAME = 0x00040000;
        public const int LOGPIXELSX = 88;
        public const int LOGPIXELSY = 90;

        public const int MA_NOACTIVATE = 3;

        public const int HTTRANSPARENT = -1;
        public const int HTCLIENT = 1;
        public const int HTCAPTION = 2;
        public const int HTHSCROLL = 6;
        public const int HTVSCROLL = 7;
        public const int HTMINBUTTON = 8;
        public const int HTMAXBUTTON = 9;
        public const int HTLEFT = 10;
        public const int HTRIGHT = 11;
        public const int HTTOP = 12;
        public const int HTTOPLEFT = 13;
        public const int HTTOPRIGHT = 14;
        public const int HTBOTTOM = 15;
        public const int HTBOTTOMLEFT = 16;
        public const int HTBOTTOMRIGHT = 17;
        public const int HTCLOSE = 20;

        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int CS_DROPSHADOW = 0x00020000;

        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;
        public const int ULW_ALPHA = 0x02;

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const uint SWP_HIDEWINDOW = 0x0080;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        public const int VK_ESCAPE = 0x1B;
        public const int VK_SHIFT = 0x10;
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12;
        public const int VK_LWIN = 0x5B;
        public const int VK_RWIN = 0x5C;
        public const ushort VK_C = 0x43;

        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public const uint CF_UNICODETEXT = 13;
        public const uint CF_HDROP = 15;
        public const uint GMEM_MOVEABLE = 0x0002;

        public const uint SMTO_ABORTIFHUNG = 0x0002;

        public const int EM_GETRECT = 0x00B2;
        public const int EM_FORMATRANGE = 0x0439;
        public const int EM_GETSCROLLPOS = 0x04DD;
        public const int EM_SETSCROLLPOS = 0x04DE;

        public const uint RDW_INVALIDATE = 0x0001;
        public const uint RDW_UPDATENOW = 0x0100;
        public const uint RDW_ALLCHILDREN = 0x0080;

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_ROUND = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int w, int h) { cx = w; cy = h; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public bool EqualsRect(RECT other)
            {
                return Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern uint GetDoubleClickTime();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [StructLayout(LayoutKind.Sequential)]
        public struct CHARRANGE
        {
            public int cpMin;
            public int cpMax;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FORMATRANGE
        {
            public IntPtr hdc;
            public IntPtr hdcTarget;
            public RECT rc;
            public RECT rcPage;
            public CHARRANGE chrg;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref POINT lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref FORMATRANGE lParam);

        [DllImport("gdi32.dll")]
        public static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        public static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
        public const uint PW_RENDERFULLCONTENT = 0x00000002;

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool EmptyClipboard();

        [DllImport("user32.dll")]
        public static extern uint EnumClipboardFormats(uint format);

        [DllImport("user32.dll")]
        public static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll")]
        public static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern UIntPtr GlobalSize(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalFree(IntPtr hMem);

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        public static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                // Use Win32 GetCurrentProcess() pseudo-handle (-1) to avoid allocating a managed Process wrapper
                SetProcessWorkingSetSize(new IntPtr(-1), new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        public static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        public static float GetDpiScale(IntPtr hwnd)
        {
            try
            {
                uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : GetDpiForSystem();
                if (dpi >= 72 && dpi <= 480) return dpi / 96f;
            }
            catch { }
            return 1f;
        }

        public static int Scale(int dip, float scale)
        {
            return (int)Math.Round(dip * scale);
        }

        private static string _uiFontName;

        public static string UiFontName
        {
            get
            {
                if (_uiFontName == null) _uiFontName = ResolveUiFontName();
                return _uiFontName;
            }
        }

        public static string ResolveUiFontName()
        {
            string[] preferred = new string[] { "Microsoft YaHei UI", "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei" };
            try
            {
                using (var installed = new InstalledFontCollection())
                {
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var fam in installed.Families) names.Add(fam.Name);
                    foreach (var p in preferred)
                    {
                        if (names.Contains(p)) return p;
                    }
                }
            }
            catch { }
            return "Microsoft YaHei UI";
        }

        public static bool IsKeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public static bool IsSystemDarkMode()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int) return ((int)val) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void ApplyWindowChrome(IntPtr hwnd, ThemePalette palette)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int dark = palette.Dark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));

                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

                int borderColorRef = palette.Border.R | (palette.Border.G << 8) | (palette.Border.B << 16);
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColorRef, sizeof(int));
            }
            catch { }
        }

        public static void PresentLayeredBitmap(IntPtr hwnd, Bitmap bmp, Point screenLocation, byte globalAlpha)
        {
            if (hwnd == IntPtr.Zero || bmp == null) return;
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                var size = new SIZE(bmp.Width, bmp.Height);
                var ptSrc = new POINT(0, 0);
                var ptDst = new POINT(screenLocation.X, screenLocation.Y);
                var blend = new BLENDFUNCTION
                {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = globalAlpha,
                    AlphaFormat = AC_SRC_ALPHA
                };
                UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        public static bool WindowContainsScreenPoint(IntPtr hwnd, Point pt)
        {
            if (hwnd == IntPtr.Zero) return false;
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return false;
            return pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < r.Bottom;
        }

        public static string GetWindowClassName(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            var sb = new StringBuilder(128);
            int len = GetClassName(hwnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString() : "";
        }

        public static string GetProcessNameForWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            try
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                using (var p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName + ".exe";
                }
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>
    /// Unified black/monochrome pixel-art icon set matching dsh-lite's exact pixel whale aesthetic.
    /// Every glyph is rendered with NearestNeighbor crisp pixel blocks (zero blur).
    /// </summary>
    internal static class PixelIcons
    {
        // 20x20 monochrome pixel-art signature brand icon:
        // DeepSeek whale/fish vertically skewered on a capital "I"-beam text-selection cursor (烤鱼式像素融合图标)
        private static readonly string[] Whale20 = new string[]
        {
            "....############....",
            ".........##.........",
            ".........##.........",
            "........####........",
            "......+######+......",
            ".....###.######.....",
            ".....##########.....",
            ".....##..######.....",
            ".....##...######+...",
            ".....##...#######...",
            ".....##...######....",
            "......##..#####+....",
            "......##..####......",
            ".......######.......",
            "........####........",
            ".....+###..###+.....",
            "....####.##.####....",
            ".........##.........",
            ".........##.........",
            "....############...."
        };

        // 16x16 pixel-art Translate (文 / A)
        private static readonly string[] Translate16 = new string[]
        {
            "................",
            "....##..........",
            ".########.......",
            "....##..........",
            "..##..##........",
            "..##..##........",
            "...####.........",
            "..##..##...##...",
            ".##....#..####..",
            ".........##..##.",
            ".........##..##.",
            ".........######.",
            ".........##..##.",
            ".........##..##.",
            "................",
            "................"
        };

        // 16x16 pixel-art Explain (Lightbulb with rays)
        private static readonly string[] Explain16 = new string[]
        {
            ".......##.......",
            "..#..........#..",
            ".....######.....",
            "....##....##....",
            "...##......##...",
            "...##......##...",
            "...##......##...",
            "....##....##....",
            ".....##..##.....",
            ".....######.....",
            "................",
            ".....######.....",
            ".....######.....",
            "......####......",
            "................",
            "................"
        };

        // 16x16 pixel-art Optimize Prompt (AI Sparkles)
        private static readonly string[] Optimize16 = new string[]
        {
            "................",
            "......##........",
            "......##....#...",
            ".....####..###..",
            ".....####...#...",
            "....######......",
            ".############...",
            ".############...",
            "....######......",
            ".....####.......",
            ".....####..#....",
            "......##..###...",
            "......##...#....",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Right Chevron (>)
        private static readonly string[] ChevronRight16 = new string[]
        {
            "................",
            "................",
            "................",
            ".....##.........",
            "......##........",
            ".......##.......",
            "........##......",
            ".........##.....",
            ".........##.....",
            "........##......",
            ".......##.......",
            "......##........",
            ".....##.........",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Left Chevron (<)
        private static readonly string[] ChevronLeft16 = new string[]
        {
            "................",
            "................",
            "................",
            ".........##.....",
            "........##......",
            ".......##.......",
            "......##........",
            ".....##.........",
            ".....##.........",
            "......##........",
            ".......##.......",
            "........##......",
            ".........##.....",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Down Chevron (v) — exact 90-degree clockwise rotation of ChevronRight16
        private static readonly string[] ChevronDown16 = new string[]
        {
            "................",
            "................",
            "................",
            "................",
            "................",
            "...#........#...",
            "...##......##...",
            "....##....##....",
            ".....##..##.....",
            "......####......",
            ".......##.......",
            "................",
            "................",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Settings Gear (classic 8-tooth symmetric monochrome matching dsh-lite)
        private static readonly string[] Settings16 = new string[]
        {
            "................",
            ".......##.......",
            "..##...##...##..",
            "..###.####.###..",
            "...##########...",
            "...####..####...",
            "...###....###...",
            ".#####....#####.",
            ".#####....#####.",
            "...###....###...",
            "...####..####...",
            "...##########...",
            "..###.####.###..",
            "..##...##...##..",
            ".......##.......",
            "................"
        };

        // 16x16 pixel-art Close (x)
        private static readonly string[] Close16 = new string[]
        {
            "................",
            "................",
            "................",
            "...##......##...",
            "....##....##....",
            ".....##..##.....",
            "......####......",
            ".......##.......",
            ".......##.......",
            "......####......",
            ".....##..##.....",
            "....##....##....",
            "...##......##...",
            "................",
            "................",
            "................"
        };

        // 12x12 pixel-art Down Chevron (v)
        private static readonly string[] ChevronDown12 = new string[]
        {
            "............",
            "............",
            "............",
            ".##......##.",
            "..##....##..",
            "...##..##...",
            "....####....",
            ".....##.....",
            "............",
            "............",
            "............",
            "............"
        };

        // 16x16 pixel-art Copy (overlapping documents)
        private static readonly string[] Copy16 = new string[]
        {
            "................",
            "..########......",
            "..##....##......",
            "..##............",
            "..##..########..",
            "..##..##....##..",
            "..##..##....##..",
            "..##..##....##..",
            "..##..##....##..",
            "..##..##....##..",
            "......##....##..",
            "......##....##..",
            "......########..",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Checkmark (✓)
        private static readonly string[] Check16 = new string[]
        {
            "................",
            "................",
            "................",
            ".............##.",
            "............##..",
            "...........##...",
            "..........##....",
            "..##.....##.....",
            "...##...##......",
            "....##.##.......",
            ".....###........",
            "......#.........",
            "................",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Refresh (circular reload arrow)
        private static readonly string[] Refresh16 = new string[]
        {
            "................",
            ".....######.....",
            "...###....###...",
            "..##.......###..",
            "..##.......####.",
            "..##......#####.",
            "..##............",
            "..##............",
            "..##............",
            "..##........##..",
            "..##........##..",
            "...###....###...",
            ".....######.....",
            "................",
            "................",
            "................"
        };

        // 16x16 pixel-art Pin (unpinned outline)
        private static readonly string[] PinOutline16 = new string[]
        {
            "................",
            "....########....",
            "....##....##....",
            ".....##..##.....",
            ".....##..##.....",
            ".....##..##.....",
            "....##....##....",
            "...##......##...",
            "...##########...",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            "................",
            "................"
        };

        // 16x16 pixel-art Pin (pinned solid filled)
        private static readonly string[] PinFilled16 = new string[]
        {
            "................",
            "....########....",
            "....########....",
            ".....######.....",
            ".....######.....",
            ".....######.....",
            "....########....",
            "...##########...",
            "...##########...",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            ".......##.......",
            "................",
            "................"
        };

        private static readonly Dictionary<string, Bitmap> SpriteCache = new Dictionary<string, Bitmap>();

        private static Bitmap GetCachedSprite(string key, string[] grid, Color primary, Color secondary)
        {
            string fullKey = key + ":" + primary.ToArgb() + ":" + secondary.ToArgb();
            Bitmap cached;
            if (SpriteCache.TryGetValue(fullKey, out cached)) return cached;

            if (SpriteCache.Count >= 48)
            {
                foreach (var old in SpriteCache.Values) { try { old.Dispose(); } catch { } }
                SpriteCache.Clear();
            }

            int h = grid.Length;
            int w = grid[0].Length;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++)
            {
                string row = grid[y];
                for (int x = 0; x < w; x++)
                {
                    char c = row[x];
                    if (c == '#') bmp.SetPixel(x, y, primary);
                    else if (c == '+') bmp.SetPixel(x, y, secondary);
                }
            }
            SpriteCache[fullKey] = bmp;
            return bmp;
        }

        private static void DrawGrid(Graphics g, string key, string[] grid, Rectangle destRect, Color primary, Color secondary)
        {
            var sprite = GetCachedSprite(key, grid, primary, secondary);
            var prevInterp = g.InterpolationMode;
            var prevOffset = g.PixelOffsetMode;
            var prevSmooth = g.SmoothingMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(sprite, destRect);
            g.InterpolationMode = prevInterp;
            g.PixelOffsetMode = prevOffset;
            g.SmoothingMode = prevSmooth;
        }

        public static void DrawWhale(Graphics g, Rectangle rect, Color primary, Color secondary)
        {
            DrawGrid(g, "whale", Whale20, rect, primary, secondary);
        }

        public static void DrawAction(Graphics g, string actionId, Rectangle rect, Color color)
        {
            string key = actionId == "translate" ? "tr" : (actionId == "explain" ? "ex" : "op");
            string[] grid = actionId == "translate"
                ? Translate16
                : (actionId == "explain" ? Explain16 : Optimize16);
            DrawGrid(g, key, grid, rect, color, color);
        }

        public static void DrawChevronRight(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cr", ChevronRight16, rect, color, color);
        }

        public static void DrawChevronLeft(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cl", ChevronLeft16, rect, color, color);
        }

        public static void DrawChevronDown(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cd", ChevronDown12, rect, color, color);
        }

        public static void DrawChevronDown16(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cd16", ChevronDown16, rect, color, color);
        }

        public static void DrawSettings(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cfg", Settings16, rect, color, color);
        }

        public static void DrawClose(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "cls", Close16, rect, color, color);
        }

        public static void DrawCopy(Graphics g, Rectangle rect, Color color, bool copied)
        {
            DrawGrid(g, copied ? "chk" : "cp", copied ? Check16 : Copy16, rect, color, color);
        }

        public static void DrawCheck(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "chk", Check16, rect, color, color);
        }

        public static void DrawRefresh(Graphics g, Rectangle rect, Color color)
        {
            DrawGrid(g, "rf", Refresh16, rect, color, color);
        }

        public static void DrawPin(Graphics g, Rectangle rect, Color color, bool pinned)
        {
            DrawGrid(g, pinned ? "pin1" : "pin0", pinned ? PinFilled16 : PinOutline16, rect, color, color);
        }

        public static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
        {
            var gp = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                gp.AddRectangle(r);
                return gp;
            }
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }

    internal static class EffortLabels
    {
        private static readonly string[] SpeedOrder = new string[]
        {
            "off", "none", "disabled",
            "minimal", "min",
            "low",
            "medium", "med", "normal",
            "high",
            "xhigh",
            "max"
        };

        public static bool IsDefaultEffort(string id, string name)
        {
            string lid = (id ?? "").Trim().ToLowerInvariant();
            string lname = (name ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(lid) || lid == "default" || lid == "默认" || lid == "model default" || lid == "跟随模型默认") return true;
            if (lname == "default" || lname == "默认" || lname == "model default" || lname == "跟随模型默认") return true;
            return false;
        }

        public static int GetSpeedRank(string id)
        {
            string lower = (id ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < SpeedOrder.Length; i++)
            {
                if (SpeedOrder[i] == lower) return i;
            }
            return 100;
        }

        public static string PickFastestEffort(List<ReasoningEffortItem> efforts)
        {
            if (efforts == null || efforts.Count == 0) return "";
            string bestId = "";
            int bestRank = int.MaxValue;
            foreach (var ef in efforts)
            {
                if (ef == null || IsDefaultEffort(ef.Id, ef.Name)) continue;
                int r = GetSpeedRank(ef.Id);
                if (r < bestRank)
                {
                    bestRank = r;
                    bestId = ef.Id;
                }
            }
            return bestId;
        }

        public static string ResolveConcreteEffort(string current, List<ReasoningEffortItem> efforts)
        {
            if (efforts == null || efforts.Count == 0) return "";
            string cur = (current ?? "").Trim();
            if (!IsDefaultEffort(cur, ""))
            {
                foreach (var ef in efforts)
                {
                    if (ef != null && !IsDefaultEffort(ef.Id, ef.Name) &&
                        string.Equals(ef.Id, cur, StringComparison.OrdinalIgnoreCase))
                    {
                        return ef.Id;
                    }
                }
            }
            return PickFastestEffort(efforts);
        }

        public static bool IsOffLike(string id)
        {
            string lower = (id ?? "").Trim().ToLowerInvariant();
            return lower == "off" || lower == "none" || lower == "disabled";
        }

        public static bool IsHighLike(string id)
        {
            string lower = (id ?? "").Trim().ToLowerInvariant();
            return lower == "high" || lower == "xhigh" || lower == "max";
        }

        public static bool IsForcedHighOnly(List<ReasoningEffortItem> efforts)
        {
            return efforts != null && efforts.Count == 1 && IsHighLike(efforts[0].Id);
        }

        public static bool CanDisableThinking(List<ReasoningEffortItem> efforts)
        {
            if (efforts == null || efforts.Count == 0) return true;
            foreach (var ef in efforts)
            {
                if (ef != null && IsOffLike(ef.Id)) return true;
            }
            return false;
        }

        public static string Format(string id, string fallbackName)
        {
            string lower = (id ?? "").Trim().ToLowerInvariant();
            if (lower == "off" || lower == "none" || lower == "disabled") return "关闭";
            if (lower == "minimal" || lower == "min") return "极低";
            if (lower == "low") return "低";
            if (lower == "medium" || lower == "med" || lower == "normal") return "中";
            if (lower == "high") return "高";
            if (lower == "xhigh") return "极高";
            if (lower == "max") return "最高";
            return string.IsNullOrWhiteSpace(fallbackName) ? (id ?? "") : fallbackName;
        }
    }

    internal static class ClipboardHelper
    {
        private static readonly object ClipLock = new object();
        private static readonly uint CfCanIncludeInHistory = NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        private static readonly uint CfCanUploadToCloud = NativeMethods.RegisterClipboardFormat("CanUploadToCloudClipboard");
        private static readonly uint CfExcludeMonitor = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");

        private sealed class ClipSlot
        {
            public uint Format;
            public byte[] Data;
        }

        private static bool SetDwordFormat(uint format, int value)
        {
            if (format == 0) return false;
            IntPtr hMem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr(4));
            if (hMem == IntPtr.Zero) return false;
            IntPtr ptr = NativeMethods.GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hMem);
                return false;
            }
            Marshal.WriteInt32(ptr, value);
            NativeMethods.GlobalUnlock(hMem);
            if (NativeMethods.SetClipboardData(format, hMem) == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hMem);
                return false;
            }
            return true;
        }

        private static void MarkEphemeralClipboard()
        {
            SetDwordFormat(CfCanIncludeInHistory, 0);
            SetDwordFormat(CfCanUploadToCloud, 0);
            SetDwordFormat(CfExcludeMonitor, 0);
        }

        private static bool OpenClipboardWithRetry()
        {
            for (int i = 0; i < 10; i++)
            {
                if (NativeMethods.OpenClipboard(IntPtr.Zero)) return true;
                Thread.Sleep(10);
            }
            return false;
        }

        public static bool SetEphemeralText(string text)
        {
            if (text == null) text = "";
            lock (ClipLock)
            {
                if (!OpenClipboardWithRetry()) return false;
                try
                {
                    NativeMethods.EmptyClipboard();
                    byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                    IntPtr hMem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr((uint)bytes.Length));
                    if (hMem == IntPtr.Zero) return false;
                    IntPtr ptr = NativeMethods.GlobalLock(hMem);
                    if (ptr == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        return false;
                    }
                    Marshal.Copy(bytes, 0, ptr, bytes.Length);
                    NativeMethods.GlobalUnlock(hMem);
                    if (NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hMem) == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        return false;
                    }
                    MarkEphemeralClipboard();
                    return true;
                }
                finally
                {
                    NativeMethods.CloseClipboard();
                }
            }
        }

        private static List<ClipSlot> SnapshotClipboardLocked()
        {
            var slots = new List<ClipSlot>();
            if (!OpenClipboardWithRetry()) return null;
            try
            {
                uint fmt = 0;
                const uint maxSlotBytes = 12 * 1024 * 1024;
                while ((fmt = NativeMethods.EnumClipboardFormats(fmt)) != 0)
                {
                    if (fmt == 2 || fmt == 3 || fmt == 9 || fmt == 14) continue;
                    if (fmt == CfCanIncludeInHistory || fmt == CfCanUploadToCloud || fmt == CfExcludeMonitor) continue;

                    IntPtr hData = NativeMethods.GetClipboardData(fmt);
                    if (hData == IntPtr.Zero) continue;
                    ulong sz = NativeMethods.GlobalSize(hData).ToUInt64();
                    if (sz == 0 || sz > maxSlotBytes) continue;
                    IntPtr ptr = NativeMethods.GlobalLock(hData);
                    if (ptr == IntPtr.Zero) continue;
                    try
                    {
                        byte[] buf = new byte[(int)sz];
                        Marshal.Copy(ptr, buf, 0, buf.Length);
                        slots.Add(new ClipSlot { Format = fmt, Data = buf });
                    }
                    finally
                    {
                        NativeMethods.GlobalUnlock(hData);
                    }
                    if (slots.Count >= 24) break;
                }
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
            return slots;
        }

        private static void RestoreClipboardLocked(List<ClipSlot> slots)
        {
            if (slots == null) return;
            if (!OpenClipboardWithRetry()) return;
            try
            {
                NativeMethods.EmptyClipboard();
                foreach (var slot in slots)
                {
                    IntPtr hMem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr((uint)slot.Data.Length));
                    if (hMem == IntPtr.Zero) continue;
                    IntPtr ptr = NativeMethods.GlobalLock(hMem);
                    if (ptr == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        continue;
                    }
                    Marshal.Copy(slot.Data, 0, ptr, slot.Data.Length);
                    NativeMethods.GlobalUnlock(hMem);
                    if (NativeMethods.SetClipboardData(slot.Format, hMem) == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                    }
                }
                MarkEphemeralClipboard();
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        private static string ReadUnicodeTextLocked(out bool hasFiles)
        {
            hasFiles = false;
            if (!OpenClipboardWithRetry()) return "";
            try
            {
                if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP))
                {
                    hasFiles = true;
                    return "";
                }
                if (!NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT))
                {
                    return "";
                }
                IntPtr hData = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                if (hData == IntPtr.Zero) return "";
                IntPtr ptr = NativeMethods.GlobalLock(hData);
                if (ptr == IntPtr.Zero) return "";
                try
                {
                    return Marshal.PtrToStringUni(ptr) ?? "";
                }
                finally
                {
                    NativeMethods.GlobalUnlock(hData);
                }
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        private static NativeMethods.INPUT MakeKeyInput(ushort vk, bool keyUp)
        {
            var inp = new NativeMethods.INPUT();
            inp.type = NativeMethods.INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0u;
            return inp;
        }

        public static string CaptureSelectionViaCopy(string triggerMode)
        {
            lock (ClipLock)
            {
                var snapshot = SnapshotClipboardLocked();
                uint seqBefore = NativeMethods.GetClipboardSequenceNumber();

                bool ctrlHeld = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                bool altHeld = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);

                var inputs = new List<NativeMethods.INPUT>();
                if (altHeld) inputs.Add(MakeKeyInput((ushort)NativeMethods.VK_MENU, true));
                if (!ctrlHeld) inputs.Add(MakeKeyInput((ushort)NativeMethods.VK_CONTROL, false));
                inputs.Add(MakeKeyInput(NativeMethods.VK_C, false));
                inputs.Add(MakeKeyInput(NativeMethods.VK_C, true));
                if (!ctrlHeld) inputs.Add(MakeKeyInput((ushort)NativeMethods.VK_CONTROL, true));

                NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(NativeMethods.INPUT)));

                bool changed = false;
                for (int i = 0; i < 24; i++)
                {
                    Thread.Sleep(i == 0 ? 4 : 8);
                    if (NativeMethods.GetClipboardSequenceNumber() != seqBefore)
                    {
                        changed = true;
                        break;
                    }
                }

                if (!changed)
                {
                    return "";
                }

                bool hasFiles;
                string captured = ReadUnicodeTextLocked(out hasFiles);
                RestoreClipboardLocked(snapshot);
                return hasFiles ? "" : captured;
            }
        }
    }

    internal static class SelectionCapturer
    {
        private static readonly HashSet<string> TerminalProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WindowsTerminal.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
            "conhost.exe", "mintty.exe", "wezterm-gui.exe", "alacritty.exe", "kitty.exe", "ConEmu64.exe", "ConEmu.exe"
        };

        private static readonly HashSet<string> IgnoredWindowClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
            "Progman", "WorkerW", "TaskListThumbnailWnd"
        };

        private static readonly HashSet<string> TerminalClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CASCADIA_HOSTING_WINDOW_CLASS", "ConsoleWindowClass", "VirtualConsoleClass", "mintty"
        };

        public static bool IsIgnoredWindow(IntPtr hwnd, HelperConfig config, out bool isTerminal, out bool isExplorer)
        {
            isTerminal = false;
            isExplorer = false;
            if (hwnd == IntPtr.Zero) return true;

            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (IgnoredWindowClasses.Contains(cls)) return true;
            if (TerminalClasses.Contains(cls)) isTerminal = true;
            if (string.Equals(cls, "CabinetWClass", StringComparison.OrdinalIgnoreCase)) isExplorer = true;

            string proc = NativeMethods.GetProcessNameForWindow(hwnd);
            if (!string.IsNullOrEmpty(proc))
            {
                if (TerminalProcesses.Contains(proc)) isTerminal = true;
                if (config.ExcludedApps.Contains(proc)) return true;
            }
            return false;
        }

        public static bool IsNonClientDragStart(IntPtr hwnd, NativeMethods.POINT pt)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                IntPtr lParam = new IntPtr(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
                IntPtr hitResult;
                IntPtr ok = NativeMethods.SendMessageTimeout(
                    hwnd,
                    NativeMethods.WM_NCHITTEST,
                    IntPtr.Zero,
                    lParam,
                    NativeMethods.SMTO_ABORTIFHUNG,
                    35,
                    out hitResult
                );
                if (ok == IntPtr.Zero) return false;
                int ht = hitResult.ToInt32();
                if (ht == NativeMethods.HTCAPTION ||
                    ht == NativeMethods.HTHSCROLL ||
                    ht == NativeMethods.HTVSCROLL ||
                    ht == NativeMethods.HTMINBUTTON ||
                    ht == NativeMethods.HTMAXBUTTON ||
                    ht == NativeMethods.HTCLOSE ||
                    (ht >= NativeMethods.HTLEFT && ht <= NativeMethods.HTBOTTOMRIGHT))
                {
                    return true;
                }
            }
            catch { }
            return false;
        }

        private sealed class UiaResult
        {
            public bool IsPassword;
            public bool IsEditableControl;
            public string SelectedText;
        }

        private static UiaResult TryReadViaUiAutomation(int maxChars)
        {
            var res = new UiaResult();
            var done = new ManualResetEventSlim(false);
            int refCount = 2;
            var t = new Thread(() =>
            {
                try
                {
                    var focused = AutomationElement.FocusedElement;
                    if (focused == null) return;

                    try
                    {
                        if (focused.Current.IsPassword)
                        {
                            res.IsPassword = true;
                            return;
                        }
                        var ct = focused.Current.ControlType;
                        if (ct == ControlType.Edit || ct == ControlType.Document)
                        {
                            res.IsEditableControl = true;
                        }
                    }
                    catch { }

                    object patternObj;
                    if (focused.TryGetCurrentPattern(TextPattern.Pattern, out patternObj))
                    {
                        var tp = patternObj as TextPattern;
                        if (tp != null)
                        {
                            var ranges = tp.GetSelection();
                            if (ranges != null && ranges.Length > 0)
                            {
                                var sb = new StringBuilder();
                                foreach (var r in ranges)
                                {
                                    if (r == null) continue;
                                    string part = r.GetText(maxChars);
                                    if (!string.IsNullOrEmpty(part))
                                    {
                                        if (sb.Length > 0) sb.Append('\n');
                                        sb.Append(part);
                                        if (sb.Length >= maxChars) break;
                                    }
                                }
                                res.SelectedText = sb.ToString();
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    try { done.Set(); } catch { }
                    if (Interlocked.Decrement(ref refCount) == 0)
                    {
                        try { done.Dispose(); } catch { }
                    }
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            try
            {
                done.Wait(60);
            }
            finally
            {
                if (Interlocked.Decrement(ref refCount) == 0)
                {
                    try { done.Dispose(); } catch { }
                }
            }
            return res;
        }

        public static string Capture(HelperConfig config, bool isTerminal, bool isExplorer)
        {
            var uia = TryReadViaUiAutomation(config.MaxChars);
            if (uia.IsPassword) return "";

            if (!string.IsNullOrWhiteSpace(uia.SelectedText))
            {
                return NormalizeCaptured(uia.SelectedText, config);
            }

            if (isTerminal) return "";
            if (isExplorer && !uia.IsEditableControl) return "";
            if (!config.ClipboardFallback) return "";

            string clipText = ClipboardHelper.CaptureSelectionViaCopy(config.TriggerMode);
            return NormalizeCaptured(clipText, config);
        }

        private static string NormalizeCaptured(string raw, HelperConfig config)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (normalized.Length < config.MinChars) return "";
            if (normalized.Length > config.MaxChars)
            {
                normalized = normalized.Substring(0, config.MaxChars);
            }
            return normalized;
        }
    }

    /// <summary>
    /// Editorial-grade compact Markdown-to-RTF converter with:
    /// - True px-to-pt sizing (13px -> 9.75pt / \fs20)
    /// - Tight, balanced optical line spacing (\sl242\slmult1)
    /// - Trailing ink fade-in ramp (6 opacity steps) & status shimmer wave
    /// </summary>
    internal static class MarkdownRtfConverter
    {
        private static string ColorToRtf(Color c)
        {
            return "\\red" + c.R + "\\green" + c.G + "\\blue" + c.B + ";";
        }

        private static void AppendEscaped(StringBuilder sb, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < text.Length; i++)
            {
                AppendEscapedChar(sb, text[i]);
            }
        }

        private static void AppendEscapedChar(StringBuilder sb, char ch)
        {
            if (ch == '\\' || ch == '{' || ch == '}')
            {
                sb.Append('\\').Append(ch);
            }
            else if (ch == '\t')
            {
                sb.Append("\\tab ");
            }
            else if (ch >= 0x20 && ch <= 0x7E)
            {
                sb.Append(ch);
            }
            else if (ch == '\n')
            {
                sb.Append("\\line ");
            }
            else
            {
                short signedVal = unchecked((short)ch);
                sb.Append("\\u").Append(signedVal).Append('?');
            }
        }

        private static int MapPxToHalfPoints(int fontSizePx)
        {
            // 12px -> 9pt (18), 13px -> 9.5pt (19), 14px -> 10.5pt (21), 15px -> 11pt (22)
            double pt = fontSizePx * 0.75;
            return Math.Max(16, Math.Min(28, (int)Math.Round(pt * 2.0)));
        }

        private static void AppendInlineWithFade(
            StringBuilder sb,
            string line,
            int baseHalfPts,
            ref int visibleOffset,
            int fadeStartOffset,
            int fadeLen)
        {
            int i = 0;
            int len = line.Length;
            while (i < len)
            {
                // Inline code `...` (clean monospace with crisp contrast, no bulky vertical highlight box)
                if (line[i] == '`')
                {
                    int end = line.IndexOf('`', i + 1);
                    if (end > i + 1)
                    {
                        string code = line.Substring(i + 1, end - i - 1);
                        sb.Append("{\\f1\\fs").Append(Math.Max(15, baseHalfPts - 1)).Append("\\cf3\\b ");
                        AppendRunWithFade(sb, code, 3, ref visibleOffset, fadeStartOffset, fadeLen);
                        sb.Append('}');
                        i = end + 1;
                        continue;
                    }
                }

                // Bold **...**
                if (i + 1 < len && line[i] == '*' && line[i + 1] == '*')
                {
                    int end = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        sb.Append("{\\b ");
                        AppendInlineWithFade(sb, line.Substring(i + 2, end - i - 2), baseHalfPts, ref visibleOffset, fadeStartOffset, fadeLen);
                        sb.Append('}');
                        i = end + 2;
                        continue;
                    }
                }

                // Italic *...*
                if (line[i] == '*' && i + 1 < len && line[i + 1] != ' ' && line[i + 1] != '*')
                {
                    int end = line.IndexOf('*', i + 1);
                    if (end > i + 1 && line[end - 1] != ' ')
                    {
                        sb.Append("{\\i ");
                        AppendRunWithFade(sb, line.Substring(i + 1, end - i - 1), 1, ref visibleOffset, fadeStartOffset, fadeLen);
                        sb.Append('}');
                        i = end + 1;
                        continue;
                    }
                }

                int next = i + 1;
                while (next < len && line[next] != '`' && line[next] != '*')
                {
                    next++;
                }
                AppendRunWithFade(sb, line.Substring(i, next - i), 1, ref visibleOffset, fadeStartOffset, fadeLen);
                i = next;
            }
        }

        private static void AppendRunWithFade(
            StringBuilder sb,
            string segment,
            int normalCf,
            ref int visibleOffset,
            int fadeStartOffset,
            int fadeLen)
        {
            if (string.IsNullOrEmpty(segment)) return;
            if (fadeLen <= 0 || visibleOffset + segment.Length <= fadeStartOffset)
            {
                AppendEscaped(sb, segment);
                visibleOffset += segment.Length;
                return;
            }

            int lastCf = normalCf;
            for (int i = 0; i < segment.Length; i++)
            {
                int pos = visibleOffset + i;
                int cf = normalCf;
                if (pos >= fadeStartOffset)
                {
                    // Map position inside trailing fade window to color indices 6..11 (88% -> 18% ink)
                    int dist = pos - fadeStartOffset;
                    float ratio = fadeLen <= 1 ? 1f : (float)dist / (fadeLen - 1);
                    int step = (int)Math.Round(ratio * 5f); // 0 = nearly full, 5 = faintest
                    if (step < 0) step = 0;
                    if (step > 5) step = 5;
                    cf = 6 + step;
                }
                if (cf != lastCf)
                {
                    sb.Append("\\cf").Append(cf).Append(' ');
                    lastCf = cf;
                }
                AppendEscapedChar(sb, segment[i]);
            }
            if (lastCf != normalCf)
            {
                sb.Append("\\cf").Append(normalCf).Append(' ');
            }
            visibleOffset += segment.Length;
        }

        private static void AppendColorTable(StringBuilder sb, ThemePalette palette)
        {
            sb.Append(@"{\colortbl ;");
            sb.Append(ColorToRtf(palette.TextPrimary));                         // \cf1
            sb.Append(ColorToRtf(palette.TextMuted));                           // \cf2
            sb.Append(ColorToRtf(palette.CodeFg));                              // \cf3
            sb.Append(ColorToRtf(palette.ErrorFg));                             // \cf4
            sb.Append(ColorToRtf(palette.TextSecondary));                       // \cf5
            // Fade-in ink ramp: \cf6 (88%) -> \cf11 (18%)
            sb.Append(ColorToRtf(ThemePalette.Blend(palette.Surface, palette.TextPrimary, 0.88f))); // \cf6
            sb.Append(ColorToRtf(ThemePalette.Blend(palette.Surface, palette.TextPrimary, 0.72f))); // \cf7
            sb.Append(ColorToRtf(ThemePalette.Blend(palette.Surface, palette.TextPrimary, 0.56f))); // \cf8
            sb.Append(ColorToRtf(ThemePalette.Blend(palette.Surface, palette.TextPrimary, 0.40f))); // \cf9
            sb.Append(ColorToRtf(ThemePalette.Blend(palette.Surface, palette.TextPrimary, 0.26f))); // \cf10
            sb.Append(ColorToRtf(ThemePalette.Blend(palette.Surface, palette.TextPrimary, 0.14f))); // \cf11
            sb.Append(ColorToRtf(palette.SurfaceSubtle));                       // \cf12 (inline code bg)
            sb.Append("}");
        }

        public static string ConvertShimmerStatus(string statusText, ThemePalette palette, int fontSizePx, int shimmerTick)
        {
            int baseHalfPts = MapPxToHalfPoints(fontSizePx);
            var sb = new StringBuilder(384);
            sb.Append(@"{\rtf1\ansi\ansicpg65001\deff0\nouicompat");
            sb.Append(@"{\fonttbl{\f0\fnil\fcharset134 Microsoft YaHei UI;}}");
            AppendColorTable(sb, palette);
            sb.Append("\\viewkind4\\uc1\\pard\\sl240\\slmult1\\sa0\\f0\\fs").Append(baseHalfPts);

            string txt = statusText ?? "";
            int n = Math.Max(1, txt.Length);
            double waveCenter = (shimmerTick % (n + 6)) - 2.0;

            for (int i = 0; i < txt.Length; i++)
            {
                double dist = Math.Abs(i - waveCenter);
                int cf = dist < 0.8 ? 1 : (dist < 1.6 ? 6 : (dist < 2.5 ? 8 : 2));
                sb.Append("\\cf").Append(cf).Append(' ');
                AppendEscapedChar(sb, txt[i]);
            }
            sb.Append("}");
            return sb.ToString();
        }

        public static string Convert(
            string markdown,
            ThemePalette palette,
            int fontSizePx,
            bool isError,
            int trailingFadeChars)
        {
            int baseHalfPts = MapPxToHalfPoints(fontSizePx);
            int codeHalfPts = Math.Max(15, baseHalfPts - 2);
            var sb = new StringBuilder(Math.Max(512, (markdown != null ? markdown.Length * 3 : 256)));

            sb.Append(@"{\rtf1\ansi\ansicpg65001\deff0\nouicompat");
            sb.Append(@"{\fonttbl{\f0\fnil\fcharset134 Microsoft YaHei UI;}{\f1\fmodern\fcharset0 Consolas;}}");
            AppendColorTable(sb, palette);
            // Tight, balanced optical line spacing (\sl212\slmult1 counters YaHei UI's tall built-in leading)
            sb.Append("\\viewkind4\\uc1\\pard\\sl212\\slmult1\\sa36\\f0\\fs").Append(baseHalfPts);

            if (isError)
            {
                sb.Append("\\cf4 ");
                AppendEscaped(sb, markdown ?? "");
                sb.Append("}");
                return sb.ToString();
            }

            string text = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            int approxVisibleTotal = EstimateVisibleCharCount(text);
            int fadeLen = trailingFadeChars > 0 ? Math.Min(trailingFadeChars, approxVisibleTotal) : 0;
            int fadeStart = Math.Max(0, approxVisibleTotal - fadeLen);
            int visibleOffset = 0;

            sb.Append("\\cf1 ");
            string[] lines = text.Split('\n');
            bool inCodeBlock = false;

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string line = lines[idx];
                string trimmed = line.TrimStart();

                if (trimmed.StartsWith("```"))
                {
                    inCodeBlock = !inCodeBlock;
                    if (!inCodeBlock && idx + 1 < lines.Length)
                    {
                        sb.Append("\\par\\pard\\sl212\\slmult1\\sa36\\f0\\fs").Append(baseHalfPts).Append("\\cf1 ");
                    }
                    continue;
                }

                if (idx > 0 && !lines[idx - 1].TrimStart().StartsWith("```"))
                {
                    sb.Append("\\par");
                }

                if (inCodeBlock)
                {
                    sb.Append("\\pard\\li140\\sl206\\slmult1\\sa8\\f1\\fs").Append(codeHalfPts).Append("\\cf3 ");
                    AppendRunWithFade(sb, line, 3, ref visibleOffset, fadeStart, fadeLen);
                    continue;
                }

                // Headings (compact scale, tight vertical rhythm)
                if (trimmed.StartsWith("### "))
                {
                    sb.Append("\\pard\\sl208\\slmult1\\sb40\\sa24\\f0\\fs").Append(baseHalfPts + 1).Append("\\cf1{\\b ");
                    AppendInlineWithFade(sb, trimmed.Substring(4), baseHalfPts + 1, ref visibleOffset, fadeStart, fadeLen);
                    sb.Append("}");
                    continue;
                }
                if (trimmed.StartsWith("## "))
                {
                    sb.Append("\\pard\\sl208\\slmult1\\sb50\\sa26\\f0\\fs").Append(baseHalfPts + 2).Append("\\cf1{\\b ");
                    AppendInlineWithFade(sb, trimmed.Substring(3), baseHalfPts + 2, ref visibleOffset, fadeStart, fadeLen);
                    sb.Append("}");
                    continue;
                }
                if (trimmed.StartsWith("# "))
                {
                    sb.Append("\\pard\\sl208\\slmult1\\sb50\\sa30\\f0\\fs").Append(baseHalfPts + 3).Append("\\cf1{\\b ");
                    AppendInlineWithFade(sb, trimmed.Substring(2), baseHalfPts + 3, ref visibleOffset, fadeStart, fadeLen);
                    sb.Append("}");
                    continue;
                }

                // Blockquote
                if (trimmed.StartsWith("> "))
                {
                    sb.Append("\\pard\\li150\\sl210\\slmult1\\sa30\\f0\\fs").Append(baseHalfPts).Append("\\cf5 ");
                    AppendInlineWithFade(sb, trimmed.Substring(2), baseHalfPts, ref visibleOffset, fadeStart, fadeLen);
                    continue;
                }

                // Bullet item
                if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• "))
                {
                    sb.Append("\\pard\\li180\\fi-130\\sl210\\slmult1\\sa22\\f0\\fs").Append(baseHalfPts).Append("\\cf1 ");
                    sb.Append("\\u8226?  ");
                    AppendInlineWithFade(sb, trimmed.Substring(2), baseHalfPts, ref visibleOffset, fadeStart, fadeLen);
                    continue;
                }

                // Empty line (compact visual break)
                if (trimmed.Length == 0)
                {
                    sb.Append("\\pard\\sl90\\slmult1\\sa16\\f0\\fs").Append(Math.Max(10, baseHalfPts - 10)).Append(" ");
                    continue;
                }

                // Regular paragraph
                sb.Append("\\pard\\sl212\\slmult1\\sa36\\f0\\fs").Append(baseHalfPts).Append("\\cf1 ");
                AppendInlineWithFade(sb, line, baseHalfPts, ref visibleOffset, fadeStart, fadeLen);
            }

            sb.Append("}");
            return sb.ToString();
        }

        private static int EstimateVisibleCharCount(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int count = 0;
            string[] lines = text.Split('\n');
            bool inCode = false;
            foreach (string line in lines)
            {
                string t = line.TrimStart();
                if (t.StartsWith("```")) { inCode = !inCode; continue; }
                if (inCode) { count += line.Length; continue; }
                string body = line;
                if (t.StartsWith("### ")) body = t.Substring(4);
                else if (t.StartsWith("## ")) body = t.Substring(3);
                else if (t.StartsWith("# ")) body = t.Substring(2);
                else if (t.StartsWith("> ") || t.StartsWith("- ") || t.StartsWith("* ") || t.StartsWith("• ")) body = t.Substring(2);
                // Strip common inline markers for approximate count
                for (int i = 0; i < body.Length; i++)
                {
                    if (body[i] == '*' || body[i] == '`') continue;
                    count++;
                }
            }
            return count;
        }
    }

    internal sealed class ModernRichTextBox : RichTextBox
    {
        private static bool _msftEditLoaded;

        protected override CreateParams CreateParams
        {
            get
            {
                if (!_msftEditLoaded)
                {
                    try { NativeMethods.LoadLibrary("Msftedit.dll"); } catch { }
                    _msftEditLoaded = true;
                }
                var cp = base.CreateParams;
                cp.ClassName = "RICHEDIT50W";
                return cp;
            }
        }

        public bool SuppressErase = false;
        public Action OnEphemeralCopyCompleted;
        public Func<Point, bool> ShouldPassThroughHitTest;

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
            if (SuppressErase && m.Msg == NativeMethods.WM_ERASEBKGND)
            {
                m.Result = new IntPtr(1);
                return;
            }
            if (m.Msg == NativeMethods.WM_COPY)
            {
                string sel = SelectedText;
                if (!string.IsNullOrEmpty(sel))
                {
                    if (ClipboardHelper.SetEphemeralText(sel) && OnEphemeralCopyCompleted != null)
                    {
                        OnEphemeralCopyCompleted();
                    }
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = palette.Surface;
            ForeColor = palette.TextPrimary;
            if (IsHandleCreated)
            {
                try
                {
                    NativeMethods.SetWindowTheme(Handle, palette.Dark ? "DarkMode_Explorer" : "Explorer", null);
                }
                catch { }
            }
        }

        public NativeMethods.POINT GetScrollPosPoint()
        {
            var pt = new NativeMethods.POINT();
            if (IsHandleCreated)
            {
                NativeMethods.SendMessage(Handle, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref pt);
            }
            return pt;
        }

        public void SetScrollPosPoint(NativeMethods.POINT pt)
        {
            if (IsHandleCreated)
            {
                NativeMethods.SendMessage(Handle, NativeMethods.EM_SETSCROLLPOS, IntPtr.Zero, ref pt);
            }
        }

        public void SetRedraw(bool enabled)
        {
            if (IsHandleCreated)
            {
                NativeMethods.SendMessage(Handle, NativeMethods.WM_SETREDRAW, new IntPtr(enabled ? 1 : 0), IntPtr.Zero);
                if (enabled)
                {
                    NativeMethods.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_UPDATENOW);
                }
            }
        }

        /// <summary>
        /// Synchronously measures full wrapped RTF content height in pixels via EM_FORMATRANGE (measure-only).
        /// Immune to scroll offset, current viewport clipping, and RICHEDIT50W deferred background layout.
        /// </summary>
        public int MeasureContentHeightPx(int fallbackWidthPx, int fallbackLineExtraPx)
        {
            if (!IsHandleCreated) return -1;
            int textLen = TextLength;
            if (textLen <= 0) return 0;

            int formatWidthPx = 0;
            var editRect = new NativeMethods.RECT();
            NativeMethods.SendMessage(Handle, NativeMethods.EM_GETRECT, IntPtr.Zero, ref editRect);
            if (editRect.Right - editRect.Left >= 40)
            {
                formatWidthPx = editRect.Right - editRect.Left;
            }
            if (formatWidthPx < 40)
            {
                formatWidthPx = ClientSize.Width >= 40 ? ClientSize.Width : fallbackWidthPx;
            }
            if (formatWidthPx < 40) return -1;

            int measuredPx = -1;
            IntPtr hdc = NativeMethods.GetDC(Handle);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    int dpiX = NativeMethods.GetDeviceCaps(hdc, NativeMethods.LOGPIXELSX);
                    int dpiY = NativeMethods.GetDeviceCaps(hdc, NativeMethods.LOGPIXELSY);
                    if (dpiX <= 0) dpiX = 96;
                    if (dpiY <= 0) dpiY = 96;

                    int widthTwips = Math.Max(720, (int)Math.Floor((formatWidthPx - 2) * 1440.0 / dpiX));
                    int maxHeightTwips = 1440 * 40; // 40 inches ceiling (~3840px at 96 DPI)

                    var fmt = new NativeMethods.FORMATRANGE();
                    fmt.hdc = hdc;
                    fmt.hdcTarget = hdc;
                    fmt.rc = new NativeMethods.RECT { Left = 0, Top = 0, Right = widthTwips, Bottom = maxHeightTwips };
                    fmt.rcPage = fmt.rc;
                    fmt.chrg = new NativeMethods.CHARRANGE { cpMin = 0, cpMax = -1 };

                    NativeMethods.SendMessage(Handle, NativeMethods.EM_FORMATRANGE, IntPtr.Zero, ref fmt);
                    if (fmt.rc.Bottom > fmt.rc.Top)
                    {
                        measuredPx = (int)Math.Ceiling((fmt.rc.Bottom - fmt.rc.Top) * (dpiY / 1440.0));
                    }
                }
                catch { }
                finally
                {
                    try { NativeMethods.SendMessage(Handle, NativeMethods.EM_FORMATRANGE, IntPtr.Zero, IntPtr.Zero); } catch { }
                    NativeMethods.ReleaseDC(Handle, hdc);
                }
            }

            if (measuredPx <= 0)
            {
                try
                {
                    Point firstPos = GetPositionFromCharIndex(0);
                    Point lastPos = GetPositionFromCharIndex(Math.Max(0, textLen - 1));
                    int diffPx = (lastPos.Y - firstPos.Y) + fallbackLineExtraPx;
                    if (diffPx > 0) measuredPx = diffPx;
                }
                catch { }
            }

            return measuredPx;
        }
    }

    /// <summary>
    /// Crisp non-activating layered mini tooltip pill.
    /// Strictly uses SetWindowPos(SWP_NOACTIVATE) without touching Form.Visible so it NEVER deactivates owner/result windows.
    /// </summary>
    internal sealed class MiniTooltipForm : Form
    {
        private ThemePalette _palette;
        private string _text = "";
        private float _scale = 1f;
        private bool _isShown;

        public MiniTooltipForm(ThemePalette palette)
        {
            _palette = palette;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW |
                              NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE |
                              NativeMethods.WS_EX_TRANSPARENT;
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

        public void ShowTip(string text, Point anchorBottomCenter, ThemePalette palette)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                HideTip();
                return;
            }
            _palette = palette;
            _text = text;
            if (!IsHandleCreated) CreateHandle();
            _scale = NativeMethods.GetDpiScale(Handle);

            int padX = NativeMethods.Scale(9, _scale);
            int padY = NativeMethods.Scale(4, _scale);
            int shadow = NativeMethods.Scale(4, _scale);
            float fontPt = Math.Max(7.5f, 8.2f * _scale);
            int w, h;
            using (var font = new Font(NativeMethods.UiFontName, fontPt, FontStyle.Regular, GraphicsUnit.Point))
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                var sz = g.MeasureString(_text, font, NativeMethods.Scale(260, _scale), sf);
                w = (int)Math.Ceiling(sz.Width) + padX * 2 + shadow * 2;
                h = (int)Math.Ceiling(sz.Height) + padY * 2 + shadow * 2;
            }

            var area = Screen.FromPoint(anchorBottomCenter).WorkingArea;
            int x = anchorBottomCenter.X - w / 2;
            int y = anchorBottomCenter.Y;
            if (y + h > area.Bottom - 4) y = anchorBottomCenter.Y - h - NativeMethods.Scale(34, _scale);
            if (x < area.Left + 4) x = area.Left + 4;
            if (x + w > area.Right - 4) x = area.Right - w - 4;

            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                var pillRect = new RectangleF(shadow, shadow, w - shadow * 2 - 1, h - shadow * 2 - 1);
                float rad = NativeMethods.Scale(6, _scale);

                using (var shPath = PixelIcons.CreateRoundedRect(new RectangleF(pillRect.X, pillRect.Y + 1, pillRect.Width, pillRect.Height), rad))
                using (var shBrush = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                {
                    g.FillPath(shBrush, shPath);
                }

                using (var path = PixelIcons.CreateRoundedRect(pillRect, rad))
                using (var bg = new SolidBrush(_palette.TooltipBg))
                {
                    g.FillPath(bg, path);
                }

                using (var font = new Font(NativeMethods.UiFontName, fontPt, FontStyle.Regular, GraphicsUnit.Point))
                using (var brush = new SolidBrush(_palette.TooltipFg))
                using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
                {
                    sf.FormatFlags |= StringFormatFlags.NoWrap;
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    var textBox = new RectangleF(pillRect.X, pillRect.Y + 0.5f * _scale, pillRect.Width, pillRect.Height);
                    g.DrawString(_text, font, brush, textBox, sf);
                }

                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    x, y, w, h,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW
                );
                NativeMethods.PresentLayeredBitmap(Handle, bmp, new Point(x, y), 245);
                _isShown = true;
            }
        }

        public void HideTip()
        {
            if (!_isShown) return;
            _isShown = false;
            if (IsHandleCreated)
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_HIDEWINDOW
                );
            }
        }
    }

    internal sealed class SliderStopItem
    {
        public string Id;
        public string Label;
    }

    /// <summary>
    /// Shared 图3 discrete capsule pill reasoning slider geometry, hit-testing, and GDI+ renderer.
    /// Used identically by ModelQuickPanelForm and SettingsWindowForm (Tab 0 & Tab 1).
    /// </summary>
    internal static class ReasoningSliderPainter
    {
        public const int TrackHeightDip = 24;
        public const int ReadoutHeightDip = 32;
        public const int TrackGapDip = 4;

        public static float GetStopX(RectangleF trackRect, int count, int index)
        {
            float r = trackRect.Height / 2f;
            float minX = trackRect.X + r;
            float maxX = trackRect.Right - r;
            if (count <= 1) return minX;
            float span = Math.Max(1f, maxX - minX);
            return minX + ((float)index / (count - 1)) * span;
        }

        public static int MapClientXToStop(RectangleF trackRect, int count, int clientX)
        {
            if (count <= 1 || trackRect.Width <= 1f) return 0;
            float r = trackRect.Height / 2f;
            float minX = trackRect.X + r;
            float maxX = trackRect.Right - r;
            float span = Math.Max(1f, maxX - minX);
            float ratio = (clientX - minX) / span;
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            int idx = (int)Math.Round(ratio * (count - 1));
            if (idx < 0) idx = 0;
            if (idx >= count) idx = count - 1;
            return idx;
        }

        public static Point GetStopTipAnchorClient(RectangleF trackRect, int count, int index, float scale)
        {
            float sx = GetStopX(trackRect, count, index);
            return new Point((int)Math.Round(sx), (int)Math.Round(trackRect.Bottom + 5f * scale));
        }

        /// <summary>
        /// Continuous pointer-to-thumb X with gentle magnetic detent pull near each discrete stop.
        /// Gives tactile drag glide between notches before springing cleanly onto the target stop on release.
        /// </summary>
        public static float ComputeMagneticDragX(RectangleF trackRect, int count, int clientX)
        {
            float r = trackRect.Height / 2f;
            float minX = trackRect.X + r;
            float maxX = trackRect.Right - r;
            if (count <= 1 || maxX <= minX) return minX;
            float span = maxX - minX;
            float rawRel = (clientX - minX) / span;
            if (rawRel < 0f) rawRel = 0f;
            if (rawRel > 1f) rawRel = 1f;
            float pos = rawRel * (count - 1);
            float nearest = (float)Math.Round(pos);
            float delta = pos - nearest; // [-0.5, 0.5]
            float pulled = pos - 0.24f * (float)Math.Sin(delta * Math.PI);
            float rel = pulled / (count - 1);
            if (rel < 0f) rel = 0f;
            if (rel > 1f) rel = 1f;
            return minX + rel * span;
        }

        /// <summary>
        /// Frame-rate independent damped spring step for silky thumb glide + press-scale micro-motion.
        /// Returns true while still animating so callers immediately stop their timer once settled (0% idle CPU).
        /// </summary>
        public static bool StepSpring(
            ref float pos,
            ref float velocity,
            float target,
            ref float pressAmount,
            float targetPress,
            ref long lastStamp)
        {
            long now = Stopwatch.GetTimestamp();
            float dt = 0.016f;
            if (lastStamp > 0)
            {
                double secs = (now - lastStamp) / (double)Stopwatch.Frequency;
                if (secs < 0.004) secs = 0.004;
                if (secs > 0.032) secs = 0.032;
                dt = (float)secs;
            }
            lastStamp = now;

            bool moving = false;
            if (target >= 0f)
            {
                if (pos < 0f)
                {
                    pos = target;
                    velocity = 0f;
                }
                else
                {
                    // Slightly underdamped tactile spring (crisp ~170ms settle, whisper of snap without bounce)
                    const float stiffness = 340f;
                    const float damping = 30.5f;
                    float force = (target - pos) * stiffness;
                    velocity += (force - velocity * damping) * dt;
                    pos += velocity * dt;

                    if (Math.Abs(target - pos) < 0.18f && Math.Abs(velocity) < 3.0f)
                    {
                        pos = target;
                        velocity = 0f;
                    }
                    else
                    {
                        moving = true;
                    }
                }
            }

            float pDiff = targetPress - pressAmount;
            if (Math.Abs(pDiff) > 0.015f)
            {
                float alpha = Math.Min(1f, dt * 18f);
                pressAmount += pDiff * alpha;
                moving = true;
            }
            else
            {
                pressAmount = targetPress;
            }

            return moving;
        }

        private static void DrawCenteredText(Graphics g, string text, Font font, Color color, RectangleF rect, float scale)
        {
            using (var br = new SolidBrush(color))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? "", font, br, new RectangleF(rect.X, rect.Y + 0.5f * scale, rect.Width, rect.Height), sf);
            }
        }

        public static void Draw(
            Graphics g,
            Rectangle readoutRect,
            RectangleF trackRect,
            IList<SliderStopItem> stops,
            int activeIdx,
            int hoverIdx,
            bool dragging,
            float animThumbX,
            string modelSubtitle,
            ThemePalette palette,
            float scale,
            float pressAmount = 0f)
        {
            int count = stops != null ? stops.Count : 0;
            int topLineH = NativeMethods.Scale(17, scale);
            int subLineH = Math.Max(NativeMethods.Scale(13, scale), readoutRect.Height - topLineH);
            // Full-width optically centered tier header (no top-left lightning icon)
            var topLineRect = new RectangleF(readoutRect.X, readoutRect.Y, readoutRect.Width, topLineH);
            var subLineRect = new RectangleF(readoutRect.X, readoutRect.Y + topLineH, readoutRect.Width, subLineH);

            using (var tierFont = new Font(NativeMethods.UiFontName, 9.5f, FontStyle.Bold, GraphicsUnit.Point))
            using (var subFont = new Font(NativeMethods.UiFontName, 7.8f, FontStyle.Regular, GraphicsUnit.Point))
            {
                if (count == 0)
                {
                    DrawCenteredText(g, "不支持调节", tierFont, palette.TextMuted, topLineRect, scale);
                    string emptySub = string.IsNullOrEmpty(modelSubtitle)
                        ? "当前模型直接输出"
                        : (modelSubtitle + " · 当前模型直接输出");
                    DrawCenteredText(g, emptySub, subFont, palette.TextMuted, subLineRect, scale);
                    return;
                }

                if (count == 1)
                {
                    var only = stops[0];
                    bool isOff = EffortLabels.IsOffLike(only.Id);
                    DrawCenteredText(g, only.Label, tierFont, palette.TextMuted, topLineRect, scale);
                    string lockedSub = (string.IsNullOrEmpty(modelSubtitle) ? "当前模型" : modelSubtitle) + " · 固定单一档位（不可切换）";
                    DrawCenteredText(g, lockedSub, subFont, palette.TextMuted, subLineRect, scale);

                    if (!trackRect.IsEmpty)
                    {
                        float rad = trackRect.Height / 2f;
                        float lockedCy = trackRect.Y + rad;
                        float minX = trackRect.X + rad;
                        float maxX = trackRect.Right - rad;
                        float lockedX = isOff ? minX : maxX;

                        using (var tp = PixelIcons.CreateRoundedRect(trackRect, rad))
                        using (var tb = new SolidBrush(isOff ? palette.SliderTrackBg : ThemePalette.Blend(palette.SliderTrackBg, palette.TextMuted, 0.28f)))
                        using (var tpen = new Pen(Color.FromArgb(palette.Dark ? 42 : 34, palette.TextMuted), 1f))
                        {
                            g.FillPath(tb, tp);
                            g.DrawPath(tpen, tp);
                        }

                        float cDotD = 4.0f * scale;
                        float cDotR = cDotD / 2f;
                        float centerX = trackRect.X + trackRect.Width / 2f;
                        if (Math.Abs(centerX - lockedX) > rad * 0.7f)
                        {
                            using (var cdb = new SolidBrush(Color.FromArgb(palette.Dark ? 85 : 70, palette.TextMuted)))
                            {
                                g.FillEllipse(cdb, centerX - cDotR, lockedCy - cDotR, cDotD, cDotD);
                            }
                        }

                        float borderW = Math.Max(1.3f, 1.5f * scale);
                        float inset = borderW * 0.5f;
                        var thumbRect = new RectangleF(lockedX - rad + inset, trackRect.Y + inset, trackRect.Height - inset * 2f, trackRect.Height - inset * 2f);
                        var shRect = new RectangleF(thumbRect.X, thumbRect.Y + 1.0f * scale, thumbRect.Width, thumbRect.Height);
                        using (var sb = new SolidBrush(Color.FromArgb(palette.Dark ? 48 : 20, 0, 0, 0)))
                        {
                            g.FillEllipse(sb, shRect);
                        }
                        using (var kb = new SolidBrush(palette.SliderThumbBg))
                        using (var kp = new Pen(palette.SliderThumbBorder, borderW))
                        {
                            g.FillEllipse(kb, thumbRect);
                            g.DrawEllipse(kp, thumbRect);
                        }
                    }
                    return;
                }

                if (activeIdx < 0) activeIdx = 0;
                if (activeIdx >= count) activeIdx = count - 1;

                // Clean centered blue active tier + centered model subtitle
                DrawCenteredText(g, stops[activeIdx].Label, tierFont, palette.AccentBlue, topLineRect, scale);
                if (!string.IsNullOrEmpty(modelSubtitle))
                {
                    DrawCenteredText(g, modelSubtitle, subFont, palette.TextSecondary, subLineRect, scale);
                }

                if (trackRect.IsEmpty) return;

                float trackRad = trackRect.Height / 2f;
                float trackCy = trackRect.Y + trackRad;
                float leftStopX = trackRect.X + trackRad;
                float rightStopX = trackRect.Right - trackRad;
                float targetX = GetStopX(trackRect, count, activeIdx);
                float clampedAnim = animThumbX;
                if (clampedAnim >= leftStopX - 6f * scale && clampedAnim <= rightStopX + 6f * scale)
                {
                    if (clampedAnim < leftStopX) clampedAnim = leftStopX;
                    if (clampedAnim > rightStopX) clampedAnim = rightStopX;
                }
                else
                {
                    clampedAnim = targetX;
                }
                float thumbX = clampedAnim;

                float pAmt = pressAmount;
                if (dragging && pAmt < 1f) pAmt = 1f;
                if (pAmt < 0f) pAmt = 0f;
                if (pAmt > 1f) pAmt = 1f;

                // 1. Thick capsule pill unfilled background
                using (var trackPath = PixelIcons.CreateRoundedRect(trackRect, trackRad))
                {
                    using (var tb = new SolidBrush(palette.SliderTrackBg))
                    {
                        g.FillPath(tb, trackPath);
                    }

                    // 2. Left blue fill (strictly SKIP when thumb rests at leftmost stop to prevent left-edge bleed)
                    if (thumbX > leftStopX + 0.35f)
                    {
                        float fillRight = Math.Min(trackRect.Right, thumbX + trackRad);
                        float fillW = Math.Max(0f, fillRight - trackRect.X);
                        if (fillW > 0.5f)
                        {
                            var clipState = g.Save();
                            g.SetClip(trackPath);
                            try
                            {
                                var fillRect = new RectangleF(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                                using (var fillPath = PixelIcons.CreateRoundedRect(fillRect, trackRad))
                                using (var fb = new SolidBrush(palette.AccentTrackFill))
                                {
                                    g.FillPath(fb, fillPath);
                                }
                            }
                            finally
                            {
                                g.Restore(clipState);
                            }
                        }
                    }
                }

                // 3. Embedded discrete stop dots with silky proximity fade as the sliding thumb glides past
                float dotD = 4.5f * scale;
                float dotR = dotD / 2f;
                float fadeInner = trackRad * 0.58f;
                float fadeOuter = trackRad * 1.12f;
                for (int i = 0; i < count; i++)
                {
                    float sx = GetStopX(trackRect, count, i);
                    float dist = Math.Abs(sx - thumbX);
                    if (dist <= fadeInner) continue;

                    float alphaFactor = dist >= fadeOuter ? 1f : (dist - fadeInner) / Math.Max(0.1f, fadeOuter - fadeInner);
                    bool insideFill = sx < thumbX;
                    Color baseDotCol = insideFill ? palette.SliderDotFilled : palette.SliderDotUnfilled;
                    int dotAlpha = Math.Max(0, Math.Min(255, (int)Math.Round(baseDotCol.A * alphaFactor)));
                    Color dotCol = Color.FromArgb(dotAlpha, baseDotCol.R, baseDotCol.G, baseDotCol.B);

                    if (!dragging && hoverIdx == i && alphaFactor > 0.4f)
                    {
                        float hr = 4.5f * scale;
                        int ha = (int)Math.Round((palette.Dark ? 58 : 42) * alphaFactor);
                        using (var hdb = new SolidBrush(Color.FromArgb(ha, palette.AccentBlue)))
                        {
                            g.FillEllipse(hdb, sx - hr, trackCy - hr, hr * 2f, hr * 2f);
                        }
                    }
                    float curR = (!dragging && hoverIdx == i) ? dotR * 1.18f : dotR;
                    using (var db = new SolidBrush(dotCol))
                    {
                        g.FillEllipse(db, sx - curR, trackCy - curR, curR * 2f, curR * 2f);
                    }
                }

                // 4. Smooth hover / drag halo ring around thumb
                if (pAmt > 0.02f || hoverIdx >= 0)
                {
                    float baseHalo = (hoverIdx >= 0 ? 1.8f : 0f) * scale;
                    float haloExpand = Math.Max(baseHalo, pAmt * 3.4f * scale);
                    int haloAlpha = Math.Max(
                        hoverIdx >= 0 ? (palette.Dark ? 34 : 22) : 0,
                        (int)Math.Round((palette.Dark ? 48 : 34) * pAmt)
                    );
                    float haloR = trackRad + haloExpand;
                    using (var hb = new SolidBrush(Color.FromArgb(haloAlpha, palette.AccentBlue)))
                    {
                        g.FillEllipse(hb, thumbX - haloR, trackCy - haloR, haloR * 2f, haloR * 2f);
                    }
                }

                // 5. Large white circular thumb with smooth press scale + elevated 2-layer drop shadow + crisp border
                float strokeW = Math.Max(1.3f, 1.5f * scale);
                float strokeInset = strokeW * 0.5f;
                float extraR = ((hoverIdx >= 0 && pAmt < 0.4f) ? 0.45f : 0f) * scale + pAmt * 1.15f * scale;
                float knobR = trackRad - strokeInset + extraR;
                var knobRect = new RectangleF(
                    thumbX - knobR,
                    trackCy - knobR,
                    knobR * 2f,
                    knobR * 2f
                );
                float shLift = (1.5f + pAmt * 0.9f) * scale;
                var shOuter = new RectangleF(knobRect.X - (0.3f + pAmt * 0.35f) * scale, knobRect.Y + shLift, knobRect.Width + (0.6f + pAmt * 0.7f) * scale, knobRect.Height + 0.6f * scale);
                var shInner = new RectangleF(knobRect.X, knobRect.Y + (0.8f + pAmt * 0.4f) * scale, knobRect.Width, knobRect.Height);
                using (var sb1 = new SolidBrush(Color.FromArgb(palette.Dark ? (int)(45 + 18 * pAmt) : (int)(14 + 10 * pAmt), 0, 0, 0)))
                using (var sb2 = new SolidBrush(Color.FromArgb(palette.Dark ? (int)(65 + 20 * pAmt) : (int)(24 + 10 * pAmt), 0, 0, 0)))
                {
                    g.FillEllipse(sb1, shOuter);
                    g.FillEllipse(sb2, shInner);
                }
                using (var kb = new SolidBrush(palette.SliderThumbBg))
                using (var kp = new Pen(palette.SliderThumbBorder, strokeW))
                {
                    g.FillEllipse(kb, knobRect);
                    g.DrawEllipse(kp, knobRect);
                }
            }
        }
    }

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

    /// <summary>
    /// True capsule-shaped, icon-only floating selection toolbar with dsh-lite black pixel-art icons
    /// and a right-side ">" chevron that opens ModelQuickPanelForm.
    /// Rendered via per-pixel alpha UpdateLayeredWindow for silky semicircular ends and soft drop shadow.
    /// </summary>
    internal sealed class SelectionToolbarForm : Form
    {
        private readonly Action<string, string, Point, RunModelOverride> _onActionSelected;
        private readonly Action _onRequestFreshModels;
        private readonly Action<RunModelOverride> _onWarmRoute;
        private readonly ModelQuickPanelForm _drawer;
        private readonly MiniTooltipForm _miniTip;
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private readonly System.Windows.Forms.Timer _tipTimer;

        private HelperConfig _config;
        private ModelCatalogCache _catalog;
        private ThemePalette _palette;
        private string _selectedText;
        private Point _anchorScreenPoint;
        private float _scale = 1f;

        private int _shadowPad;
        private Rectangle _pillRect; // Local coords inside layered bitmap
        private readonly List<Rectangle> _actionRects = new List<Rectangle>();
        private Rectangle _expandRect;
        private int _hoverSlot = -1; // 0..N-1 = actions, 100 = expand ">"
        private byte _currentAlpha = 255;
        private float _fadeProgress = 1f;
        private bool _drawerOpen;
        private Bitmap _fadeBitmap;

        public ModelQuickPanelForm Drawer { get { return _drawer; } }

        public void SetDrawerOpenForPreview(bool open)
        {
            _drawerOpen = open;
        }

        public SelectionToolbarForm(
            HelperConfig config,
            ModelCatalogCache catalog,
            Action<string, string, Point, RunModelOverride> onActionSelected,
            Action onRequestFreshModels,
            Action<string, string, string> onPersistModel,
            Action onOpenSettings,
            Action<RunModelOverride> onWarmRoute)
        {
            _config = config;
            _catalog = catalog;
            _onActionSelected = onActionSelected;
            _onRequestFreshModels = onRequestFreshModels;
            _onWarmRoute = onWarmRoute;
            _palette = new ThemePalette(config.ResolveDarkMode());

            _miniTip = new MiniTooltipForm(_palette);
            _drawer = new ModelQuickPanelForm(_palette, catalog, () => RenderLayered(), onPersistModel, onOpenSettings, onWarmRoute);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;

            _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _fadeTimer.Tick += (s, e) =>
            {
                if (!Visible) { _fadeTimer.Stop(); InvalidateFadeCache(); return; }
                _fadeProgress = Math.Min(1f, _fadeProgress + 0.16f);
                float inv = 1f - _fadeProgress;
                float eased = 1f - inv * inv * inv;
                int next = (int)Math.Round(36f + (255f - 36f) * eased);
                if (_fadeProgress >= 1f || next >= 255)
                {
                    _currentAlpha = 255;
                    _fadeTimer.Stop();
                }
                else
                {
                    _currentAlpha = (byte)next;
                }
                PresentFadeFrame();
            };

            _tipTimer = new System.Windows.Forms.Timer { Interval = 220 };
            _tipTimer.Tick += (s, e) =>
            {
                _tipTimer.Stop();
                ShowTooltipForHoveredSlot();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW |
                              NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE;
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
            if (m.Msg == NativeMethods.WM_NCHITTEST)
            {
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                Point local = PointToClient(new Point(x, y));
                if (!_pillRect.Contains(local))
                {
                    m.Result = new IntPtr(NativeMethods.HTTRANSPARENT);
                    return;
                }
                m.Result = new IntPtr(NativeMethods.HTCLIENT);
                return;
            }
            base.WndProc(ref m);
        }

        public void RefreshThemeAndModels(HelperConfig config, ModelCatalogCache catalog)
        {
            _config = config;
            _catalog = catalog;
            _palette = new ThemePalette(config.ResolveDarkMode());
            _drawer.SyncFromHost(config, catalog, _palette);
            if (Visible)
            {
                RecalculateLayout();
                RenderLayered();
            }
        }

        private void RecalculateLayout()
        {
            _scale = NativeMethods.GetDpiScale(IsHandleCreated ? Handle : IntPtr.Zero);
            _shadowPad = NativeMethods.Scale(10, _scale);

            int pillH = NativeMethods.Scale(36, _scale);
            int padLeft = NativeMethods.Scale(11, _scale);
            int padRight = NativeMethods.Scale(5, _scale);
            int whaleW = NativeMethods.Scale(20, _scale);
            int divGap = NativeMethods.Scale(11, _scale);
            int btnW = NativeMethods.Scale(28, _scale);
            int btnH = NativeMethods.Scale(28, _scale);
            int btnGap = NativeMethods.Scale(5, _scale);
            int expandW = NativeMethods.Scale(28, _scale);

            _actionRects.Clear();
            int curX = _shadowPad + padLeft + whaleW + divGap;
            int btnY = _shadowPad + (pillH - btnH) / 2;

            for (int i = 0; i < _config.Actions.Count; i++)
            {
                _actionRects.Add(new Rectangle(curX, btnY, btnW, btnH));
                curX += btnW + btnGap;
            }

            // Right hairline divider + ">" expand button
            curX += NativeMethods.Scale(5, _scale);
            _expandRect = new Rectangle(curX, btnY, expandW, btnH);
            curX += expandW + padRight;

            int pillW = curX - _shadowPad;
            _pillRect = new Rectangle(_shadowPad, _shadowPad, pillW, pillH);
            Size = new Size(pillW + _shadowPad * 2, pillH + _shadowPad * 2);
        }

        public Rectangle GetPillScreenBounds()
        {
            if (IsHandleCreated)
            {
                NativeMethods.RECT r;
                if (NativeMethods.GetWindowRect(Handle, out r))
                {
                    return new Rectangle(r.Left + _pillRect.X, r.Top + _pillRect.Y, _pillRect.Width, _pillRect.Height);
                }
            }
            return new Rectangle(Left + _pillRect.X, Top + _pillRect.Y, _pillRect.Width, _pillRect.Height);
        }

        public void ShowForSelection(string text, Point cursorScreenPt, bool preferAbove)
        {
            if (string.IsNullOrEmpty(text) || _config.Actions.Count == 0) return;

            _selectedText = text;
            _hoverSlot = -1;
            _drawerOpen = false;
            _drawer.Hide();
            _miniTip.HideTip();
            _drawer.ResetForNewSelection(_config);
            _palette = new ThemePalette(_config.ResolveDarkMode());

            if (!IsHandleCreated) CreateHandle();
            RecalculateLayout();

            var screen = Screen.FromPoint(cursorScreenPt).WorkingArea;
            int clearance = NativeMethods.Scale(14, _scale);
            int pillCenterOffset = _shadowPad + _pillRect.Width / 2;

            int x = cursorScreenPt.X - pillCenterOffset;
            int y = preferAbove
                ? (cursorScreenPt.Y - _pillRect.Height - clearance - _shadowPad)
                : (cursorScreenPt.Y + clearance - _shadowPad);

            if (y + _shadowPad + _pillRect.Height > screen.Bottom - 8)
            {
                y = cursorScreenPt.Y - _pillRect.Height - clearance - _shadowPad;
            }
            if (y + _shadowPad < screen.Top + 8)
            {
                y = cursorScreenPt.Y + clearance - _shadowPad;
            }
            if (x + _shadowPad < screen.Left + 8) x = screen.Left + 8 - _shadowPad;
            if (x + _shadowPad + _pillRect.Width > screen.Right - 8) x = screen.Right - 8 - _pillRect.Width - _shadowPad;

            Location = new Point(x, y);
            _anchorScreenPoint = new Point(x + _shadowPad, y + _shadowPad);

            _fadeProgress = 0.08f;
            _currentAlpha = 48;
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                x, y, Width, Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW
            );
            Visible = true;
            RenderLayered();
            _fadeTimer.Start();
            if (_onWarmRoute != null) _onWarmRoute(null);
        }

        public void HideAndWipe()
        {
            _fadeTimer.Stop();
            _tipTimer.Stop();
            InvalidateFadeCache();
            _miniTip.HideTip();
            _drawerOpen = false;
            _drawer.Hide();
            _drawer.ResetForNewSelection(_config);
            _selectedText = null;
            _hoverSlot = -1;
            if (Visible) Hide();
        }

        public bool ContainsScreenPoint(Point pt)
        {
            if (_drawerOpen && _drawer.ContainsScreenPoint(pt)) return true;
            return Visible && GetPillScreenBounds().Contains(pt);
        }

        private void ShowTooltipForHoveredSlot()
        {
            if (!Visible || _hoverSlot < 0) return;
            string tip = "";
            Rectangle target = Rectangle.Empty;

            if (_hoverSlot == 100)
            {
                tip = _drawerOpen ? "收起模型设置" : "切换模型与思考强度";
                target = _expandRect;
            }
            else if (_hoverSlot >= 0 && _hoverSlot < _config.Actions.Count && _hoverSlot < _actionRects.Count)
            {
                tip = _config.Actions[_hoverSlot].Label;
                target = _actionRects[_hoverSlot];
            }

            if (!string.IsNullOrEmpty(tip) && !target.IsEmpty)
            {
                var anchor = new Point(Left + target.X + target.Width / 2, Top + _pillRect.Bottom + NativeMethods.Scale(5, _scale));
                _miniTip.ShowTip(tip, anchor, _palette);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = -1;
            for (int i = 0; i < _actionRects.Count; i++)
            {
                if (_actionRects[i].Contains(e.Location)) { next = i; break; }
            }
            if (next == -1 && _expandRect.Contains(e.Location)) next = 100;

            if (next != _hoverSlot)
            {
                _hoverSlot = next;
                Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
                _miniTip.HideTip();
                _tipTimer.Stop();
                if (next >= 0) _tipTimer.Start();
                RenderLayered();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _tipTimer.Stop();
            _miniTip.HideTip();
            if (_hoverSlot != -1)
            {
                _hoverSlot = -1;
                Cursor = Cursors.Default;
                RenderLayered();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            _tipTimer.Stop();
            _miniTip.HideTip();

            if (_expandRect.Contains(e.Location))
            {
                _drawerOpen = !_drawerOpen;
                if (_drawerOpen)
                {
                    _onRequestFreshModels();
                    _drawer.ShowAttachedTo(GetPillScreenBounds(), _palette, _config, _catalog);
                }
                else
                {
                    _drawer.Hide();
                }
                RenderLayered();
                return;
            }

            for (int i = 0; i < _actionRects.Count && i < _config.Actions.Count; i++)
            {
                if (_actionRects[i].Contains(e.Location))
                {
                    string actionId = _config.Actions[i].Id;
                    string textCopy = _selectedText;
                    Point anchor = _anchorScreenPoint;
                    RunModelOverride runOverride = _drawer.BuildRunOverrideIfNeeded();
                    HideAndWipe();
                    if (!string.IsNullOrEmpty(textCopy))
                    {
                        _onActionSelected(actionId, textCopy, anchor, runOverride);
                    }
                    return;
                }
            }
        }

        public Bitmap RenderCapsuleBitmap()
        {
            var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float radius = _pillRect.Height / 2f;

                // Soft multi-layer translucent shadow around true capsule silhouette
                int[] shadowAlpha = _palette.Dark ? new[] { 24, 18, 12, 7 } : new[] { 16, 12, 8, 4 };
                for (int s = shadowAlpha.Length - 1; s >= 0; s--)
                {
                    float spread = (s + 1) * 1.4f * _scale;
                    var sr = new RectangleF(
                        _pillRect.X - spread * 0.5f,
                        _pillRect.Y + (s + 1) * 0.85f * _scale,
                        _pillRect.Width + spread,
                        _pillRect.Height + spread * 0.6f
                    );
                    using (var sp = PixelIcons.CreateRoundedRect(sr, sr.Height / 2f))
                    using (var sb = new SolidBrush(Color.FromArgb(shadowAlpha[s], 0, 0, 0)))
                    {
                        g.FillPath(sb, sp);
                    }
                }

                // Capsule fill & hairline border
                var pf = new RectangleF(_pillRect.X, _pillRect.Y, _pillRect.Width - 1, _pillRect.Height - 1);
                using (var pillPath = PixelIcons.CreateRoundedRect(pf, radius))
                using (var bgBrush = new SolidBrush(_palette.Surface))
                using (var borderPen = new Pen(_palette.Border, 1f))
                {
                    g.FillPath(bgBrush, pillPath);
                    g.DrawPath(borderPen, pillPath);
                }

                // Left: exact 1:1 dsh-lite black pixel whale (20x20 grid)
                int whaleSize = NativeMethods.Scale(20, _scale);
                var whaleRect = new Rectangle(
                    _pillRect.X + NativeMethods.Scale(10, _scale),
                    _pillRect.Y + (_pillRect.Height - whaleSize) / 2,
                    whaleSize,
                    whaleSize
                );
                PixelIcons.DrawWhale(g, whaleRect, _palette.PixelInk, _palette.PixelMid);

                // Subtle vertical hairline divider after whale
                int div1X = whaleRect.Right + NativeMethods.Scale(6, _scale);
                int divPad = NativeMethods.Scale(10, _scale);
                using (var sepPen = new Pen(_palette.Separator, 1f))
                {
                    g.DrawLine(sepPen, div1X, _pillRect.Y + divPad, div1X, _pillRect.Bottom - divPad);
                }

                // Pure pixel-art icon action buttons (no text labels!)
                int iconSz = NativeMethods.Scale(16, _scale);
                for (int i = 0; i < _actionRects.Count && i < _config.Actions.Count; i++)
                {
                    var r = _actionRects[i];
                    bool hovered = (_hoverSlot == i);
                    if (hovered)
                    {
                        using (var hp = PixelIcons.CreateRoundedRect(r, r.Height / 2f))
                        using (var hb = new SolidBrush(_palette.HoverBg))
                        {
                            g.FillPath(hb, hp);
                        }
                    }

                    var ir = new Rectangle(r.X + (r.Width - iconSz) / 2, r.Y + (r.Height - iconSz) / 2, iconSz, iconSz);
                    PixelIcons.DrawAction(g, _config.Actions[i].Id, ir, hovered ? _palette.PixelInk : _palette.PixelMid);
                }

                // Right vertical hairline divider before ">"
                int div2X = _expandRect.X - NativeMethods.Scale(4, _scale);
                using (var sepPen = new Pen(_palette.Separator, 1f))
                {
                    g.DrawLine(sepPen, div2X, _pillRect.Y + divPad, div2X, _pillRect.Bottom - divPad);
                }

                // Right ">" (or downward "v" when expanded) pixel chevron
                bool expHover = (_hoverSlot == 100);
                if (_drawerOpen || expHover)
                {
                    using (var hp = PixelIcons.CreateRoundedRect(_expandRect, _expandRect.Height / 2f))
                    using (var hb = new SolidBrush(_drawerOpen ? _palette.ActivePillBg : _palette.HoverBg))
                    {
                        g.FillPath(hb, hp);
                    }
                }
                int chevSz = NativeMethods.Scale(16, _scale);
                var chevRect = new Rectangle(
                    _expandRect.X + (_expandRect.Width - chevSz) / 2,
                    _expandRect.Y + (_expandRect.Height - chevSz) / 2,
                    chevSz,
                    chevSz
                );
                Color chevColor = _drawerOpen ? _palette.ActivePillFg : (expHover ? _palette.PixelInk : _palette.PixelMuted);
                if (_drawerOpen) PixelIcons.DrawChevronDown16(g, chevRect, chevColor);
                else PixelIcons.DrawChevronRight(g, chevRect, chevColor);

                // Subtle pixel indicator dot if a one-time override is staged while drawer is collapsed
                if (!_drawerOpen && _drawer.HasPendingOneTimeOverride)
                {
                    int dotSz = Math.Max(3, NativeMethods.Scale(4, _scale));
                    using (var br = new SolidBrush(_palette.PixelInk))
                    {
                        g.FillRectangle(br, _expandRect.Right - dotSz - 2, _expandRect.Y + 3, dotSz, dotSz);
                    }
                }
            }
            return bmp;
        }

        private void InvalidateFadeCache()
        {
            if (_fadeBitmap != null)
            {
                try { _fadeBitmap.Dispose(); } catch { }
                _fadeBitmap = null;
            }
        }

        private void PresentFadeFrame()
        {
            if (!IsHandleCreated || !Visible) { InvalidateFadeCache(); return; }
            if (_fadeBitmap == null) _fadeBitmap = RenderCapsuleBitmap();
            NativeMethods.PresentLayeredBitmap(Handle, _fadeBitmap, Location, _currentAlpha);
            if (!_fadeTimer.Enabled) InvalidateFadeCache();
        }

        private void RenderLayered()
        {
            InvalidateFadeCache();
            if (!IsHandleCreated || !Visible) return;
            _fadeBitmap = RenderCapsuleBitmap();
            NativeMethods.PresentLayeredBitmap(Handle, _fadeBitmap, Location, _currentAlpha);
            if (!_fadeTimer.Enabled) InvalidateFadeCache();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _fadeTimer.Stop(); _fadeTimer.Dispose(); } catch { }
                try { _tipTimer.Stop(); _tipTimer.Dispose(); } catch { }
                InvalidateFadeCache();
                try { _miniTip.Dispose(); } catch { }
                try { _drawer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Ultra-lightweight, on-demand native monochrome settings window (no DSH frontend required).
    /// Created lazily when clicking the pixel gear button in the expanded drawer, disposed on close
    /// followed by TrimWorkingSet() so idle memory stays minimal.
    /// </summary>
    internal sealed class SettingsWindowForm : Form
    {
        private readonly Action<Dictionary<string, object>> _onUpdateSettings;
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
        private string _toastText = "";
        private bool _toastActive;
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
            Action<Dictionary<string, object>> onUpdateSettings,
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
            _promptBox.HandleCreated += (s, e) => ApplyTextBoxNativeTheme(_promptBox);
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
            _excludedBox.HandleCreated += (s, e) => ApplyTextBoxNativeTheme(_excludedBox);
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
            _tplNameBox.HandleCreated += (s, e) => ApplyTextBoxNativeTheme(_tplNameBox);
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
                FlashSaved("已刷新（共 " + _catalog.Models.Count + " 个可用模型）");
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
                if (force || !_promptDrafts.ContainsKey(id) || (!_dirtyPromptActions.Contains(id) && !_promptBox.Focused))
                {
                    _promptDrafts[id] = prompt;
                    if (force) _dirtyPromptActions.Remove(id);
                }
            }
            if (force || (!_dirtyExcluded && !_excludedBox.Focused))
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

        private void ApplyTextBoxNativeTheme(TextBox tb)
        {
            if (tb == null || tb.IsDisposed || !tb.IsHandleCreated) return;
            try
            {
                NativeMethods.SetWindowTheme(tb.Handle, _palette.Dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }

        private void ApplyScaleAndTheme()
        {
            _scale = NativeMethods.GetDpiScale(IsHandleCreated ? Handle : IntPtr.Zero);
            BackColor = _palette.Surface;
            int targetW = NativeMethods.Scale(424, _scale);
            int targetH = NativeMethods.Scale(568, _scale);
            var area = Screen.FromPoint(IsHandleCreated ? Location : Cursor.Position).WorkingArea;
            if (area.Height > 200) targetH = Math.Min(targetH, area.Height - 24);
            Size = new Size(targetW, targetH);

            string uiFont = NativeMethods.UiFontName;
            if (_inputFont == null || !string.Equals(_inputFont.Name, uiFont, StringComparison.Ordinal))
            {
                var oldFont = _inputFont;
                var nextFont = new Font(uiFont, 8.4f, FontStyle.Regular, GraphicsUnit.Point);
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
            ApplyTextBoxNativeTheme(_promptBox);
            ApplyTextBoxNativeTheme(_excludedBox);
            ApplyTextBoxNativeTheme(_tplNameBox);

            if (IsHandleCreated) NativeMethods.ApplyWindowChrome(Handle, _palette);
        }

        private void FlashSaved(string msg)
        {
            _toastText = string.IsNullOrEmpty(msg) ? "已保存并同步" : msg;
            _toastActive = true;
            _toastTimer.Stop();
            _toastTimer.Start();
            Invalidate();
        }

        private void EmitPatch(Dictionary<string, object> patch, string toast)
        {
            if (_onUpdateSettings != null) _onUpdateSettings(patch);
            FlashSaved(toast);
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
                FlashSaved("请输入模板名称");
                try { _tplNameBox.Focus(); } catch { }
                return;
            }
            if (label.Length > 40) label = label.Substring(0, 40).Trim();

            string prompt = HelperConfig.NormalizePrompt(_promptBox.Text ?? "");
            if (string.IsNullOrEmpty(prompt))
            {
                FlashSaved("提示词内容不能为空");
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
                    FlashSaved("最多可保存 32 个自定义模板");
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
                FlashSaved("至少保留一个场景模板");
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
            int pad = NativeMethods.Scale(16, _scale);
            int headerH = NativeMethods.Scale(42, _scale);
            _headerRect = new Rectangle(0, 0, w, headerH);

            int closeSz = NativeMethods.Scale(24, _scale);
            _closeBtnRect = new Rectangle(w - pad - closeSz, (headerH - closeSz) / 2, closeSz, closeSz);

            // Top 3 segmented tabs
            int tabY = headerH + NativeMethods.Scale(10, _scale);
            int tabH = NativeMethods.Scale(30, _scale);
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
            int footH = NativeMethods.Scale(46, _scale);
            int footY = h - footH;
            int fBtnH = NativeMethods.Scale(28, _scale);
            int fBtnY = footY + (footH - fBtnH) / 2;
            int doneW = NativeMethods.Scale(62, _scale);
            int prevW = NativeMethods.Scale(82, _scale);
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
            int inPad = NativeMethods.Scale(13, _scale);
            int innerW = cardW - inPad * 2;
            int contentTop = tabY + tabH + NativeMethods.Scale(12, _scale);

            if (_activeTab == 0)
            {
                RebuildActiveEffortStops(false);
                int refSz = NativeMethods.Scale(22, _scale);
                _modelRefreshRect = new Rectangle(cardX + cardW - inPad - refSz, contentTop + NativeMethods.Scale(9, _scale), refSz, refSz);
                _globalModelBtnRect = new Rectangle(cardX + inPad, contentTop + NativeMethods.Scale(33, _scale), innerW, NativeMethods.Scale(30, _scale));

                int readoutY = _globalModelBtnRect.Bottom + NativeMethods.Scale(10, _scale);
                int readoutH = NativeMethods.Scale(30, _scale);
                _sliderReadoutRect = new Rectangle(cardX + inPad, readoutY, innerW, readoutH);
                int c1H;
                int rowH;
                if (_effortStops.Count >= 1)
                {
                    int trackY = readoutY + readoutH + NativeMethods.Scale(ReasoningSliderPainter.TrackGapDip, _scale);
                    int trackH = NativeMethods.Scale(ReasoningSliderPainter.TrackHeightDip, _scale);
                    _sliderTrackRect = new RectangleF(cardX + inPad, trackY, innerW, trackH);
                    _sliderHitRect = _effortStops.Count >= 2
                        ? new Rectangle(cardX + inPad, trackY - NativeMethods.Scale(3, _scale), innerW, trackH + NativeMethods.Scale(6, _scale))
                        : Rectangle.Empty;
                    c1H = NativeMethods.Scale(148, _scale);
                    rowH = NativeMethods.Scale(40, _scale);
                }
                else
                {
                    c1H = NativeMethods.Scale(114, _scale);
                    rowH = NativeMethods.Scale(41, _scale);
                }

                // Card 2: 5 rows balanced with bottom hint card
                int c2Y = contentTop + c1H + NativeMethods.Scale(10, _scale);
                LayoutSegmentedRight(cardX + cardW - inPad, c2Y, rowH, NativeMethods.Scale(156, _scale), _triggerRects);
                LayoutSegmentedRight(cardX + cardW - inPad, c2Y + rowH, rowH, NativeMethods.Scale(196, _scale), _targetRects);
                LayoutSegmentedRight(cardX + cardW - inPad, c2Y + rowH * 2, rowH, NativeMethods.Scale(156, _scale), _fontRects);

                int swW = NativeMethods.Scale(34, _scale);
                int swH = NativeMethods.Scale(18, _scale);
                _clipSwitchRect = new Rectangle(cardX + cardW - inPad - swW, c2Y + rowH * 3 + (rowH - swH) / 2, swW, swH);
                _fastSwitchRect = new Rectangle(cardX + cardW - inPad - swW, c2Y + rowH * 4 + (rowH - swH) / 2, swW, swH);
            }
            else if (_activeTab == 1)
            {
                RebuildActiveEffortStops(true);
                int subH = NativeMethods.Scale(28, _scale);
                int subPad = NativeMethods.Scale(2, _scale);
                int oneW = (cardW - subPad * 2) / 3;
                for (int i = 0; i < 3; i++)
                {
                    int rx = cardX + subPad + i * oneW;
                    int rw = (i == 2) ? (cardX + cardW - subPad - rx) : oneW;
                    _actionTabRects[i] = new Rectangle(rx, contentTop + subPad, rw, subH - subPad * 2);
                }

                int cardY = contentTop + subH + NativeMethods.Scale(8, _scale);
                int swW = NativeMethods.Scale(34, _scale);
                int swH = NativeMethods.Scale(18, _scale);
                int row1H = NativeMethods.Scale(36, _scale);
                _actionEnableSwitchRect = new Rectangle(cardX + cardW - inPad - swW, cardY + (row1H - swH) / 2, swW, swH);

                _actionModelBtnRect = new Rectangle(cardX + inPad, cardY + row1H + NativeMethods.Scale(26, _scale), innerW, NativeMethods.Scale(28, _scale));

                bool showSlider = _effortStops.Count > 0;
                int yCursor = _actionModelBtnRect.Bottom + NativeMethods.Scale(10, _scale);
                if (showSlider)
                {
                    int readoutH = NativeMethods.Scale(30, _scale);
                    _sliderReadoutRect = new Rectangle(cardX + inPad, yCursor, innerW, readoutH);
                    int trackY = yCursor + readoutH + NativeMethods.Scale(ReasoningSliderPainter.TrackGapDip, _scale);
                    int trackH = NativeMethods.Scale(ReasoningSliderPainter.TrackHeightDip, _scale);
                    _sliderTrackRect = new RectangleF(cardX + inPad, trackY, innerW, trackH);
                    _sliderHitRect = _effortStops.Count >= 2
                        ? new Rectangle(cardX + inPad, trackY - NativeMethods.Scale(3, _scale), innerW, trackH + NativeMethods.Scale(6, _scale))
                        : Rectangle.Empty;
                    yCursor = trackY + trackH + NativeMethods.Scale(8, _scale);
                }

                // 场景模板 header + inline CRUD action buttons + Model-style dropdown selector
                int tplHdrH = NativeMethods.Scale(20, _scale);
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
                    int delW = NativeMethods.Scale(confirmDel ? 58 : 36, _scale);
                    _tplDelBtnRect = new Rectangle(rightCursor - delW, yCursor, delW, tplHdrH);
                    rightCursor = _tplDelBtnRect.X - actBtnGap;

                    int editW = NativeMethods.Scale(36, _scale);
                    _tplEditBtnRect = new Rectangle(rightCursor - editW, yCursor, editW, tplHdrH);
                    rightCursor = _tplEditBtnRect.X - actBtnGap;
                }
                int addW = NativeMethods.Scale(36, _scale);
                _tplAddBtnRect = new Rectangle(rightCursor - addW, yCursor, addW, tplHdrH);

                yCursor += tplHdrH + NativeMethods.Scale(4, _scale);
                int tplBtnH = NativeMethods.Scale(28, _scale);
                _templateBtnRect = new Rectangle(cardX + inPad, yCursor, innerW, tplBtnH);
                yCursor = _templateBtnRect.Bottom + NativeMethods.Scale(_tplEditMode != 0 ? 6 : 9, _scale);

                if (_tplEditMode != 0)
                {
                    int edH = NativeMethods.Scale(28, _scale);
                    int commitW = NativeMethods.Scale(44, _scale);
                    int cancelW = NativeMethods.Scale(40, _scale);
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

                int btnH = NativeMethods.Scale(22, _scale);
                if (_tplEditMode == 0)
                {
                    int saveW = NativeMethods.Scale(66, _scale);
                    int resetW = NativeMethods.Scale(58, _scale);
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
                int tbPadX = NativeMethods.Scale(4, _scale);
                int tbPadY = NativeMethods.Scale(6, _scale);
                _promptBox.SetBounds(
                    _promptFrameRect.X + tbPadX,
                    _promptFrameRect.Y + tbPadY,
                    Math.Max(40, _promptFrameRect.Width - tbPadX * 2),
                    Math.Max(24, _promptFrameRect.Height - tbPadY * 2)
                );
            }
            else
            {
                int rowH = NativeMethods.Scale(40, _scale);
                LayoutSegmentedRight(cardX + cardW - inPad, contentTop, rowH, NativeMethods.Scale(186, _scale), _themeRects);
                LayoutSegmentedRight(cardX + cardW - inPad, contentTop + rowH, rowH, NativeMethods.Scale(198, _scale), _maxCharRects);

                int c2Y = contentTop + rowH * 2 + NativeMethods.Scale(12, _scale);
                int btnH = NativeMethods.Scale(22, _scale);
                int saveW = NativeMethods.Scale(46, _scale);
                int resetW = NativeMethods.Scale(58, _scale);
                int hdrY = c2Y + NativeMethods.Scale(10, _scale);
                _excludedSaveBtnRect = new Rectangle(cardX + cardW - inPad - saveW, hdrY, saveW, btnH);
                _excludedResetBtnRect = new Rectangle(_excludedSaveBtnRect.X - NativeMethods.Scale(6, _scale) - resetW, hdrY, resetW, btnH);

                _excludedFrameRect = new Rectangle(cardX + inPad, hdrY + btnH + NativeMethods.Scale(8, _scale), innerW, NativeMethods.Scale(126, _scale));
                int tbPadX = NativeMethods.Scale(5, _scale);
                int tbPadY = NativeMethods.Scale(6, _scale);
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
                int rowH = NativeMethods.Scale(27, _scale);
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
            int segH = NativeMethods.Scale(24, _scale);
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
                int rowH = NativeMethods.Scale(27, _scale);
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
                    int rowH = NativeMethods.Scale(27, _scale);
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
                    int rowH = NativeMethods.Scale(27, _scale);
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
                    FlashSaved("正在刷新模型...");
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
                        FlashSaved("至少保留一个启用功能");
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

        private void DrawCard(Graphics g, Rectangle rect)
        {
            using (var gp = PixelIcons.CreateRoundedRect(rect, 10f * _scale))
            using (var br = new SolidBrush(_palette.Dark ? Color.FromArgb(29, 29, 34) : Color.FromArgb(250, 250, 252)))
            using (var pen = new Pen(_palette.Border, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(pen, gp);
            }
        }

        private void DrawSegmented(Graphics g, Rectangle[] rects, string[] labels, int activeIdx, string tagPrefix, Font font)
        {
            if (rects.Length == 0) return;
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
                : (_palette.Dark ? Color.FromArgb(62, 62, 74) : Color.FromArgb(206, 208, 218));
            if (disabled) bg = Color.FromArgb(120, bg);
            using (var gp = PixelIcons.CreateRoundedRect(rect, rect.Height / 2f))
            using (var br = new SolidBrush(bg))
            {
                g.FillPath(br, gp);
            }
            int inset = NativeMethods.Scale(2, _scale);
            int thumbSz = rect.Height - inset * 2;
            int tx = checkedState ? (rect.Right - inset - thumbSz) : (rect.X + inset);
            Color thumbCol = checkedState ? _palette.ActivePillFg : Color.White;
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
                bg = hovered ? ThemePalette.Blend(_palette.ErrorFg, Color.Black, 0.12f) : _palette.ErrorFg;
                bd = bg;
                fg = Color.White;
            }
            else if (primary)
            {
                bg = hovered ? ThemePalette.Blend(_palette.ActivePillBg, _palette.Surface, 0.14f) : _palette.ActivePillBg;
                bd = _palette.ActivePillBg;
                fg = _palette.ActivePillFg;
            }
            else
            {
                bg = hovered ? _palette.HoverBg : _palette.Surface;
                bd = _palette.Border;
                fg = _palette.TextPrimary;
            }
            using (var gp = PixelIcons.CreateRoundedRect(rect, 6f * _scale))
            using (var br = new SolidBrush(bg))
            using (var pen = new Pen(bd, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(pen, gp);
            }
            DrawCentered(g, text, font, fg, rect, StringAlignment.Center);
        }

        private void DrawEffortSliderBlock(Graphics g, bool forAction, string modelSubtitle)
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
                modelSubtitle,
                _palette,
                _scale,
                press
            );
        }

        private void DrawModelButton(Graphics g, Rectangle rect, string text, bool hovered, bool open, Font font)
        {
            using (var gp = PixelIcons.CreateRoundedRect(rect, 7f * _scale))
            using (var bg = new SolidBrush(hovered ? _palette.HoverBg : _palette.Surface))
            using (var pen = new Pen(open ? _palette.PixelInk : _palette.Border, 1f))
            {
                g.FillPath(bg, gp);
                g.DrawPath(pen, gp);
            }
            var tRect = new RectangleF(rect.X + NativeMethods.Scale(10, _scale), rect.Y, rect.Width - NativeMethods.Scale(30, _scale), rect.Height);
            DrawCentered(g, text, font, _palette.TextPrimary, tRect, StringAlignment.Near);
            int cSz = NativeMethods.Scale(12, _scale);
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
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_palette.Surface);

            int pad = NativeMethods.Scale(16, _scale);
            int inPad = NativeMethods.Scale(13, _scale);
            int cardX = pad;
            int cardW = Width - pad * 2;
            int footH = NativeMethods.Scale(46, _scale);
            int footY = Height - footH;
            int contentTop = _headerRect.Height + NativeMethods.Scale(52, _scale);

            using (var tabFont = new Font(NativeMethods.UiFontName, 8.25f, FontStyle.Regular, GraphicsUnit.Point))
            using (var rowFont = new Font(NativeMethods.UiFontName, 8.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var labelFont = new Font(NativeMethods.UiFontName, 8.25f, FontStyle.Regular, GraphicsUnit.Point))
            using (var valueFont = new Font(NativeMethods.UiFontName, 8.25f, FontStyle.Bold, GraphicsUnit.Point))
            using (var subFont = new Font(NativeMethods.UiFontName, 7.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var sepPen = new Pen(_palette.Separator, 1f))
            {
                // Header: single minimal pixel brand icon on top-left + close icon on top-right
                int whaleSz = NativeMethods.Scale(20, _scale);
                PixelIcons.DrawWhale(g, new Rectangle(pad, (_headerRect.Height - whaleSz) / 2, whaleSz, whaleSz), _palette.PixelInk, _palette.PixelMid);

                if (_hoverTag == "close")
                {
                    using (var gp = PixelIcons.CreateRoundedRect(_closeBtnRect, 6f * _scale))
                    using (var br = new SolidBrush(_palette.HoverBg))
                    {
                        g.FillPath(br, gp);
                    }
                }
                int clsSz = NativeMethods.Scale(16, _scale);
                PixelIcons.DrawClose(g, new Rectangle(_closeBtnRect.X + (_closeBtnRect.Width - clsSz) / 2, _closeBtnRect.Y + (_closeBtnRect.Height - clsSz) / 2, clsSz, clsSz),
                    _hoverTag == "close" ? _palette.PixelInk : _palette.PixelMuted);
                g.DrawLine(sepPen, 0, _headerRect.Bottom, Width, _headerRect.Bottom);

                // Top 3 tabs
                DrawSegmented(g, _tabRects, new string[] { "基础", "功能", "排除" }, _activeTab, "tab:", tabFont);

                if (_activeTab == 0)
                {
                    // Card 1: Model + 图3 Reasoning Effort Slider (collapses neatly for 0-effort models)
                    int c1H = _effortStops.Count > 0 ? NativeMethods.Scale(148, _scale) : NativeMethods.Scale(114, _scale);
                    var c1 = new Rectangle(cardX, contentTop, cardW, c1H);
                    DrawCard(g, c1);

                    DrawCentered(g, "默认模型", labelFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, _modelRefreshRect.Y, NativeMethods.Scale(120, _scale), _modelRefreshRect.Height),
                        StringAlignment.Near);

                    if (_hoverTag == "refresh")
                    {
                        using (var gp = PixelIcons.CreateRoundedRect(_modelRefreshRect, 5f * _scale))
                        using (var br = new SolidBrush(_palette.HoverBg)) g.FillPath(br, gp);
                    }
                    int rfSz = NativeMethods.Scale(16, _scale);
                    PixelIcons.DrawRefresh(g, new Rectangle(_modelRefreshRect.X + (_modelRefreshRect.Width - rfSz) / 2, _modelRefreshRect.Y + (_modelRefreshRect.Height - rfSz) / 2, rfSz, rfSz),
                        _hoverTag == "refresh" ? _palette.PixelInk : _palette.PixelMuted);

                    string gDisplay;
                    string gSubName;
                    var gFound = ResolveGlobalCatalogModel();
                    if (string.IsNullOrEmpty(_config.Provider) || string.IsNullOrEmpty(_config.Model))
                    {
                        string defName = gFound != null ? gFound.Name : _catalog.ResolveDisplayName(_catalog.DefaultProvider, _catalog.DefaultModel);
                        gDisplay = !string.IsNullOrEmpty(defName) ? "跟随 DSH 默认 · " + defName : "跟随 DSH 默认模型";
                        gSubName = !string.IsNullOrEmpty(defName) ? defName : "DSH 默认模型";
                    }
                    else
                    {
                        gDisplay = gFound != null ? gFound.Name : _config.Model;
                        gSubName = gDisplay;
                    }
                    DrawModelButton(g, _globalModelBtnRect, gDisplay, _hoverTag == "gmodel", _dropdownOpen && _dropdownKind == 0, rowFont);
                    DrawEffortSliderBlock(g, false, gSubName);

                    // Card 2: Trigger, Target, Font, Switches
                    int c2Y = contentTop + c1H + NativeMethods.Scale(10, _scale);
                    int rowH = _effortStops.Count > 0 ? NativeMethods.Scale(40, _scale) : NativeMethods.Scale(41, _scale);
                    var c2 = new Rectangle(cardX, c2Y, cardW, rowH * 5);
                    DrawCard(g, c2);

                    string[] rowTitles = new string[] { "划词触发", "翻译目标", "结果字号", "剪贴板兼容回退", "极速精简响应" };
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
                        using (var hgp = PixelIcons.CreateRoundedRect(hRect, 9f * _scale))
                        using (var hpen = new Pen(_palette.Border, 1f) { DashStyle = DashStyle.Dash })
                        {
                            g.DrawPath(hpen, hgp);
                        }
                        int hLineH = NativeMethods.Scale(16, _scale);
                        int hStartY = hRect.Y + (hRect.Height - hLineH * 2) / 2;
                        DrawCentered(g, "快捷交互 · 划词弹出极简胶囊，点击「>」可临时切换模型与思考档位", subFont, _palette.TextSecondary,
                            new RectangleF(hRect.X + inPad, hStartY, hRect.Width - inPad * 2, hLineH), StringAlignment.Near);
                        DrawCentered(g, "即时销毁 · 未置顶结果窗点击外部或按 Esc 关闭并清零内存", subFont, _palette.TextMuted,
                            new RectangleF(hRect.X + inPad, hStartY + hLineH, hRect.Width - inPad * 2, hLineH), StringAlignment.Near);
                    }
                }
                else if (_activeTab == 1)
                {
                    int actIdx = Math.Max(0, Array.IndexOf(ActionOrder, _activeActionId));
                    DrawSegmented(g, _actionTabRects, ActionNames, actIdx, "act:", labelFont);

                    int cardY = contentTop + NativeMethods.Scale(36, _scale);
                    int cardBottom = footY - NativeMethods.Scale(10, _scale);
                    DrawCard(g, new Rectangle(cardX, cardY, cardW, cardBottom - cardY));

                    var entry = GetActionEntry(_activeActionId);
                    int row1H = NativeMethods.Scale(36, _scale);
                    DrawCentered(g, "在胶囊工具条显示", rowFont, _palette.TextPrimary,
                        new RectangleF(cardX + inPad, cardY, NativeMethods.Scale(180, _scale), row1H),
                        StringAlignment.Near);
                    bool lockDisable = entry.Enabled && CountEnabledActions() <= 1;
                    DrawToggleSwitch(g, _actionEnableSwitchRect, entry.Enabled, lockDisable);
                    g.DrawLine(sepPen, cardX + inPad, cardY + row1H, cardX + cardW - inPad, cardY + row1H);

                    DrawCentered(g, "单独指定模型", labelFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, cardY + row1H + NativeMethods.Scale(7, _scale), cardW - inPad * 2, NativeMethods.Scale(15, _scale)),
                        StringAlignment.Near);

                    string aDisplay = "使用全局默认模型";
                    string aSubName = aDisplay;
                    if (!string.IsNullOrEmpty(entry.Provider) && !string.IsNullOrEmpty(entry.Model))
                    {
                        var found = _catalog.FindModel(entry.Provider, entry.Model);
                        aDisplay = found != null ? found.Name : entry.Model;
                        aSubName = aDisplay;
                    }
                    DrawModelButton(g, _actionModelBtnRect, aDisplay, _hoverTag == "amodel", _dropdownOpen && _dropdownKind == 1, rowFont);

                    if (_effortStops.Count > 0)
                    {
                        DrawEffortSliderBlock(g, true, aSubName);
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
                        new RectangleF(_templateHeaderRect.X, _templateHeaderRect.Y, NativeMethods.Scale(58, _scale), _templateHeaderRect.Height),
                        StringAlignment.Near);

                    if (activeTpl == null && _tplEditMode == 0)
                    {
                        var badgeRect = new Rectangle(
                            _templateHeaderRect.X + NativeMethods.Scale(56, _scale),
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
                        using (var npen = new Pen(_tplNameBox.Focused ? _palette.PixelInk : _palette.Border, 1f))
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

                    int promptHdrY = _promptFrameRect.Y - NativeMethods.Scale(28, _scale);
                    int promptHdrH = NativeMethods.Scale(22, _scale);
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
                    using (var pen = new Pen(_promptBox.Focused ? _palette.PixelInk : _palette.Border, 1f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(pen, gp);
                    }
                }
                else
                {
                    int rowH = NativeMethods.Scale(40, _scale);
                    DrawCard(g, new Rectangle(cardX, contentTop, cardW, rowH * 2));
                    DrawCentered(g, "外观主题", rowFont, _palette.TextPrimary, new RectangleF(cardX + inPad, contentTop, NativeMethods.Scale(120, _scale), rowH), StringAlignment.Near);
                    g.DrawLine(sepPen, cardX + inPad, contentTop + rowH, cardX + cardW - inPad, contentTop + rowH);
                    DrawCentered(g, "最大划词字数", rowFont, _palette.TextPrimary, new RectangleF(cardX + inPad, contentTop + rowH, NativeMethods.Scale(120, _scale), rowH), StringAlignment.Near);

                    int thIdx = Math.Max(0, Array.IndexOf(ThemeIds, _config.DshThemeMode));
                    int mcIdx = Array.IndexOf(MaxCharChoices, _config.MaxChars);
                    if (mcIdx < 0) mcIdx = 2;
                    DrawSegmented(g, _themeRects, ThemeLabels, thIdx, "theme:", subFont);
                    DrawSegmented(g, _maxCharRects, new string[] { "2K", "4K", "8K", "16K" }, mcIdx, "maxc:", subFont);

                    int c2Y = contentTop + rowH * 2 + NativeMethods.Scale(12, _scale);
                    int c2H = NativeMethods.Scale(210, _scale);
                    DrawCard(g, new Rectangle(cardX, c2Y, cardW, c2H));
                    DrawCentered(g, "排除应用（黑名单进程名）", labelFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, _excludedSaveBtnRect.Y, NativeMethods.Scale(190, _scale), _excludedSaveBtnRect.Height),
                        StringAlignment.Near);
                    DrawSmallButton(g, _excludedResetBtnRect, "恢复默认", subFont, false, _hoverTag == "ereset");
                    DrawSmallButton(g, _excludedSaveBtnRect, "保存", subFont, true, _hoverTag == "esave");

                    using (var gp = PixelIcons.CreateRoundedRect(_excludedFrameRect, 7f * _scale))
                    using (var bg = new SolidBrush(_palette.SurfaceSubtle))
                    using (var pen = new Pen(_excludedBox.Focused ? _palette.PixelInk : _palette.Border, 1f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(pen, gp);
                    }
                    DrawCentered(g, "以逗号或换行分隔，如 mstsc.exe, vmware.exe（终端已自动禁用 Ctrl+C）", subFont, _palette.TextMuted,
                        new RectangleF(cardX + inPad, _excludedFrameRect.Bottom + NativeMethods.Scale(7, _scale), cardW - inPad * 2, NativeMethods.Scale(16, _scale)),
                        StringAlignment.Near);

                    // Privacy & lightweight info box (Y = 408..512, 104 DIP)
                    int pY = c2Y + c2H + NativeMethods.Scale(12, _scale);
                    int pH = footY - NativeMethods.Scale(10, _scale) - pY;
                    var pRect = new Rectangle(cardX, pY, cardW, Math.Max(NativeMethods.Scale(64, _scale), pH));
                    using (var gp = PixelIcons.CreateRoundedRect(pRect, 9f * _scale))
                    using (var dashPen = new Pen(_palette.Border, 1f) { DashStyle = DashStyle.Dash })
                    {
                        g.DrawPath(dashPen, gp);
                    }
                    int lineH = NativeMethods.Scale(18, _scale);
                    int startLy = pRect.Y + (pRect.Height - lineH * 3) / 2;
                    DrawCentered(g, "阅后即焚隐私保障 · 零会话 · 零历史 · 零日志", valueFont, _palette.TextSecondary,
                        new RectangleF(pRect.X + inPad, startLy, pRect.Width - inPad * 2, lineH), StringAlignment.Near);
                    DrawCentered(g, "划词与结果仅驻留窗口内存，关闭即清零；复制跳过 Win+V 历史", subFont, _palette.TextMuted,
                        new RectangleF(pRect.X + inPad, startLy + lineH, pRect.Width - inPad * 2, lineH), StringAlignment.Near);
                    DrawCentered(g, "无托盘 / 无任务栏图标 · 关闭设置窗自动回收内存", subFont, _palette.TextMuted,
                        new RectangleF(pRect.X + inPad, startLy + lineH * 2, pRect.Width - inPad * 2, lineH), StringAlignment.Near);
                }

                // Footer
                g.DrawLine(sepPen, 0, footY, Width, footY);
                string footMsg = _toastActive ? ("✓ " + _toastText) : "自动保存 · 同步至 DSH";
                DrawCentered(g, footMsg, subFont, _toastActive ? _palette.SuccessFg : _palette.TextMuted,
                    new RectangleF(pad, footY, _previewBtnRect.X - pad - NativeMethods.Scale(8, _scale), footH),
                    StringAlignment.Near);
                DrawSmallButton(g, _previewBtnRect, "预览弹窗", rowFont, false, _hoverTag == "preview");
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
                        int rowH = NativeMethods.Scale(27, _scale);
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
                                using (var rbr = new SolidBrush(hov ? _palette.HoverBg : _palette.SurfaceSubtle))
                                {
                                    g.FillPath(rbr, rgp);
                                }
                            }
                            int rightPad = NativeMethods.Scale(8, _scale) + (hasScroll ? (sbW + NativeMethods.Scale(3, _scale)) : 0);
                            int chkSz = NativeMethods.Scale(12, _scale);
                            if (sel)
                            {
                                PixelIcons.DrawCheck(g, new Rectangle(rr.Right - rightPad - chkSz + NativeMethods.Scale(2, _scale), rr.Y + (rr.Height - chkSz) / 2, chkSz, chkSz), _palette.PixelInk);
                                rightPad += chkSz + NativeMethods.Scale(4, _scale);
                            }
                            if (!string.IsNullOrEmpty(row.Badge))
                            {
                                int bw = NativeMethods.Scale(row.Badge.Length >= 4 ? 46 : 36, _scale);
                                DrawCentered(g, row.Badge, subFont, row.IsRestoreBuiltins ? _palette.AccentBlue : _palette.TextMuted,
                                    new RectangleF(rr.Right - rightPad - bw, rr.Y, bw, rr.Height), StringAlignment.Far);
                                rightPad += bw + NativeMethods.Scale(4, _scale);
                            }
                            Color rowFg = row.IsRestoreBuiltins
                                ? _palette.AccentBlue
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

    /// <summary>
    /// Minimalist ephemeral result window:
    /// - Beautified tight typography + silky fade-in & streaming text reveal motion
    /// - Bottom-left: dsh-lite black pixel-art DeepSeek whale
    /// - Bottom-right: exact 3 black pixel-art buttons (Copy, Refresh, Pin)
    /// - Unpinned: clicking outside or Esc closes and immediately wipes memory
    /// </summary>
    internal sealed class ResultWindowForm : Form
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
            if (e.Control && e.KeyCode == Keys.C)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (_rtb.SelectionLength > 0)
                {
                    string sel = _rtb.SelectedText;
                    if (!string.IsNullOrEmpty(sel) && ClipboardHelper.SetEphemeralText(sel))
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
            int minW = NativeMethods.Scale(260, _scale);
            int minH = NativeMethods.Scale(106, _scale);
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

            UpdateSizeLimitsForCurrentScreen();

            NativeMethods.ApplyWindowChrome(Handle, _palette);
            UpdateFooterButtonRects();
        }

        public void RefreshTheme(HelperConfig config)
        {
            if (_wiped) return;
            _config = config;
            ApplyScaleAndTheme();
            RenderTextSnapshot(_fullBuffer != null ? _fullBuffer.ToString(0, Math.Min(_revealedLength, _fullBuffer.Length)) : "", 0, true);
            _footerPanel.Invalidate();
            Invalidate();
        }

        private void PositionInitial(Point anchorScreenPt)
        {
            int initW = NativeMethods.Scale(380, _scale);
            int initH = NativeMethods.Scale(114, _scale);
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
            return !_wiped && Visible && IsHandleCreated && NativeMethods.WindowContainsScreenPoint(Handle, pt);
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
            if (_wiped || string.IsNullOrEmpty(text)) return;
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
            _isError = true;
            _errorMessage = string.IsNullOrWhiteSpace(message) ? "生成失败，请检查 DSH 模型配置" : message.Trim();
            RenderTextSnapshot(_errorMessage, 0, true);
            _footerPanel.Invalidate();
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

                int desiredTotalH = desiredContentH + Padding.Vertical + _contentHost.Padding.Vertical + _footerPanel.Height + NativeMethods.Scale(8, _scale);
                Point center = new Point(Left + Math.Max(1, Width) / 2, Top + Math.Max(1, Height) / 2);
                var area = Screen.FromPoint(center).WorkingArea;

                int minH = NativeMethods.Scale(110, _scale);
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
            int minH = NativeMethods.Scale(110, _scale);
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
            string copyText = _hasTextDelta && _fullBuffer != null ? _fullBuffer.ToString().Trim() : "";
            if (!string.IsNullOrEmpty(copyText))
            {
                if (ClipboardHelper.SetEphemeralText(copyText))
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
                    string tip = idx == 0 ? (_copiedFeedback ? "已复制" : "复制") : (idx == 1 ? "刷新" : (_isPinned ? "取消固定" : "固定"));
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
                _onRefreshRequested(this);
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
            _isStreaming = false;
            _isPinned = pinned;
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

    internal sealed class DshSelectAppContext : ApplicationContext
    {
        private readonly int _parentPid;
        private readonly HelperConfig _config = new HelperConfig();
        private readonly ModelCatalogCache _catalog = new ModelCatalogCache();
        private readonly Form _marshalHost;
        private readonly SelectionToolbarForm _toolbar;
        private SettingsWindowForm _settingsWindow;
        private readonly List<ResultWindowForm> _resultWindows = new List<ResultWindowForm>();
        private readonly Dictionary<string, ResultWindowForm> _windowsByRequest = new Dictionary<string, ResultWindowForm>();
        private readonly object _stdoutLock = new object();
        private readonly StreamWriter _stdoutWriter;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        private NativeMethods.LowLevelMouseProc _mouseProc;
        private NativeMethods.LowLevelKeyboardProc _keyProc;
        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _keyHook = IntPtr.Zero;
        private Process _parentProcess;

        private bool _isShuttingDown;
        private int _ownPid;
        private bool _dirtySinceTrim = true;

        private int _selectionGen;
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
                { "pid", _ownPid }
            });
            TrimIfIdle();
        }

        private void TrimIfIdle()
        {
            if (!_dirtySinceTrim || _isShuttingDown) return;
            bool settingsOpen = _settingsWindow != null && !_settingsWindow.IsClosed && _settingsWindow.Visible;
            if (_resultWindows.Count == 0 && !_toolbar.Visible && !settingsOpen)
            {
                _dirtySinceTrim = false;
                NativeMethods.TrimWorkingSet();
            }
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
            if (_isShuttingDown || !_config.FastMode) return;
            var payload = new Dictionary<string, object> { { "type", "warm" } };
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

        private void HandleUpdateSettingsFromNative(Dictionary<string, object> patch)
        {
            if (_isShuttingDown || patch == null) return;
            SendJson(new Dictionary<string, object>
            {
                { "type", "updateSettings" },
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
                _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, hMod, 0);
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

                    RunOnUi(() => HandleMouseEventOnUi(msg, pt, wheelDelta, tick));
                }
            }
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void HandleMouseEventOnUi(int msg, NativeMethods.POINT pt, short wheelDelta, long tick)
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
                _downFgHwnd = NativeMethods.GetForegroundWindow();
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

                if (!_config.Enabled || _config.Actions.Count == 0) return;

                long elapsed = unchecked(tick - _downTick);
                int dx = pt.X - _downPt.X;
                int dy = pt.Y - _downPt.Y;
                int distSq = dx * dx + dy * dy;
                bool shiftHeld = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);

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

                    long sinceLast = unchecked(tick - _lastClickUpTick);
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
                    if (anyVisible)
                    {
                        // Zero-box raw read of KBDLLHOOKSTRUCT.vkCode at offset 0
                        int vk = Marshal.ReadInt32(lParam, 0);
                        if (vk == NativeMethods.VK_ESCAPE)
                        {
                            RunOnUi(HandleEscapeOnUi);
                        }
                        else if (toolbarVis &&
                                 vk != NativeMethods.VK_CONTROL && vk != NativeMethods.VK_SHIFT &&
                                 vk != NativeMethods.VK_MENU && vk != NativeMethods.VK_LWIN && vk != NativeMethods.VK_RWIN &&
                                 vk != 0xA0 && vk != 0xA1 && vk != 0xA2 && vk != 0xA3 && vk != 0xA4 && vk != 0xA5)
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

        private bool IsTriggerModifierSatisfied()
        {
            bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
            bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
            bool win = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);
            if (win) return false;

            if (_config.TriggerMode == "ctrl") return ctrl && !alt;
            if (_config.TriggerMode == "alt") return alt && !ctrl;
            return !ctrl && !alt;
        }

        private void ScheduleCapture(
            int gen,
            NativeMethods.POINT downPt,
            NativeMethods.POINT upPt,
            IntPtr downFgHwnd,
            NativeMethods.RECT downFgRect,
            bool isDrag,
            bool preferAbove,
            int delayMs)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Thread.Sleep(delayMs);
                    if (_isShuttingDown || Volatile.Read(ref _selectionGen) != gen) return;
                    if (!IsTriggerModifierSatisfied()) return;

                    IntPtr fg = NativeMethods.GetForegroundWindow();
                    if (fg == IntPtr.Zero) return;

                    uint fgPid;
                    NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
                    if ((int)fgPid == _ownPid) return;

                    if (isDrag && downFgHwnd != IntPtr.Zero)
                    {
                        if (fg != downFgHwnd) return;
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
                    if (SelectionCapturer.IsIgnoredWindow(fg, _config, out isTerminal, out isExplorer))
                    {
                        return;
                    }

                    string captured = SelectionCapturer.Capture(_config, isTerminal, isExplorer);
                    if (string.IsNullOrEmpty(captured)) return;
                    if (_isShuttingDown || Volatile.Read(ref _selectionGen) != gen) return;

                    var anchor = new Point(upPt.X, upPt.Y);
                    RunOnUi(() =>
                    {
                        if (_isShuttingDown || Volatile.Read(ref _selectionGen) != gen) return;
                        _dirtySinceTrim = true;
                        _toolbar.ShowForSelection(captured, anchor, preferAbove);
                    });
                }
                catch { }
            });
        }

        private void HandleActionSelected(string actionId, string selectedText, Point anchor, RunModelOverride runOverride)
        {
            if (_isShuttingDown || string.IsNullOrEmpty(selectedText)) return;
            _dirtySinceTrim = true;

            foreach (var existing in new List<ResultWindowForm>(_resultWindows))
            {
                if (!existing.IsWiped && !existing.IsPinned)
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

            // Dispatch request to Node host FIRST so upstream LLM call starts in parallel while WinForms creates the popup HWND
            var payload = new Dictionary<string, object>
            {
                { "type", "run" },
                { "requestId", reqId },
                { "action", actionId },
                { "text", selectedText }
            };
            if (runOverride != null)
            {
                payload["override"] = runOverride.ToPayload();
            }
            SendJson(payload);

            var win = new ResultWindowForm(
                _config,
                actionId,
                selectedText,
                reqId,
                runOverride,
                adjusted,
                HandleRefreshRequested,
                HandleWindowClosedAndWiped
            );

            _resultWindows.Add(win);
            _windowsByRequest[reqId] = win;
            win.ShowWindow();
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

            var payload = new Dictionary<string, object>
            {
                { "type", "run" },
                { "requestId", newReqId },
                { "action", win.ActionId },
                { "text", win.SourceText }
            };
            if (win.RunOverride != null)
            {
                payload["override"] = win.RunOverride.ToPayload();
            }
            SendJson(payload);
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
                                var msg = _json.Deserialize<Dictionary<string, object>>(line);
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
                _dirtySinceTrim = true;
                _config.ApplyFromDictionary(msg);
                if (!_config.Enabled)
                {
                    _toolbar.HideAndWipe();
                    TrimIfIdle();
                }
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
                HandleActionSelected(string.IsNullOrWhiteSpace(act) ? "translate" : act, txt, centerAnchor, null);
                return;
            }

            object reqObj;
            string reqId = msg.TryGetValue("requestId", out reqObj) ? (reqObj as string) : null;
            if (string.IsNullOrEmpty(reqId)) return;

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
                win.MarkDone();
            }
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
                using (var tb = new SelectionToolbarForm(cfg, sampleCatalog, (a, b, c, d) => { }, () => { }, (a, b, c) => { }, () => { }, o => { }))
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
                        ? "## 核心概念\n**阅后即焚（Ephemeral）**指内容仅在当前窗口内存中短暂存在，关闭后即刻清空。\n- 零磁盘写入：不生成任何 `session` 或日志\n- 极速响应：直接经匿名管道流式渲染\n- 随时固定：点击右下角图钉即可置顶参考"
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
                    return;
                }
                try
                {
                    var ctx = new DshSelectAppContext(parentPid);
                    Application.Run(ctx);
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }
    }
}
