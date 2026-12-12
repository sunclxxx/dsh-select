/**
 * Default system prompts and request builders for dsh-select's ephemeral actions.
 * Strictly stateless: no selected text or generated content is ever logged or stored.
 */

import fs from "node:fs";

export const TRANSLATE_TARGETS = Object.freeze({
  auto: {
    id: "auto",
    labelZh: "智能中英互译（中文→英文，其他→中文）",
    labelEn: "Auto (Chinese ↔ English, others → Chinese)",
    shortZh: "中英互译",
    instruction: "中文译为自然英文；英文或其他语言译为自然简体中文。"
  },
  zh: {
    id: "zh",
    labelZh: "始终翻译为简体中文",
    labelEn: "Always Simplified Chinese",
    shortZh: "中文",
    instruction: "译为自然地道的简体中文。"
  },
  en: {
    id: "en",
    labelZh: "始终翻译为英文",
    labelEn: "Always English",
    shortZh: "英文",
    instruction: "Translate into natural, idiomatic English."
  },
  ja: {
    id: "ja",
    labelZh: "始终翻译为日文",
    labelEn: "Always Japanese",
    shortZh: "日文",
    instruction: "自然で正確な日本語に翻訳してください。"
  }
});

// The native compiler embeds the same resource for standalone previews.
const templates = JSON.parse(fs.readFileSync(new URL("./templates.json", import.meta.url), "utf8"));
export const LEGACY_DEFAULT_PROMPTS = Object.freeze(templates.legacyDefaultPrompts);
export const PROMPT_TEMPLATES = Object.freeze(templates.promptTemplates);
for (const group of Object.values(PROMPT_TEMPLATES)) {
  group.forEach(Object.freeze);
  Object.freeze(group);
}

export const DEFAULT_PROMPTS = Object.freeze({
  translate: PROMPT_TEMPLATES.translate[0].prompt,
  explain: PROMPT_TEMPLATES.explain[0].prompt,
  optimize: PROMPT_TEMPLATES.optimize[0].prompt
});

export function normalizePromptLineEndings(text) {
  if (typeof text !== "string") return "";
  return text.replace(/\r\n/g, "\n").replace(/\r/g, "\n").trim();
}

export function getTemplatesForAction(actionId) {
  return PROMPT_TEMPLATES[actionId] || [];
}

/**
 * Merge built-in templates with user custom templates (which may also override a built-in by matching id)
 * and user-hidden built-in ids. Guarantees at least 1 template when the action exists.
 */
export function getEffectiveTemplates(actionId, customTemplates = [], hiddenTemplates = []) {
  const builtins = getTemplatesForAction(actionId);
  if (builtins.length === 0) return [];
  const customList = Array.isArray(customTemplates) ? customTemplates : [];
  const overrideMap = new Map();
  const extraCustom = [];
  const builtinIds = new Set(builtins.map((b) => b.id));

  for (const ct of customList) {
    if (!ct || typeof ct !== "object") continue;
    const id = typeof ct.id === "string" ? ct.id.trim() : "";
    const label = typeof ct.label === "string" ? ct.label.trim() : "";
    const prompt = normalizePromptLineEndings(ct.prompt);
    const desc = typeof ct.desc === "string" ? ct.desc.trim() : "";
    if (!id || id === "custom" || !label || !prompt) continue;
    if (builtinIds.has(id)) {
      overrideMap.set(id, { id, label, desc, prompt });
    } else {
      extraCustom.push({
        id,
        labelZh: label,
        labelEn: label,
        descZh: desc || "自定义场景模板",
        descEn: desc || "Custom scenario template",
        prompt,
        isBuiltin: false,
        isModified: false,
        isCustom: true
      });
    }
  }

  const hiddenSet = new Set(
    (Array.isArray(hiddenTemplates) ? hiddenTemplates : [])
      .filter((x) => typeof x === "string")
      .map((x) => x.trim())
      .filter((id) => builtinIds.has(id) && !overrideMap.has(id))
  );

  const visibleBuiltins = [];
  for (const b of builtins) {
    if (hiddenSet.has(b.id)) continue;
    const ov = overrideMap.get(b.id);
    if (ov) {
      visibleBuiltins.push({
        id: b.id,
        labelZh: ov.label,
        labelEn: ov.label,
        descZh: ov.desc || b.descZh,
        descEn: ov.desc || b.descEn,
        prompt: ov.prompt,
        isBuiltin: true,
        isModified: true,
        isCustom: false
      });
    } else {
      visibleBuiltins.push({
        ...b,
        isBuiltin: true,
        isModified: false,
        isCustom: false
      });
    }
  }

  // Always retain at least one template (prefer "general") so the selector is never empty
  if (visibleBuiltins.length === 0 && extraCustom.length === 0) {
    const gen = builtins[0];
    visibleBuiltins.push({
      ...gen,
      isBuiltin: true,
      isModified: false,
      isCustom: false
    });
  }

  return [...visibleBuiltins, ...extraCustom];
}

