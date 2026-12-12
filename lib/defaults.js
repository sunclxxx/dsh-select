import fs from "node:fs";
import { randomUUID } from "node:crypto";
import os from "node:os";
import path from "node:path";
import { workflowSettings } from "./workflows.js";
import {
  ACTION_IDS,
  DEFAULT_PROMPTS,
  LEGACY_DEFAULT_PROMPTS,
  TRANSLATE_TARGETS,
  findPromptTemplate,
  getEffectiveTemplates,
  getTemplatesForAction,
  inferTemplateId,
  isDefaultEffortEntry,
  normalizePromptLineEndings
} from "./prompts.js";

export const PLUGIN_ID = "dsh-select";
export const PLUGIN_NAME = "dsh-select";
export const API_PREFIX = "/dsh-select/api";

export const DEFAULT_EXCLUDED_APPS = Object.freeze([
  "mstsc.exe",
  "vmware.exe",
  "VirtualBoxVM.exe",
  "SnippingTool.exe",
  "ScreenClippingHost.exe"
]);

export function createDefaultActions() {
  return {
    translate: {
      enabled: true,
      provider: "",
      model: "",
      reasoningEffort: "",
      templateId: "general",
      prompt: DEFAULT_PROMPTS.translate,
      customTemplates: [],
      hiddenTemplates: []
    },
    explain: {
      enabled: true,
      provider: "",
      model: "",
      reasoningEffort: "",
      templateId: "general",
      prompt: DEFAULT_PROMPTS.explain,
      customTemplates: [],
      hiddenTemplates: []
    },
    optimize: {
      enabled: true,
      provider: "",
      model: "",
      reasoningEffort: "",
      templateId: "general",
      prompt: DEFAULT_PROMPTS.optimize,
      customTemplates: [],
      hiddenTemplates: []
    }
  };
}

export const DEFAULT_SETTINGS = Object.freeze({
  ...workflowSettings(),
  enabled: true,
  // "auto" (drag / double-click), "ctrl" (hold Ctrl), "alt" (hold Alt)
  triggerMode: "auto",
  // Follows DSH General Appearance automatically ("system" | "dark" | "light")
  dshThemeMode: "system",
  // Empty provider+model means "follow DSH default model"
  provider: "",
  model: "",
  // Concrete effort id; empty auto-resolves to the model's fastest supported tier
  reasoningEffort: "",
  translateTarget: "auto",
  fontSize: 13,
  minChars: 1,
  maxChars: 8000,
  clipboardFallback: true,
  fastMode: true,
  excludedApps: [...DEFAULT_EXCLUDED_APPS],
  actions: createDefaultActions()
});

export function getDshHomeDir() {
  return process.env.DSH_HOME && process.env.DSH_HOME.trim()
    ? path.resolve(process.env.DSH_HOME.trim())
    : path.join(os.homedir(), ".dsh");
}

export function getRuntimeDir() {
  return path.join(getDshHomeDir(), "dsh-select");
}

export function getSettingsFilePath() {
  return path.join(getRuntimeDir(), "settings.json");
}

function cleanShortId(value, maxLen = 160) {
  if (typeof value !== "string") return "";
  return value.replace(/[\r\n\0]+/g, "").trim().slice(0, maxLen).trim();
}

function sanitizeExcludedApps(value, fallback) {
  let list = null;
  if (Array.isArray(value)) {
    list = value;
  } else if (typeof value === "string") {
    list = value.split(/[,;\r\n]+/);
  }
  if (!list) return [...fallback];

  const seen = new Set();
  const out = [];
  for (const item of list) {
    if (typeof item !== "string") continue;
    const cleaned = item.replace(/[\r\n\0/\\]+/g, "").trim().slice(0, 80).trim();
    if (!cleaned) continue;
    const key = cleaned.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    out.push(cleaned);
    if (out.length >= 64) break;
  }
  return out;
}

function cleanEffortId(value) {
  const cleaned = cleanShortId(value, 64);
  return isDefaultEffortEntry(cleaned) ? "" : cleaned;
}

function normalizeActionPrompt(value, actionId) {
  if (typeof value !== "string") return DEFAULT_PROMPTS[actionId];
  const trimmed = normalizePromptLineEndings(value).slice(0, 4000).trim();
  const legacy = LEGACY_DEFAULT_PROMPTS[actionId]
    ? normalizePromptLineEndings(LEGACY_DEFAULT_PROMPTS[actionId])
    : "";
  if (!trimmed || (legacy && trimmed === legacy)) {
    return DEFAULT_PROMPTS[actionId];
  }
  return trimmed;
}

