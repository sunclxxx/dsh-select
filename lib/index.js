/**
 * dsh-select Host Cordis Plugin
 *
 * - Runs a lightweight, trayless & taskbarless native Windows selection helper (DshSelect.exe)
 * - Streams ephemeral completions directly through ctx.llm using ANY model available in DSH
 * - Supports quick model & reasoning-effort switching from the capsule drawer (one-time or persistent)
 * - Strictly burn-after-reading: creates zero sessions, writes zero logs/history/caches of user text or results
 * - Syncs theme automatically from DSH General Appearance settings
 */

import crypto from "node:crypto";
import { spawn } from "node:child_process";
import readline from "node:readline";
import {
  API_PREFIX,
  PLUGIN_NAME,
  getDshHomeDir,
  getRuntimeDir,
  loadSettings,
  saveSettings
} from "./defaults.js";
import {
  ACTION_DEFS,
  ACTION_IDS,
  DEFAULT_PROMPTS,
  PROMPT_TEMPLATES,
  TRANSLATE_TARGETS,
  buildActionRequest,
  computeFastMaxTokens,
  filterReasoningEfforts,
  inferTemplateId,
  isDefaultEffortEntry,
  isNonReasoningEffort,
  pickFastestEffort
} from "./prompts.js";
import { ensureHelperExecutable, getRuntimeStatus } from "./runtime-builder.js";

export const name = PLUGIN_NAME;

function writeJson(res, status, data) {
  const body = JSON.stringify(data);
  res.writeHead(status, {
    "content-type": "application/json; charset=utf-8",
    "cache-control": "private, no-store",
    "x-content-type-options": "nosniff"
  });
  res.end(body);
}

function readJsonBody(req, maxBytes = 65536) {
  return new Promise((resolve, reject) => {
    let settled = false;
    let tooLarge = false;
    let size = 0;
    const chunks = [];
    const maxDrainBytes = maxBytes * 16;

    const finishResolve = (val) => {
      if (settled) return;
      settled = true;
      resolve(val);
    };
    const finishReject = (err) => {
      if (settled) return;
      settled = true;
      if (err && typeof err === "object" && !err.status) {
        err.status = 400;
      }
      reject(err);
    };

    req.on("data", (chunk) => {
      size += chunk.length;
      if (tooLarge) {
        if (size > maxDrainBytes) {
          req.destroy?.();
        }
        return;
      }
      if (size > maxBytes) {
        tooLarge = true;
        chunks.length = 0;
        finishReject(new Error("Request body too large"));
        return;
      }
      if (settled) return;
      chunks.push(chunk);
    });
    req.on("end", () => {
      if (settled || tooLarge) return;
      try {
        const raw = Buffer.concat(chunks).toString("utf8").trim();
        if (!raw) {
          finishResolve({});
          return;
        }
        const parsed = JSON.parse(raw);
        if (parsed === null || typeof parsed !== "object" || Array.isArray(parsed)) {
          finishReject(new Error("Request body must be a JSON object"));
          return;
        }
        finishResolve(parsed);
      } catch {
        finishReject(new Error("Invalid JSON body"));
      }
    });
    req.on("error", (err) => finishReject(err));
  });
}

function normalizeHostname(hostname) {
  return String(hostname || "")
    .toLowerCase()
    .replace(/^\[|\]$/g, "");
}

function isLoopbackHost(hostname) {
  const h = normalizeHostname(hostname);
  return h === "127.0.0.1" || h === "localhost" || h === "::1";
}

function normalizePort(urlObj) {
  if (urlObj.port) return urlObj.port;
  return urlObj.protocol === "https:" ? "443" : "80";
}