export function findPromptTemplate(actionId, templateId, customTemplates, hiddenTemplates) {
  const targetId = typeof templateId === "string" ? templateId.trim() : "";
  if (!targetId) return null;
  const hasCustom =
    (Array.isArray(customTemplates) && customTemplates.length > 0) ||
    (Array.isArray(hiddenTemplates) && hiddenTemplates.length > 0);
  const list = hasCustom
    ? getEffectiveTemplates(actionId, customTemplates, hiddenTemplates)
    : getTemplatesForAction(actionId);
  return list.find((tpl) => tpl.id === targetId) || null;
}

export function inferTemplateId(actionId, promptText, customTemplates, hiddenTemplates) {
  const normalized = normalizePromptLineEndings(promptText);
  const hasCustom =
    (Array.isArray(customTemplates) && customTemplates.length > 0) ||
    (Array.isArray(hiddenTemplates) && hiddenTemplates.length > 0);
  const list = hasCustom
    ? getEffectiveTemplates(actionId, customTemplates, hiddenTemplates)
    : getTemplatesForAction(actionId);

  if (!normalized) return list[0]?.id || "general";
  const legacy = LEGACY_DEFAULT_PROMPTS[actionId]
    ? normalizePromptLineEndings(LEGACY_DEFAULT_PROMPTS[actionId])
    : "";
  if (legacy && normalized === legacy) {
    return list.some((t) => t.id === "general") ? "general" : (list[0]?.id || "general");
  }
  for (const tpl of list) {
    if (normalized === normalizePromptLineEndings(tpl.prompt)) {
      return tpl.id;
    }
  }
  return "custom";
}

const FAST_MODE_SUFFIX = "\n直接快速给出最终答案，避免冗余分析与过度思考。";

export const ACTION_DEFS = Object.freeze([
  {
    id: "translate",
    labelZh: "翻译",
    labelEn: "Translate"
  },
  {
    id: "explain",
    labelZh: "解释",
    labelEn: "Explain"
  },
  {
    id: "optimize",
    labelZh: "优化提示词",
    labelEn: "Optimize Prompt"
  }
]);

export const ACTION_IDS = Object.freeze(ACTION_DEFS.map((a) => a.id));

export const EFFORT_SPEED_ORDER = Object.freeze([
  "off",
  "none",
  "disabled",
  "minimal",
  "min",
  "low",
  "medium",
  "med",
  "normal",
  "high",
  "xhigh",
  "max"
]);

const NON_REASONING_EFFORTS = new Set(["off", "none", "disabled"]);

const EFFORT_DISPLAY_NAMES = Object.freeze({
  off: "Off",
  none: "None",
  disabled: "Disabled",
  minimal: "Minimal",
  min: "Min",
  low: "Low",
  medium: "Medium",
  med: "Medium",
  normal: "Normal",
  high: "High",
  xhigh: "Extra High",
  max: "Max"
});

export function resolveEffortName(id) {
  const s = String(id || "").trim();
  if (!s) return "";
  return EFFORT_DISPLAY_NAMES[s.toLowerCase()] || s;
}

/**
 * Return true if an effort entry represents a "default" / empty placeholder.
 * Removed across all UIs and catalogs even if an upstream adapter advertises one.
 */
export function isDefaultEffortEntry(entry) {
  if (!entry) return true;
  if (typeof entry === "string") {
    const s = entry.trim().toLowerCase();
    return !s || s === "default" || s === "默认" || s === "model default" || s === "跟随模型默认";
  }
  const id = typeof entry.id === "string" ? entry.id.trim().toLowerCase() : "";
  const name = typeof entry.name === "string" ? entry.name.trim().toLowerCase() : "";
  if (!id || id === "default" || id === "默认" || id === "model default" || id === "跟随模型默认") return true;
  if (name === "default" || name === "默认" || name === "model default" || name === "跟随模型默认") return true;
  return false;
}

/**
 * Filter out any "default" / empty effort entries and deduplicate by id.
 */