function cleanTemplateId(value) {
  if (typeof value !== "string") return "";
  const cleaned = value
    .replace(/[\r\n\0]+/g, "")
    .trim()
    .replace(/[^a-zA-Z0-9_-]+/g, "_")
    .replace(/^_+|_+$/g, "")
    .slice(0, 64);
  if (!cleaned || cleaned.toLowerCase() === "custom") return "";
  return cleaned;
}

function sanitizeCustomTemplates(input, actionId, fallback = []) {
  if (!Array.isArray(input)) {
    return Array.isArray(fallback) ? fallback.map((x) => ({ ...x })) : [];
  }
  const builtins = getTemplatesForAction(actionId);
  const builtinMap = new Map(builtins.map((b) => [b.id, b]));
  const order = [];
  const byId = new Map();

  for (const item of input) {
    if (!item || typeof item !== "object") continue;
    const id = cleanTemplateId(item.id);
    const label = cleanShortId(item.label || item.labelZh || item.name || "", 40);
    const desc = cleanShortId(item.desc || item.descZh || "", 120);
    const prompt = normalizePromptLineEndings(item.prompt).slice(0, 4000).trim();
    if (!id || !label || !prompt) continue;

    // Drop redundant no-op override that matches the factory built-in verbatim
    const builtin = builtinMap.get(id);
    if (
      builtin &&
      (label === builtin.labelZh || label === builtin.labelEn) &&
      prompt === normalizePromptLineEndings(builtin.prompt) &&
      (!desc || desc === builtin.descZh || desc === builtin.descEn)
    ) {
      byId.delete(id);
      continue;
    }

    if (!byId.has(id)) {
      if (order.length >= 32) continue;
      order.push(id);
    }
    byId.set(id, {
      id,
      label,
      ...(desc ? { desc } : {}),
      prompt
    });
  }

  return order.filter((id) => byId.has(id)).map((id) => byId.get(id));
}

function sanitizeHiddenTemplates(input, actionId, customTemplates, fallback = []) {
  const srcList = Array.isArray(input) ? input : (Array.isArray(fallback) ? fallback : []);
  const builtins = getTemplatesForAction(actionId);
  const builtinIds = new Set(builtins.map((b) => b.id));
  const overrideIds = new Set(
    (Array.isArray(customTemplates) ? customTemplates : [])
      .filter((c) => builtinIds.has(c.id))
      .map((c) => c.id)
  );
  const hasExtraCustom = (Array.isArray(customTemplates) ? customTemplates : []).some(
    (c) => !builtinIds.has(c.id)
  );

  const seen = new Set();
  const out = [];
  for (const raw of srcList) {
    if (typeof raw !== "string") continue;
    const id = raw.trim();
    if (!builtinIds.has(id) || overrideIds.has(id) || seen.has(id)) continue;
    seen.add(id);
    out.push(id);
  }

  // Never allow hiding every built-in when there are zero custom templates
  if (!hasExtraCustom && out.length >= builtins.length && builtins.length > 0) {
    const keepId = builtinIds.has("general") ? "general" : builtins[0].id;
    return out.filter((id) => id !== keepId);
  }
  return out;
}

