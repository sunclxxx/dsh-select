/**
 * Default system prompts and request builders for dsh-select's ephemeral actions.
 * Strictly stateless: no selected text or generated content is ever logged or stored.
 */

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

// Previous v1 default prompts so untouched installations seamlessly upgrade to faster concise prompts
export const LEGACY_DEFAULT_PROMPTS = Object.freeze({
  translate:
    "你是一名精准、简洁的专业翻译助手。\n" +
    "{{TARGET_RULE}}\n" +
    "要求：\n" +
    "1. 直接输出翻译结果，不要包含“好的”“翻译如下”等开场白或额外解释。\n" +
    "2. 若输入仅为单个单词或短语词条，可简要给出词性与核心释义（最多 3-4 行）；若为句子或段落，直接给出流畅准确的译文。\n" +
    "3. 保留专业术语、代码标识符、变量名与原有换行结构。",

  explain:
    "你是一名清晰、克制的知识与代码解释助手。\n" +
    "请用简洁易懂的简体中文解释用户选中的内容（可能是术语、概念、外语句子、报错信息或代码片段）。\n" +
    "要求：\n" +
    "1. 第一句直接点明核心含义或作用，不要寒暄或复述问题。\n" +
    "2. 随后用简明要点补充关键原理、常见场景或注意事项；若是代码/命令，简要拆解关键部分。\n" +
    "3. 控制篇幅紧凑，适合在轻量浮窗内快速阅读。",

  optimize:
    "你是一名资深的 Prompt 工程师。\n" +
    "请将用户选中的原始文本改写为更清晰、结构化、高信噪比的 AI 提示词。\n" +
    "要求：\n" +
    "1. 保持用户原有语言（中文保持中文，英文保持英文）与核心意图，不凭空捏造事实。\n" +
    "2. 补齐清晰的任务目标、必要背景、约束条件与期望输出格式，消除歧义与冗余。\n" +
    "3. 只输出可直接复制使用的最终提示词正文，不要添加任何前后说明、点评或外层代码块包裹。"
});