function isValidSameOrigin(req) {
  if (req.method !== "POST") return true;
  const rawOrigin = req.headers?.origin;
  if (rawOrigin === undefined) return true;
  const originStr = Array.isArray(rawOrigin) ? rawOrigin[0] : rawOrigin;
  if (typeof originStr !== "string") return false;
  const trimmedOrigin = originStr.trim();
  if (!trimmedOrigin || trimmedOrigin.toLowerCase() === "null") return false;

  const rawHost = req.headers?.host;
  const hostStr = Array.isArray(rawHost) ? rawHost[0] : rawHost;
  if (typeof hostStr !== "string" || !hostStr.trim() || /[\/?#@\s]/.test(hostStr.trim())) {
    return false;
  }

  try {
    const originUrl = new URL(trimmedOrigin);
    if (
      (originUrl.protocol !== "http:" && originUrl.protocol !== "https:") ||
      originUrl.username ||
      originUrl.password ||
      originUrl.pathname !== "/" ||
      originUrl.search ||
      originUrl.hash
    ) {
      return false;
    }
    const hostUrl = new URL(`${originUrl.protocol}//${hostStr.trim()}`);
    if (
      hostUrl.username ||
      hostUrl.password ||
      hostUrl.pathname !== "/" ||
      hostUrl.search ||
      hostUrl.hash
    ) {
      return false;
    }
    if (normalizePort(originUrl) !== normalizePort(hostUrl)) {
      return false;
    }
    const originHost = normalizeHostname(originUrl.hostname);
    const reqHost = normalizeHostname(hostUrl.hostname);
    if (originHost === reqHost) return true;
    return isLoopbackHost(originHost) && isLoopbackHost(reqHost);
  } catch {
    return false;
  }
}

function buildHelperConfigPayload(settings) {
  const actions = [];
  const actionConfigs = {};
  for (const def of ACTION_DEFS) {
    const cfg = settings.actions?.[def.id] || {};
    const prompt = cfg.prompt || DEFAULT_PROMPTS[def.id] || "";
    const customTemplates = Array.isArray(cfg.customTemplates) ? cfg.customTemplates : [];
    const hiddenTemplates = Array.isArray(cfg.hiddenTemplates) ? cfg.hiddenTemplates : [];
    const templateId = cfg.templateId || inferTemplateId(def.id, prompt, customTemplates, hiddenTemplates);
    actionConfigs[def.id] = {
      id: def.id,
      label: def.labelZh,
      enabled: cfg.enabled !== false,
      provider: cfg.provider || "",
      model: cfg.model || "",
      reasoningEffort: cfg.reasoningEffort || "",
      templateId,
      prompt,
      customTemplates,
      hiddenTemplates
    };
    if (cfg && cfg.enabled !== false) {
      actions.push({
        id: def.id,
        label: def.labelZh
      });
    }
  }
  if (actions.length === 0) {
    actions.push({ id: "translate", label: "翻译" });
  }
  return {
    type: "config",
    enabled: Boolean(settings.enabled),
    triggerMode: settings.triggerMode,
    dshThemeMode: settings.dshThemeMode,
    provider: settings.provider || "",
    model: settings.model || "",
    reasoningEffort: settings.reasoningEffort || "",
    translateTarget: settings.translateTarget || "auto",
    fontSize: settings.fontSize,
    minChars: settings.minChars,
    maxChars: settings.maxChars,
    clipboardFallback: Boolean(settings.clipboardFallback),
    fastMode: settings.fastMode !== false,
    excludedApps: Array.isArray(settings.excludedApps) ? settings.excludedApps : [],
    actions,
    actionConfigs,
    defaultPrompts: DEFAULT_PROMPTS,
    promptTemplates: PROMPT_TEMPLATES
  };
}

export async function buildLiveModelCatalog(llmRef, defaultModelRef) {
  let defaultSelection = null;
  try {
    if (defaultModelRef && typeof defaultModelRef.currentSelection === "function") {
      const sel = defaultModelRef.currentSelection();
      if (sel && sel.provider && sel.model) {
        defaultSelection = {
          provider: String(sel.provider),
          model: String(sel.model),
          ...(sel.reasoningEffort ? { reasoningEffort: String(sel.reasoningEffort) } : {})
        };
      }
    }
  } catch {
    defaultSelection = null;
  }

  if (!llmRef || typeof llmRef.listProviders !== "function") {
    return { defaultSelection, groups: [], failures: [] };
  }

  const providers = llmRef.listProviders();
  const results = await Promise.all(
    providers.map(async (provider) => {
      try {
        const models = await llmRef.listModels(provider.id);
        const entries = await Promise.all(
          models.map(async (model) => {
            let reasoning = undefined;
            try {
              if (typeof llmRef.resolveModelInfo === "function") {
                const resolved = await llmRef.resolveModelInfo(provider.id, model.id);
                const cleanEfforts = filterReasoningEfforts(resolved?.reasoning?.efforts);
                if (cleanEfforts.length > 0) {
                  const rawDef = resolved.reasoning?.defaultEffort
                    ? String(resolved.reasoning.defaultEffort).trim()
                    : "";
                  const validDef = cleanEfforts.some((e) => e.id === rawDef) ? rawDef : "";
                  reasoning = {
                    efforts: cleanEfforts,
                    ...(validDef ? { defaultEffort: validDef } : {})
                  };
                }
              }
            } catch {
              // metadata lookup is advisory
            }
            return {
              provider: provider.id,
              id: model.id,
              name: model.name || model.id,
              ...(model.description ? { description: model.description } : {}),
              ...(reasoning ? { reasoning } : {})
            };
          })
        );
        return {
          kind: "group",
          group: {
            id: provider.id,
            name: provider.name || provider.id,
            models: entries
          }
        };
      } catch (err) {
        return {
          kind: "failure",
          failure: {
            id: provider.id,
            name: provider.name || provider.id,
            message: err instanceof Error ? err.message : String(err)
          }
        };
      }
    })
  );

  const groups = results
    .filter((r) => r.kind === "group" && r.group.models.length > 0)
    .map((r) => r.group);
  const failures = results.filter((r) => r.kind === "failure").map((r) => r.failure);

  return { defaultSelection, groups, failures };
}

export async function resolveEffectiveRoute(actionId, settings, llmRef, defaultModelRef, override = null) {
  if (!llmRef || typeof llmRef.listProviders !== "function") {
    throw new Error("DSH 模型服务尚未就绪，请稍后重试。");
  }

  const registeredProviders = new Set(llmRef.listProviders().map((p) => p.id));
  if (registeredProviders.size === 0) {
    throw new Error("DSH 中暂无可用模型，请先在「设置 → 模型」中配置模型或账号。");
  }

  const candidates = [];

  // 1. Explicit per-run override from the capsule quick switcher (e.g. one-time model / reasoning effort)
  if (override && typeof override === "object") {
    const ovProvider = typeof override.provider === "string" ? override.provider.trim() : "";
    const ovModel = typeof override.model === "string" ? override.model.trim() : "";
    const hasOvEffort = typeof override.reasoningEffort === "string";
    const rawOvEffort = hasOvEffort ? override.reasoningEffort.trim() : "";
    const ovEffort = isDefaultEffortEntry(rawOvEffort) ? "" : rawOvEffort;

    if (ovProvider && ovModel) {
      candidates.push({
        provider: ovProvider,
        model: ovModel,
        reasoningEffort: ovEffort
      });
    } else if (override.followDshDefault === true || hasOvEffort) {
      // User picked "Follow DSH Default" or changed only reasoning effort on the current model
      if (override.followDshDefault !== true) {
        const actionCfg = settings?.actions?.[actionId];
        if (actionCfg?.provider && actionCfg?.model) {
          candidates.push({
            provider: actionCfg.provider,
            model: actionCfg.model,
            reasoningEffort: ovEffort
          });
        }
        if (settings?.provider && settings?.model) {
          candidates.push({
            provider: settings.provider,
            model: settings.model,
            reasoningEffort: ovEffort
          });
        }
      }
      try {
        const def = defaultModelRef?.currentSelection?.();
        if (def?.provider && def?.model) {
          candidates.push({
            provider: String(def.provider),
            model: String(def.model),
            // Empty lets prepareCall pick the fastest concrete supported tier instead of inheriting DSH's heavy chat default (e.g. max)
            reasoningEffort: ovEffort
          });
        }
      } catch {
        // ignore default lookup failure
      }
    }
  }

  // 2. Per-action configured override
  const actionCfg = settings?.actions?.[actionId];
  if (actionCfg?.provider && actionCfg?.model) {
    candidates.push({
      provider: actionCfg.provider,
      model: actionCfg.model,
      reasoningEffort: actionCfg.reasoningEffort || ""
    });
  }

  // 3. Plugin default model
  if (settings?.provider && settings?.model) {
    candidates.push({
      provider: settings.provider,
      model: settings.model,
      reasoningEffort: settings.reasoningEffort || ""
    });
  }

  // 4. DSH default model
  try {
    const def = defaultModelRef?.currentSelection?.();
    if (def?.provider && def?.model) {
      candidates.push({
        provider: String(def.provider),
        model: String(def.model),
        // Prefer user's plugin-level effort; if unset, prepareCall picks fastest supported tier (avoiding global max reasoning drag)
        reasoningEffort: settings?.reasoningEffort || ""
      });
    }
  } catch {
    // ignore default lookup failure
  }

  for (const cand of candidates) {
    if (registeredProviders.has(cand.provider)) {
      return cand;
    }
  }

  // 5. Last-resort fallback: first advertised model from any active provider
  for (const provider of llmRef.listProviders()) {
    try {
      const models = await llmRef.listModels(provider.id);
      if (models.length > 0) {
        return {
          provider: provider.id,
          model: models[0].id,
          reasoningEffort: ""
        };
      }
    } catch {
      // continue trying next provider
    }
  }

  throw new Error("未找到可用的模型路线，请在 DSH「设置 → 模型」中检查配置。");
}

export function apply(ctx, options = {}) {
  let currentSettings = loadSettings();
  let llmRef = null;
  let defaultModelRef = null;
  let disposed = false;

  // Ephemeral active request controllers ONLY (never stores text or responses)
  const activeRequests = new Map();

  // Short-TTL model catalog cache (invalidated immediately on adapter/model change or explicit refresh)
  const CATALOG_TTL_MS = 15000;
  let cachedCatalog = null;
  let cachedCatalogAt = 0;
  let catalogEpoch = 0;
  let inflightCatalog = null; // { promise, force, epoch }

  // One-shot pre-prepared LLM handle warmed while user moves mouse over the capsule (contains ZERO user text)
  const WARM_TTL_MS = 20000;
  let warmedEntry = null; // { key, prepared, resolvedEffort, expiresAt }
  let warmingKey = "";

  function invalidateCatalogCache() {
    catalogEpoch += 1;
    cachedCatalog = null;
    cachedCatalogAt = 0;
    inflightCatalog = null;
  }

  function clearWarmedCall() {
    warmedEntry = null;
    warmingKey = "";
  }

  function findCachedEfforts(provider, model) {
    if (!cachedCatalog?.groups || !provider || !model) return null;
    for (const g of cachedCatalog.groups) {
      if (g.id !== provider) continue;
      for (const m of g.models || []) {
        if (m.id === model) {
          return Array.isArray(m.reasoning?.efforts) ? m.reasoning.efforts : [];
        }
      }
    }
    return null;
  }

  function resolveConcreteEffortForList(requestedEffort, efforts) {
    const clean = filterReasoningEfforts(efforts);
    if (clean.length === 0) return "";
    const req = typeof requestedEffort === "string" ? requestedEffort.trim() : "";
    if (req && !isDefaultEffortEntry(req)) {
      const exact = clean.find((e) => e.id === req);
      if (exact) return exact.id;
      const ci = clean.find((e) => e.id.toLowerCase() === req.toLowerCase());
      if (ci) return ci.id;
    }
    return pickFastestEffort(clean);
  }

  async function getCatalogSnapshot({ force = false } = {}) {
    const now = Date.now();
    if (!force && cachedCatalog && now - cachedCatalogAt < CATALOG_TTL_MS) {
      return cachedCatalog;
    }
    if (inflightCatalog && (!force || inflightCatalog.force)) {
      return inflightCatalog.promise;
    }
    const startEpoch = catalogEpoch;
    const promise = (async () => {
      const catalog = await buildLiveModelCatalog(llmRef, defaultModelRef);
      if (catalogEpoch === startEpoch) {
        cachedCatalog = catalog;
        cachedCatalogAt = Date.now();
      }
      return catalog;
    })();
    const entry = { promise, force: Boolean(force), epoch: startEpoch };
    inflightCatalog = entry;
    try {
      return await promise;
    } finally {
      if (inflightCatalog === entry) {
        inflightCatalog = null;
      }
    }
  }

  async function prepareRouteCall(route, signal) {
    const cachedEfforts = findCachedEfforts(route.provider, route.model);
    const initialEffort = cachedEfforts !== null
      ? resolveConcreteEffortForList(route.reasoningEffort, cachedEfforts)
      : (isDefaultEffortEntry(route.reasoningEffort) ? "" : String(route.reasoningEffort || "").trim());

    let chosenEffort = initialEffort;
    const baseCfg = {
      provider: route.provider,
      model: route.model,
      ...(initialEffort ? { reasoningEffort: initialEffort } : {})
    };

    const configure = (controls, modelInfo) => {
      const rawEfforts = modelInfo?.reasoning?.efforts;
      if (!Array.isArray(rawEfforts) || rawEfforts.length === 0) {
        chosenEffort = "";
        const next = { ...controls };
        delete next.reasoningEffort;
        return next;
      }
      // Prefer concrete non-default fastest tier when requested effort is unset or unsupported
      const picked = resolveConcreteEffortForList(route.reasoningEffort, rawEfforts);
      if (picked) {
        chosenEffort = picked;
        return { ...controls, reasoningEffort: picked };
      }
      // Adapter only exposed a placeholder entry; omit reasoningEffort rather than throwing
      chosenEffort = "";
      const next = { ...controls };
      delete next.reasoningEffort;
      return next;
    };

    try {
      const prepared = await llmRef.prepareCall(baseCfg, signal, configure);
      const effectiveEffort = prepared?.config?.reasoningEffort || chosenEffort || "";
      return { prepared, effectiveEffort };
    } catch (prepErr) {
      if (baseCfg.reasoningEffort && !signal?.aborted) {
        const prepared = await llmRef.prepareCall(
          { provider: route.provider, model: route.model },
          signal
        );
        const effectiveEffort = prepared?.config?.reasoningEffort || "";
        return { prepared, effectiveEffort };
      }
      throw prepErr;
    }
  }

  function warmRouteKey(route) {
    return `${route.provider}\0${route.model}\0${route.reasoningEffort || ""}`;
  }

  async function warmDefaultRoute(override = null) {
    if (disposed || !llmRef || typeof llmRef.prepareCall !== "function") return;
    try {
      const firstAction = ACTION_IDS.find((id) => currentSettings.actions?.[id]?.enabled !== false) || "translate";
      const route = await resolveEffectiveRoute(firstAction, currentSettings, llmRef, defaultModelRef, override);
      const key = warmRouteKey(route);
      const now = Date.now();
      if (warmedEntry && warmedEntry.key === key && warmedEntry.expiresAt > now) return;
      if (warmingKey === key) return;
      warmingKey = key;
      const result = await prepareRouteCall(route, undefined);
      if (!disposed && warmingKey === key) {
        warmedEntry = {
          key,
          prepared: result.prepared,
          effectiveEffort: result.effectiveEffort,
          expiresAt: Date.now() + WARM_TTL_MS
        };
      }
    } catch {
      // Pre-warm is purely opportunistic and never surfaces errors
    } finally {
      warmingKey = "";
    }
  }

  function consumeWarmedCall(route) {
    if (!warmedEntry) return null;
    const entry = warmedEntry;
    if (entry.expiresAt <= Date.now()) {
      warmedEntry = null;
      return null;
    }
    if (entry.key !== warmRouteKey(route)) return null;
    warmedEntry = null;
    return { prepared: entry.prepared, effectiveEffort: entry.effectiveEffort };
  }

  // Native helper process state
  let helperChild = null;
  let helperReady = false;
  let helperBuilding = false;
  let helperError = "";
  let helperRestartCount = 0;
  let restartTimer = null;
  let startPromise = null;

  const customSpawnHelper = typeof options.spawnHelper === "function" ? options.spawnHelper : null;
  const disableHelper = process.env.DSH_SELECT_DISABLE_HELPER === "1" && !customSpawnHelper;

  function sendToHelper(payload) {
    if (!helperChild || !helperChild.stdin || helperChild.stdin.destroyed || !helperChild.stdin.writable) {
      return false;
    }
    try {
      helperChild.stdin.write(`${JSON.stringify(payload)}\n`, "utf8");
      return true;
    } catch {
      return false;
    }
  }

  function pushConfigToHelper() {
    return sendToHelper(buildHelperConfigPayload(currentSettings));
  }

  async function pushModelsToHelper({ force = false } = {}) {
    if (!helperChild || helperChild.killed) return false;
    try {
      const catalog = await getCatalogSnapshot({ force });
      return sendToHelper({
        type: "models",
        catalog,
        configured: {
          provider: currentSettings.provider || "",
          model: currentSettings.model || "",
          reasoningEffort: currentSettings.reasoningEffort || ""
        }
      });
    } catch {
      return false;
    }
  }

  function abortRequest(requestId) {
    const ac = activeRequests.get(requestId);
    if (ac) {
      activeRequests.delete(requestId);
      try {
        ac.abort();
      } catch {
        // ignore abort error
      }
    }
  }

  function abortAllRequests() {
    for (const [reqId, ac] of [...activeRequests.entries()]) {
      activeRequests.delete(reqId);
      try {
        ac.abort();
      } catch {
        // ignore abort error
      }
    }
  }

  async function runEphemeralAction(requestId, actionId, selectedText, override = null) {
    if (!requestId || typeof requestId !== "string") return;
    const safeAction = ACTION_IDS.includes(actionId) ? actionId : "explain";
    const { system, userText } = buildActionRequest(safeAction, selectedText, currentSettings);

    if (!userText) {
      sendToHelper({ type: "error", requestId, message: "未检测到有效划词内容" });
      return;
    }

    abortRequest(requestId);
    const ac = new AbortController();
    activeRequests.set(requestId, ac);

    try {
      const route = await resolveEffectiveRoute(safeAction, currentSettings, llmRef, defaultModelRef, override);
      if (ac.signal.aborted) return;

      const messages = [{ role: "user", content: [{ type: "text", text: userText }] }];
      const useFastMode = currentSettings.fastMode !== false;
      let streamIterable;

      if (typeof llmRef.prepareCall === "function") {
        const hit = consumeWarmedCall(route);
        const { prepared, effectiveEffort } = hit || (await prepareRouteCall(route, ac.signal));
        if (ac.signal.aborted) return;
        const fastMax =
          useFastMode && isNonReasoningEffort(effectiveEffort)
            ? computeFastMaxTokens(safeAction, userText.length)
            : undefined;
        streamIterable = prepared.stream({
          ...prepared.config,
          ...(fastMax !== undefined ? { maxTokens: fastMax } : {}),
          messages,
          system,
          signal: ac.signal
        });
      } else {
        const cachedEfforts = findCachedEfforts(route.provider, route.model);
        const eff = cachedEfforts !== null
          ? resolveConcreteEffortForList(route.reasoningEffort, cachedEfforts)
          : route.reasoningEffort;
        const fastMax =
          useFastMode && isNonReasoningEffort(eff)
            ? computeFastMaxTokens(safeAction, userText.length)
            : undefined;
        streamIterable = llmRef.stream({
          provider: route.provider,
          model: route.model,
          ...(eff ? { reasoningEffort: eff } : {}),
          ...(fastMax !== undefined ? { maxTokens: fastMax } : {}),
          messages,
          system,
          signal: ac.signal
        });
      }

      let notifiedReasoning = false;
      let sawFinish = false;

      for await (const chunk of streamIterable) {
        if (ac.signal.aborted) return;
        if (!chunk || typeof chunk !== "object") continue;

        if (chunk.type === "reasoning-delta") {
          if (!notifiedReasoning && chunk.text) {
            notifiedReasoning = true;
            sendToHelper({ type: "reasoning", requestId });
          }
        } else if (chunk.type === "text-delta") {
          if (typeof chunk.text === "string" && chunk.text.length > 0) {
            sendToHelper({ type: "delta", requestId, text: chunk.text });
          }
        } else if (chunk.type === "finish") {
          sawFinish = true;
          const kind = chunk.reason?.kind;
          if (kind === "error") {
            const msg = chunk.reason?.failure?.message || "模型调用失败";
            sendToHelper({ type: "error", requestId, message: msg });
          } else if (kind !== "aborted") {
            sendToHelper({ type: "done", requestId });
          }
        }
      }

      if (!sawFinish && !ac.signal.aborted) {
        sendToHelper({ type: "done", requestId });
      }
    } catch (err) {
      if (ac.signal.aborted) return;
      const msg = err instanceof Error ? err.message : String(err || "模型调用失败");
      sendToHelper({ type: "error", requestId, message: msg });
    } finally {
      if (activeRequests.get(requestId) === ac) {
        activeRequests.delete(requestId);
      }
    }
  }

  function handleHelperMessage(msg) {
    if (!msg || typeof msg !== "object") return;
    if (msg.type === "ready") {
      helperReady = true;
      helperRestartCount = 0;
      helperError = "";
      pushConfigToHelper();
      void pushModelsToHelper();
      return;
    }
    if (msg.type === "getModels") {
      void pushModelsToHelper({ force: Boolean(msg.force) });
      return;
    }
    if (msg.type === "warm") {
      const override = msg.override && typeof msg.override === "object" ? msg.override : null;
      void warmDefaultRoute(override);
      return;
    }
    if (msg.type === "updateModel") {
      // Sent ONLY when user unchecked "仅本次" in the capsule quick drawer
      const nextProvider = typeof msg.provider === "string" ? msg.provider : "";
      const nextModel = typeof msg.model === "string" ? msg.model : "";
      const nextEffort = typeof msg.reasoningEffort === "string" ? msg.reasoningEffort : "";
      currentSettings = saveSettings(
        {
          provider: nextProvider,
          model: nextModel,
          reasoningEffort: nextEffort
        },
        currentSettings
      );
      clearWarmedCall();
      pushConfigToHelper();
      void pushModelsToHelper();
      return;
    }
    if (msg.type === "updateSettings") {
      // Sent directly from the native lightweight SettingsWindowForm (no DSH frontend required)
      const patch = msg.patch && typeof msg.patch === "object" ? msg.patch : {};
      currentSettings = saveSettings(patch, currentSettings);
      clearWarmedCall();
      if (!currentSettings.enabled) {
        stopHelper();
        return;
      }
      pushConfigToHelper();
      void pushModelsToHelper();
      return;
    }
    if (msg.type === "preview") {
      const actionId = ACTION_IDS.includes(msg.action) ? msg.action : "translate";
      const samples = {
        translate: "Ephemeral design ensures every transient insight disappears without leaving a trace.",
        explain: "Zero-copy IPC over anonymous OS pipes with burn-after-reading memory cleanup",
        optimize: "帮我写一个代码审查助手，看看我的代码有没有问题"
      };
      sendToHelper({ type: "preview", action: actionId, text: samples[actionId] });
      return;
    }
    if (msg.type === "run") {
      const override = msg.override && typeof msg.override === "object" ? msg.override : null;
      void runEphemeralAction(
        String(msg.requestId || ""),
        String(msg.action || ""),
        String(msg.text || ""),
        override
      );
      return;
    }
    if (msg.type === "cancel") {
      abortRequest(String(msg.requestId || ""));
    }
  }

  function stopHelper() {
    if (restartTimer) {
      clearTimeout(restartTimer);
      restartTimer = null;
    }
    clearWarmedCall();
    abortAllRequests();
    const child = helperChild;
    helperChild = null;
    helperReady = false;
    if (!child) return;

    try {
      if (child.stdin && !child.stdin.destroyed && child.stdin.writable) {
        child.stdin.write(`${JSON.stringify({ type: "shutdown" })}\n`, "utf8");
        child.stdin.end();
      }
    } catch {
      // ignore pipe errors during shutdown
    }

    if (!child.killed) {
      const kt = setTimeout(() => {
        try {
          if (!child.killed) child.kill();
        } catch {
          // already exited
        }
      }, 600);
      kt.unref?.();
      child.once?.("exit", () => clearTimeout(kt));
    }
  }

  async function ensureHelperRunning({ forceRebuild = false } = {}) {
    if (disposed || !currentSettings.enabled) return false;
    if (disableHelper) return false;
    if (process.platform !== "win32" && !customSpawnHelper) return false;
    if (helperChild && !helperChild.killed && !forceRebuild) return true;
    while (startPromise) {
      if (!forceRebuild) return startPromise;
      const inflight = startPromise;
      await inflight.catch(() => false);
      if (disposed || !currentSettings.enabled) return false;
    }

    startPromise = (async () => {
      try {
        if (forceRebuild) {
          stopHelper();
        }
        helperError = "";

        let child;
        if (customSpawnHelper) {
          child = await customSpawnHelper({ forceRebuild });
        } else {
          helperBuilding = true;
          const { exePath } = await ensureHelperExecutable({ force: forceRebuild });
          helperBuilding = false;
          if (disposed || !currentSettings.enabled) return false;

          const instanceKey = crypto
            .createHash("sha256")
            .update(getDshHomeDir())
            .digest("hex")
            .slice(0, 12);

          child = spawn(exePath, ["--parent-pid", String(process.pid), "--instance-key", instanceKey], {
            cwd: getRuntimeDir(),
            stdio: ["pipe", "pipe", "pipe"],
            windowsHide: true
          });
        }

        helperChild = child;
        helperReady = false;

        let rl = null;
        if (child.stdout) {
          rl = readline.createInterface({ input: child.stdout, crlfDelay: Infinity });
          rl.on("line", (line) => {
            const trimmed = line.trim();
            if (!trimmed) return;
            try {
              handleHelperMessage(JSON.parse(trimmed));
            } catch {
              // ignore non-JSON diagnostic lines
            }
          });
        }

        if (child.stderr) {
          child.stderr.on("data", () => {
            // Drain stderr silently so pipe never fills; never log user text
          });
        }

        child.on("error", (err) => {
          helperError = err instanceof Error ? err.message : String(err);
        });

        child.on("exit", (code) => {
          if (rl) {
            try {
              rl.close();
            } catch {
              // ignore close error
            }
            rl = null;
          }
          const wasCurrent = helperChild === child;
          if (wasCurrent) {
            helperChild = null;
            helperReady = false;
            abortAllRequests();
          }
          if (!disposed && wasCurrent && currentSettings.enabled) {
            if (helperRestartCount < 3) {
              helperRestartCount += 1;
              restartTimer = setTimeout(() => {
                restartTimer = null;
                void ensureHelperRunning();
              }, 1500 * helperRestartCount);
              restartTimer.unref?.();
            } else {
              helperError = `划词助手异常退出（code ${code ?? "?"}），请在设置中重启`;
            }
          }
        });

        pushConfigToHelper();
        void pushModelsToHelper();
        return true;
      } catch (err) {
        helperBuilding = false;
        helperError = err instanceof Error ? err.message : String(err);
        return false;
      } finally {
        startPromise = null;
      }
    })();

    return startPromise;
  }

  function getHelperRuntimeSnapshot() {
    const buildStatus = getRuntimeStatus();
    return {
      ...buildStatus,
      supported: buildStatus.supported || Boolean(customSpawnHelper),
      helperRunning: Boolean(helperChild && !helperChild.killed),
      helperReady,
      helperPid: helperChild?.pid || null,
      helperBuilding,
      helperError
    };
  }

  // Inject LLM & default model services
  ctx.inject(["llm"], (lctx) => {
    llmRef = lctx.llm;
    invalidateCatalogCache();
    clearWarmedCall();
    void pushModelsToHelper({ force: true });
    lctx.effect(() => () => {
      if (llmRef === lctx.llm) {
        llmRef = null;
        invalidateCatalogCache();
        clearWarmedCall();
      }
    });
  });

  ctx.inject(["agentDefaultModel"], (dctx) => {
    defaultModelRef = dctx.agentDefaultModel;
    invalidateCatalogCache();
    clearWarmedCall();
    void pushModelsToHelper({ force: true });
    dctx.effect(() => () => {
      if (defaultModelRef === dctx.agentDefaultModel) {
        defaultModelRef = null;
        invalidateCatalogCache();
        clearWarmedCall();
      }
    });
  });

  // Push refreshed models to helper whenever DSH providers/models change
  if (typeof ctx.on === "function") {
    ctx.on("llm/adapters-updated", () => {
      invalidateCatalogCache();
      clearWarmedCall();
      void pushModelsToHelper({ force: true });
    });
    ctx.on("llm/models-updated", () => {
      invalidateCatalogCache();
      clearWarmedCall();
      void pushModelsToHelper({ force: true });
    });
  }

  // Opt out of auto-generated raw schema form & sync DSH's own General Appearance theme
  ctx.inject(["settings"], (sctx) => {
    try {
      if (typeof sctx.settings?.configure === "function") {
        ctx.effect(
          () => sctx.settings.configure({ auto: false }, ctx.fiber),
          "dsh-select: opt out of auto settings form"
        );
      }
      const syncThemeFromSettings = () => {
        if (typeof sctx.settings?.describe !== "function") return;
        const list = sctx.settings.describe({ redactSecrets: true });
        if (!Array.isArray(list)) return;
        const themeDesc = list.find(
          (d) => d.ns === "ui-theme" || String(d.ns || "").includes("theme")
        );
        const pref = themeDesc?.value?.theme ?? themeDesc?.value?.preference;
        if (pref === "dark" || pref === "light" || pref === "system") {
          if (currentSettings.dshThemeMode !== pref) {
            currentSettings = saveSettings({ dshThemeMode: pref }, currentSettings);
            pushConfigToHelper();
          }
        }
      };

      syncThemeFromSettings();

      if (typeof sctx.on === "function") {
        const subscribe = () =>
          sctx.on("settings/document-updated", (ns) => {
            try {
              if (!ns || ns === "ui-theme" || String(ns).includes("theme")) {
                syncThemeFromSettings();
              }
            } catch {
              // ignore observer errors
            }
          });
        if (typeof ctx.effect === "function") {
          ctx.effect(subscribe, "dsh-select: watch theme settings");
        } else {
          subscribe();
        }
      }
    } catch {
      // optional across versions
    }
  });

  // Ensure helper lifecycle is cleanly bound to Cordis fiber & Node process exit
  const onProcessExit = () => {
    disposed = true;
    stopHelper();
  };
  process.once("exit", onProcessExit);

  ctx.effect(() => {
    if (currentSettings.enabled) {
      void ensureHelperRunning();
    }
    return () => {
      disposed = true;
      process.removeListener("exit", onProcessExit);
      stopHelper();
    };
  }, "dsh-select: native selection helper lifecycle");

  // ---- Fenced HTTP API for DSH Web Settings ----
  ctx.inject(["webServer", "connection"], (wctx) => {
    const admitted = (verdict) =>
      !(verdict !== null && typeof verdict === "object" && "rejection" in verdict);

    let admitThroughProvider;
    wctx.inject(["connection.authentication"], (providerCtx) => {
      const conn = providerCtx.connection;
      if (typeof conn?.admit === "function") {
        admitThroughProvider = (req) => admitted(conn.admit.call(conn, req));
      }
    });

    const fence = (req) => {
      const conn = wctx.connection;
      if (typeof conn?.requestRejection === "function") {
        return conn.requestRejection.call(conn, req) === undefined;
      }
      if (admitThroughProvider !== undefined) {
        return admitThroughProvider(req);
      }
      if (typeof conn?.admit === "function") {
        return admitted(conn.admit.call(conn, req));
      }
      return false;
    };

    const handleRoute = async (req, res) => {
      if (!fence(req) || !isValidSameOrigin(req)) {
        writeJson(res, 403, { ok: false, error: "Forbidden" });
        return;
      }

      const url = new URL(req.url || "/", "http://dsh.internal");
      const subPath = url.pathname.slice(API_PREFIX.length) || "/";

      try {
        if (req.method === "GET" && (subPath === "/state" || subPath === "/")) {
          const catalog = await getCatalogSnapshot();
          writeJson(res, 200, {
            ok: true,
            settings: currentSettings,
            catalog,
            defaults: {
              prompts: DEFAULT_PROMPTS,
              templates: PROMPT_TEMPLATES,
              translateTargets: Object.values(TRANSLATE_TARGETS),
              actions: ACTION_DEFS
            },
            runtime: getHelperRuntimeSnapshot()
          });
          return;
        }

        if (req.method === "GET" && subPath === "/models") {
          const catalog = await getCatalogSnapshot({ force: true });
          void pushModelsToHelper();
          writeJson(res, 200, { ok: true, catalog });
          return;
        }

        if (req.method === "POST" && subPath === "/settings") {
          const patch = await readJsonBody(req);
          const wasEnabled = currentSettings.enabled;
          currentSettings = saveSettings(patch, currentSettings);
          clearWarmedCall();

          if (!currentSettings.enabled) {
            stopHelper();
          } else if (!wasEnabled || !helperChild || helperChild.killed) {
            helperRestartCount = 0;
            await ensureHelperRunning();
            pushConfigToHelper();
            void pushModelsToHelper();
          } else {
            pushConfigToHelper();
            void pushModelsToHelper();
          }

          writeJson(res, 200, {
            ok: true,
            settings: currentSettings,
            runtime: getHelperRuntimeSnapshot()
          });
          return;
        }

        if (req.method === "POST" && subPath === "/theme") {
          const body = await readJsonBody(req);
          let mode = null;
          if (body.mode === "dark" || body.mode === "light" || body.mode === "system") {
            mode = body.mode;
          } else if (currentSettings.dshThemeMode !== "system") {
            if (body.resolvedDark === true) mode = "dark";
            else if (body.resolvedDark === false) mode = "light";
          }
          if (mode && currentSettings.dshThemeMode !== mode) {
            currentSettings = saveSettings({ dshThemeMode: mode }, currentSettings);
            pushConfigToHelper();
          }
          writeJson(res, 200, { ok: true, dshThemeMode: currentSettings.dshThemeMode });
          return;
        }

        if (req.method === "POST" && subPath === "/preview") {
          const body = await readJsonBody(req);
          const actionId = ACTION_IDS.includes(body.action) ? body.action : "translate";
          const samples = {
            translate: "Ephemeral design ensures every transient insight disappears without leaving a trace.",
            explain: "Zero-copy IPC over anonymous OS pipes with burn-after-reading memory cleanup",
            optimize: "帮我写一个代码审查助手，看看我的代码有没有问题"
          };
          const sampleText =
            typeof body.text === "string" && body.text.trim()
              ? body.text.trim().slice(0, 600)
              : samples[actionId];

          if (!currentSettings.enabled) {
            writeJson(res, 200, {
              ok: true,
              delivered: false,
              message: "请先开启「启用全局划词」后再预览弹窗"
            });
            return;
          }

          const started = await ensureHelperRunning();
          const delivered = started && sendToHelper({ type: "preview", action: actionId, text: sampleText });
          writeJson(res, 200, {
            ok: true,
            delivered,
            message: delivered
              ? "已弹出预览窗口，点击窗口外即可关闭（阅后即焚）"
              : helperError || "划词助手未运行（仅支持 Windows 桌面环境）"
          });
          return;
        }

        if (req.method === "POST" && subPath === "/restart") {
          const body = await readJsonBody(req);
          helperRestartCount = 0;
          if (!currentSettings.enabled) {
            stopHelper();
            writeJson(res, 200, { ok: true, runtime: getHelperRuntimeSnapshot() });
            return;
          }
          await ensureHelperRunning({ forceRebuild: Boolean(body.rebuild) });
          pushConfigToHelper();
          void pushModelsToHelper();
          writeJson(res, 200, { ok: true, runtime: getHelperRuntimeSnapshot() });
          return;
        }

        writeJson(res, 404, { ok: false, error: "Not found" });
      } catch (err) {
        const status = err && typeof err === "object" && err.status === 400 ? 400 : 500;
        writeJson(res, status, {
          ok: false,
          error: err instanceof Error ? err.message : String(err)
        });
      }
    };

    wctx.effect(
      () =>
        wctx.webServer.register({
          kind: "prefix",
          path: API_PREFIX,
          handler: handleRoute
        }),
      "dsh-select: api routes"
    );
  });
}