function sanitizeActionEntry(input, baseEntry, actionId) {
  const src = input && typeof input === "object" ? input : {};
  const baseCustomTemplates = sanitizeCustomTemplates(baseEntry?.customTemplates, actionId, []);
  const baseHiddenTemplates = sanitizeHiddenTemplates(baseEntry?.hiddenTemplates, actionId, baseCustomTemplates, []);

  const customTemplates = src.customTemplates !== undefined
    ? sanitizeCustomTemplates(src.customTemplates, actionId, baseCustomTemplates)
    : baseCustomTemplates;
  const hiddenTemplates = src.hiddenTemplates !== undefined || src.customTemplates !== undefined
    ? sanitizeHiddenTemplates(
        src.hiddenTemplates !== undefined ? src.hiddenTemplates : baseHiddenTemplates,
        actionId,
        customTemplates,
        baseHiddenTemplates
      )
    : baseHiddenTemplates;

  const effectiveList = getEffectiveTemplates(actionId, customTemplates, hiddenTemplates);
  const fallbackTpl = effectiveList.find((t) => t.id === "general") || effectiveList[0] || {
    id: "general",
    prompt: DEFAULT_PROMPTS[actionId]
  };

  const basePrompt = normalizeActionPrompt(baseEntry?.prompt, actionId);
  const baseTplIdRaw = typeof baseEntry?.templateId === "string" ? baseEntry.templateId.trim() : "";
  const baseMatchedTpl = baseTplIdRaw
    ? findPromptTemplate(actionId, baseTplIdRaw, customTemplates, hiddenTemplates)
    : null;
  const baseTemplateId =
    baseMatchedTpl && normalizePromptLineEndings(baseMatchedTpl.prompt) === basePrompt
      ? baseMatchedTpl.id
      : inferTemplateId(actionId, basePrompt, customTemplates, hiddenTemplates);

  const merged = {
    enabled: typeof baseEntry?.enabled === "boolean" ? baseEntry.enabled : true,
    provider: cleanShortId(baseEntry?.provider || ""),
    model: cleanShortId(baseEntry?.model || ""),
    reasoningEffort: cleanEffortId(baseEntry?.reasoningEffort || ""),
    templateId: baseTemplateId,
    prompt: basePrompt,
    customTemplates,
    hiddenTemplates
  };

  if (typeof src.enabled === "boolean") {
    merged.enabled = src.enabled;
  }
  if (typeof src.provider === "string") {
    merged.provider = cleanShortId(src.provider);
  }
  if (typeof src.model === "string") {
    merged.model = cleanShortId(src.model);
  }
  if (!merged.provider || !merged.model) {
    // Keep route paired: either both provider and model are set, or neither; never persist orphaned reasoningEffort
    merged.provider = "";
    merged.model = "";
    merged.reasoningEffort = "";
  } else if (typeof src.reasoningEffort === "string") {
    merged.reasoningEffort = cleanEffortId(src.reasoningEffort);
  }

  const hasPrompt = typeof src.prompt === "string";
  const rawTplId = typeof src.templateId === "string" ? src.templateId.trim() : "";
  const matchedTpl = rawTplId
    ? findPromptTemplate(actionId, rawTplId, customTemplates, hiddenTemplates)
    : null;
  const legacyNormalized = LEGACY_DEFAULT_PROMPTS[actionId]
    ? normalizePromptLineEndings(LEGACY_DEFAULT_PROMPTS[actionId])
    : "";

  if (hasPrompt) {
    const trimmed = normalizePromptLineEndings(src.prompt).slice(0, 4000).trim();
    if (!trimmed) {
      if (matchedTpl) {
        merged.templateId = matchedTpl.id;
        merged.prompt = matchedTpl.prompt;
      } else {
        merged.templateId = fallbackTpl.id;
        merged.prompt = fallbackTpl.prompt;
      }
    } else if (legacyNormalized && trimmed === legacyNormalized) {
      merged.templateId = fallbackTpl.id;
      merged.prompt = DEFAULT_PROMPTS[actionId];
    } else {
      merged.prompt = trimmed;
      if (matchedTpl && normalizePromptLineEndings(matchedTpl.prompt) === trimmed) {
        merged.templateId = matchedTpl.id;
      } else {
        merged.templateId = inferTemplateId(actionId, trimmed, customTemplates, hiddenTemplates);
      }
    }
  } else {
    if (matchedTpl) {
      merged.templateId = matchedTpl.id;
      merged.prompt = matchedTpl.prompt;
    } else if (rawTplId === "custom") {
      merged.templateId = "custom";
      merged.prompt = normalizeActionPrompt(merged.prompt, actionId);
    } else {
      merged.prompt = normalizeActionPrompt(merged.prompt, actionId);
      const stillValid = findPromptTemplate(actionId, merged.templateId, customTemplates, hiddenTemplates);
      if (stillValid && normalizePromptLineEndings(stillValid.prompt) === merged.prompt) {
        merged.templateId = stillValid.id;
      } else {
        merged.templateId = inferTemplateId(actionId, merged.prompt, customTemplates, hiddenTemplates);
      }
    }
  }

  return merged;
}