export function filterReasoningEfforts(efforts) {
  if (!Array.isArray(efforts)) return [];
  const seen = new Set();
  const out = [];
  for (const item of efforts) {
    if (!item || isDefaultEffortEntry(item)) continue;
    const isStr = typeof item === "string";
    const id = isStr ? item.trim() : (typeof item.id === "string" ? item.id.trim() : "");
    if (!id) continue;
    const key = id.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    const name = isStr
      ? resolveEffortName(id)
      : String(item.name || resolveEffortName(id) || id).trim();
    out.push({
      id,
      name,
      ...(!isStr && item.description ? { description: String(item.description) } : {})
    });
  }
  return out;
}

/**
 * Pick the fastest / lowest-latency concrete effort id from a list of efforts.
 */
export function pickFastestEffort(efforts) {
  const list = filterReasoningEfforts(efforts);
  if (list.length === 0) return "";
  let best = list[0];
  let bestRank = effortRank(best.id);
  for (let i = 1; i < list.length; i++) {
    const r = effortRank(list[i].id);
    if (r < bestRank) {
      best = list[i];
      bestRank = r;
    }
  }
  return best.id;
}

function effortRank(id) {
  const idx = EFFORT_SPEED_ORDER.indexOf(String(id || "").trim().toLowerCase());
  return idx >= 0 ? idx : 100;
}

export function isNonReasoningEffort(effortId) {
  const s = String(effortId || "").trim().toLowerCase();
  return !s || NON_REASONING_EFFORTS.has(s);
}

/**
 * Compute a safe, generous output token ceiling for non-reasoning fast-mode calls.
 * Never applied when reasoning/thinking is enabled so chain-of-thought cannot truncate answers.
 */
export function computeFastMaxTokens(actionId, userTextLength) {
  const len = Math.max(1, Number(userTextLength) || 1);
  if (actionId === "translate") {
    const estimate = Math.max(512, Math.ceil(len * 2.5) + 256);
    return estimate <= 4096 ? estimate : undefined;
  }
  if (actionId === "optimize") {
    const estimate = Math.max(768, Math.ceil(len * 2.4) + 512);
    return estimate <= 3072 ? estimate : undefined;
  }
  return Math.min(2048, Math.max(640, Math.ceil(len * 1.6) + 512));
}

/**
 * Build the ephemeral system prompt and user message for one action.
 */
export function buildActionRequest(actionId, selectedText, settings) {
  const cleanSelected = typeof selectedText === "string" ? selectedText.trim() : "";
  const actionCfg = settings?.actions?.[actionId] || {};
  const defaultPrompt = DEFAULT_PROMPTS[actionId] || DEFAULT_PROMPTS.explain;
  const rawCustom = normalizePromptLineEndings(actionCfg.prompt);
  const legacyPrompt = LEGACY_DEFAULT_PROMPTS[actionId]
    ? normalizePromptLineEndings(LEGACY_DEFAULT_PROMPTS[actionId])
    : "";
  const templates = getTemplatesForAction(actionId);
  const matchedTpl = rawCustom
    ? templates.find((tpl) => normalizePromptLineEndings(tpl.prompt) === rawCustom)
    : null;
  const isLegacy = Boolean(legacyPrompt && rawCustom === legacyPrompt);
  const isBuiltIn = !rawCustom || isLegacy || Boolean(matchedTpl);
  let basePrompt;
  if (!rawCustom) {
    const tplById = findPromptTemplate(
      actionId,
      actionCfg.templateId,
      actionCfg.customTemplates,
      actionCfg.hiddenTemplates
    );
    basePrompt = tplById ? tplById.prompt : defaultPrompt;
  } else if (isLegacy) {
    basePrompt = defaultPrompt;
  } else {
    basePrompt = rawCustom;
  }

  const targetKey = Object.hasOwn(TRANSLATE_TARGETS, settings?.translateTarget)
    ? settings.translateTarget
    : "auto";
  const targetRule = TRANSLATE_TARGETS[targetKey].instruction;

  let system = actionId === "translate"
    ? basePrompt.replace(/\{\{TARGET_RULE\}\}/g, targetRule)
    : basePrompt;

  // For custom prompts with fastMode enabled, append a concise speed directive (built-in prompts already include it)
  if (settings?.fastMode !== false && !isBuiltIn && !system.includes("过度思考")) {
    system += FAST_MODE_SUFFIX;
  }

  return {
    system,
    userText: cleanSelected
  };
}