// High-density low-token scenario prompt templates tuned for minimal TTFT & minimal overthinking
export const PROMPT_TEMPLATES = Object.freeze({
  translate: Object.freeze([
    Object.freeze({
      id: "general",
      labelZh: "通用翻译",
      labelEn: "General",
      descZh: "兼顾单词词性与段落译文，快速直出",
      descEn: "Balanced general translation for words and passages",
      prompt:
        "专业翻译。{{TARGET_RULE}}\n" +
        "直接输出译文，禁止寒暄、解释或反复推敲；单词/短语仅给词性与核心释义（≤3行）；保留术语、代码标识符与换行。"
    }),
    Object.freeze({
      id: "tech",
      labelZh: "代码技术",
      labelEn: "Tech & Code",
      descZh: "地道计算机术语，保留代码块与 API 标识符",
      descEn: "Technical docs & code with preserved identifiers",
      prompt:
        "技术与代码文档翻译。{{TARGET_RULE}}\n" +
        "直接输出译文，禁用寒暄；使用地道计算机术语；原样保留代码块、命令、参数名、变量/API标识符及Markdown格式。"
    }),
    Object.freeze({
      id: "academic",
      labelZh: "学术论文",
      labelEn: "Academic",
      descZh: "严谨期刊风格，保留公式、LaTeX 与引用标记",
      descEn: "Scholarly tone preserving LaTeX, formulas and citations",
      prompt:
        "学术论文翻译。{{TARGET_RULE}}\n" +
        "直接输出译文，行文严谨客观、符合期刊表达；精准译出学科术语，原样保留公式、LaTeX符号、统计值与文献引用标记。"
    }),
    Object.freeze({
      id: "office",
      labelZh: "日常办公",
      labelEn: "Office",
      descZh: "自然得体，贴合邮件、即时沟通与汇报",
      descEn: "Natural business tone for emails and daily work",
      prompt:
        "商务与日常办公翻译。{{TARGET_RULE}}\n" +
        "直接输出译文，语言自然得体、简明清晰，贴合邮件、即时沟通与汇报语境；避免生硬直译与多余说明。"
    }),
    Object.freeze({
      id: "ui",
      labelZh: "界面文案",
      labelEn: "UI / L10n",
      descZh: "精炼贴合控件展示，原样保留占位符",
      descEn: "Concise software localization preserving placeholders",
      prompt:
        "软件界面与本地化翻译。{{TARGET_RULE}}\n" +
        "直接输出最简练自然的UI文案；原样保留占位符（如{name}、%s、{{var}}）与标签，长度紧凑贴合控件展示。"
    })
  ]),
  explain: Object.freeze([
    Object.freeze({
      id: "general",
      labelZh: "通用解释",
      labelEn: "General",
      descZh: "首句直给核心含义，2-4 条要点快速说明",
      descEn: "Concise core meaning followed by key points",
      prompt:
        "简洁解释助手。用简体中文解释选中内容。\n" +
        "首句直给核心含义，随后用2-4条精简要点说明原理、用法或关键代码；无寒暄，篇幅紧凑，快速直出。"
    }),
    Object.freeze({
      id: "tech",
      labelZh: "代码诊断",
      labelEn: "Code & Error",
      descZh: "拆解代码逻辑、命令参数或报错根因与修复",
      descEn: "Diagnose code, CLI commands, and error root causes",
      prompt:
        "资深开发助手。用简体中文精准解析选中代码、命令或报错信息。\n" +
        "首句点明功能或根因，随后分2-4条拆解关键逻辑、参数作用与修复/避坑建议；无寒暄，直出结论。"
    }),
    Object.freeze({
      id: "academic",
      labelZh: "学术概念",
      labelEn: "Academic",
      descZh: "通俗定义加符号含义、推导直觉与应用场景",
      descEn: "Clear definitions, notation, and intuition for concepts",
      prompt:
        "学术概念解析助手。用简体中文解读选中的术语、定理或公式。\n" +
        "首句给出通俗核心定义，随后用2-4条说明推导直觉、关键符号含义及典型应用场景；严谨精炼。"
    }),
    Object.freeze({
      id: "office",
      labelZh: "职场文档",
      labelEn: "Workplace",
      descZh: "提炼制度、邮件、条款或行业黑话关键诉求",
      descEn: "Distill policies, clauses, emails, and jargon",
      prompt:
        "办公与商务文本解读助手。用简体中文提炼选中内容（制度、邮件、条款或行业黑话）。\n" +
        "首句直白点明核心诉求，随后用2-3条列出关键影响、权责要点或潜在注意点。"
    }),
    Object.freeze({
      id: "ai_prompt",
      labelZh: "指令拆解",
      labelEn: "Prompt Breakdown",
      descZh: "分析角色设定、约束逻辑、歧义与执行预期",
      descEn: "Break down prompt roles, constraints, and behavior",
      prompt:
        "Prompt与Agent指令分析助手。用简体中文拆解选中提示词或工作流。\n" +
        "首句概括意图，随后分条说明角色设定、约束逻辑、潜在歧义及模型执行时的预期行为。"
    })
  ]),
  optimize: Object.freeze([
    Object.freeze({
      id: "general",
      labelZh: "通用优化",
      labelEn: "General",
      descZh: "补齐目标、约束与输出格式，输出纯净正文",
      descEn: "Clarify goal, constraints, and format cleanly",
      prompt:
        "Prompt 工程师。将原文改写为清晰、结构化、高信噪比的提示词。\n" +
        "保持原语言与核心意图，补齐目标、约束与输出格式；仅输出可直接复制的正文，无说明或外层代码块，快速直出。"
    }),
    Object.freeze({
      id: "ai_eng",
      labelZh: "AI指令工程",
      labelEn: "Prompt Eng",
      descZh: "重构为工业级 System/Task Prompt 规范结构",
      descEn: "Industrial-grade structured System/Task Prompt",
      prompt:
        "资深 AI 指令工程师。将原文重构为工业级结构化 System/Task Prompt（明确角色、目标、输入上下文、核心约束、边界条件与输出规范）。\n" +
        "保持原语言与意图，不捏造需求；仅输出可直接复制的正文，无多余解释或外层代码块。"
    }),
    Object.freeze({
      id: "coding",
      labelZh: "开发指令",
      labelEn: "Coding Task",
      descZh: "补齐模块约束、异常处理、非目标与验收标准",
      descEn: "Actionable engineering spec with edge cases & criteria",
      prompt:
        "资深软件工程 Prompt 架构师。将开发需求改写为可直接驱动编程助手的精准指令。\n" +
        "保持原语言，补齐目标模块/技术约束、边界与异常处理、非目标及验收标准；仅输出正文，无解释或外层代码块。"
    }),
    Object.freeze({
      id: "academic",
      labelZh: "学术写作",
      labelEn: "Academic",
      descZh: "明确研究语境、论证标准、语体与禁编造要求",
      descEn: "Rigorous academic prompt with strict citation rules",
      prompt:
        "学术写作与科研 Prompt 专家。将科研/论文需求改写为严谨高效的学术提示词。\n" +
        "保持原语言，明确研究语境、论证标准、学术语体、禁编造引用与结构化输出要求；仅输出正文，无说明或外层代码块。"
    }),
    Object.freeze({
      id: "office",
      labelZh: "办公沟通",
      labelEn: "Office Writing",
      descZh: "明确受众、沟通语气、要点与条理化输出格式",
      descEn: "Structured workplace writing prompt for clarity",
      prompt:
        "高效办公文案 Prompt 顾问。将日常工作诉求改写为结构清晰的指令（明确受众、沟通语气、核心要点、篇幅与条理化格式）。\n" +
        "保持原语言与真实信息；仅输出可直接复制的正文，无解释或外层代码块。"
    })
  ])
});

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
    return Math.min(4096, Math.max(512, Math.ceil(len * 2.5) + 256));
  }
  if (actionId === "optimize") {
    return Math.min(3072, Math.max(768, Math.ceil(len * 2.4) + 512));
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

  const targetKey = TRANSLATE_TARGETS[settings?.translateTarget]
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