export function sanitizeSettings(input, base = DEFAULT_SETTINGS) {
  const src = input && typeof input === "object" ? input : {};
  const baseActions = base?.actions || createDefaultActions();
  const merged = {
    ...workflowSettings(src, base),
    enabled: typeof base?.enabled === "boolean" ? base.enabled : DEFAULT_SETTINGS.enabled,
    triggerMode: base?.triggerMode || DEFAULT_SETTINGS.triggerMode,
    dshThemeMode: base?.dshThemeMode || DEFAULT_SETTINGS.dshThemeMode,
    provider: cleanShortId(base?.provider || ""),
    model: cleanShortId(base?.model || ""),
    reasoningEffort: cleanEffortId(base?.reasoningEffort || ""),
    translateTarget: base?.translateTarget || DEFAULT_SETTINGS.translateTarget,
    fontSize: Number.isFinite(base?.fontSize) ? base.fontSize : DEFAULT_SETTINGS.fontSize,
    minChars: Number.isFinite(base?.minChars) ? base.minChars : DEFAULT_SETTINGS.minChars,
    maxChars: Number.isFinite(base?.maxChars) ? base.maxChars : DEFAULT_SETTINGS.maxChars,
    clipboardFallback:
      typeof base?.clipboardFallback === "boolean"
        ? base.clipboardFallback
        : DEFAULT_SETTINGS.clipboardFallback,
    fastMode:
      typeof base?.fastMode === "boolean"
        ? base.fastMode
        : DEFAULT_SETTINGS.fastMode,
    excludedApps: Array.isArray(base?.excludedApps)
      ? [...base.excludedApps]
      : [...DEFAULT_EXCLUDED_APPS],
    actions: {}
  };

  if (typeof src.enabled === "boolean") merged.enabled = src.enabled;
  if (src.triggerMode === "auto" || src.triggerMode === "ctrl" || src.triggerMode === "alt") {
    merged.triggerMode = src.triggerMode;
  }
  if (src.dshThemeMode === "system" || src.dshThemeMode === "dark" || src.dshThemeMode === "light") {
    merged.dshThemeMode = src.dshThemeMode;
  }
  if (typeof src.provider === "string") merged.provider = cleanShortId(src.provider);
  if (typeof src.model === "string") merged.model = cleanShortId(src.model);
  if (typeof src.provider === "string" || typeof src.model === "string") {
    if (!merged.provider || !merged.model) {
      merged.provider = "";
      merged.model = "";
      merged.reasoningEffort = "";
    }
  }
  if (typeof src.reasoningEffort === "string") {
    merged.reasoningEffort = cleanEffortId(src.reasoningEffort);
  }
  if (typeof src.translateTarget === "string" && Object.hasOwn(TRANSLATE_TARGETS, src.translateTarget)) {
    merged.translateTarget = src.translateTarget;
  }
  if (src.fontSize !== undefined) {
    const fsVal = Number(src.fontSize);
    if (Number.isFinite(fsVal) && fsVal >= 11 && fsVal <= 18) {
      merged.fontSize = Math.round(fsVal);
    }
  }
  if (src.minChars !== undefined) {
    const minVal = Number(src.minChars);
    if (Number.isFinite(minVal) && minVal >= 1 && minVal <= 50) {
      merged.minChars = Math.round(minVal);
    }
  }
  if (src.maxChars !== undefined) {
    const maxVal = Number(src.maxChars);
    if (Number.isFinite(maxVal) && maxVal >= 200 && maxVal <= 32000) {
      merged.maxChars = Math.round(maxVal);
    }
  }
  if (typeof src.clipboardFallback === "boolean") {
    merged.clipboardFallback = src.clipboardFallback;
  }
  if (typeof src.fastMode === "boolean") {
    merged.fastMode = src.fastMode;
  }
  if (src.excludedApps !== undefined) {
    merged.excludedApps = sanitizeExcludedApps(src.excludedApps, merged.excludedApps);
  }

  const srcActions = src.actions && typeof src.actions === "object" ? src.actions : {};
  for (const id of ACTION_IDS) {
    merged.actions[id] = sanitizeActionEntry(srcActions[id], baseActions[id], id);
  }

  // Ensure at least one action remains enabled so the toolbar is never empty
  if (!ACTION_IDS.some((id) => merged.actions[id].enabled)) {
    merged.actions.translate.enabled = true;
  }

  return merged;
}

export function loadSettings() {
  const filePath = getSettingsFilePath();
  try {
    if (fs.existsSync(filePath)) {
      const raw = JSON.parse(fs.readFileSync(filePath, "utf8"));
      return sanitizeSettings(raw);
    }
  } catch {
    // Fall back to defaults on corrupted file
  }
  return sanitizeSettings({});
}

export function saveSettings(nextInput, current = loadSettings()) {
  const next = sanitizeSettings(nextInput, current);
  const dir = getRuntimeDir();
  const filePath = getSettingsFilePath();
  const tmpPath = `${filePath}.${randomUUID()}.tmp`;
  try {
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(tmpPath, JSON.stringify(next, null, 2) + "\n", { encoding: "utf8", flag: "wx" });
    fs.renameSync(tmpPath, filePath);
    return next;
  } catch (error) {
    if (error.code !== "EEXIST") {
      try { fs.unlinkSync(tmpPath); } catch { /* Preserve the original failure. */ }
    }
    throw new Error("设置保存失败，请检查配置目录的写入权限和可用空间。", { cause: error });
  }
}
