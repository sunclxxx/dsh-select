using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace DshSelect
{
    internal sealed class ActionDescriptor
    {
        public string Id;
        public string Label;
        public string Icon;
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
        public string Speed = "inherit";
        public string SpeedName
        {
            get
            {
                return Speed == "fast" ? "极速" : Speed == "model" ? "模型默认" :
                    Speed == "deep" ? "深入" : Speed == "balanced" ? "均衡" : "";
            }
        }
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

    internal sealed partial class HelperConfig
    {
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
        public Dictionary<string, List<PromptTemplateEntry>> PromptTemplates = new Dictionary<string, List<PromptTemplateEntry>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> LegacyDefaultPrompts = new Dictionary<string, string>(StringComparer.Ordinal);

        public HelperConfig()
        {
            using (var stream = typeof(HelperConfig).Assembly.GetManifestResourceStream("DshSelect.Templates"))
            using (var reader = new StreamReader(stream))
            {
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                ApplyFromDictionary(data);
                foreach (var entry in (Dictionary<string, object>)data["legacyDefaultPrompts"])
                    LegacyDefaultPrompts[entry.Key] = (string)entry.Value;
            }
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
            ReadWorkflowSettings(dict);
            object v;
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
                            Speed = Field(em, "speed"),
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
                            nextActions.Add(new ActionDescriptor { Id = id.Trim(), Label = label.Trim(), Icon = Field(map, "icon") });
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
            if (lid == "auto" || lid == "automatic" || lid == "自动" || lname == "auto" || lname == "automatic" || lname == "自动") return true;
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
            if (lower == "max") return "Max";
            return string.IsNullOrWhiteSpace(fallbackName) ? (id ?? "") : fallbackName;
        }
    }
}
