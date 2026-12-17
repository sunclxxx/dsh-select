import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { EventEmitter } from "node:events";
import { PassThrough } from "node:stream";
import vm from "node:vm";

const tmpHome = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-test-"));
process.env.DSH_HOME = tmpHome;

const { DEFAULT_SETTINGS, getSettingsFilePath, loadSettings, sanitizeSettings, getRuntimeDir } = await import("../lib/defaults.js");
const {
  DEFAULT_PROMPTS,
  LEGACY_DEFAULT_PROMPTS,
  PROMPT_TEMPLATES,
  TRANSLATE_TARGETS,
  buildActionRequest,
  filterReasoningEfforts,
  findPromptTemplate,
  getEffectiveTemplates,
  getTemplatesForAction,
  inferTemplateId,
  isDefaultEffortEntry,
  normalizePromptLineEndings,
  pickFastestEffort
} = await import("../lib/prompts.js");
const { apply, buildLiveModelCatalog, resolveEffectiveRoute } = await import("../lib/index.js");

const cleanups = [];
try {
// ---- 1. Settings sanitization ----
const cleaned = sanitizeSettings({
  triggerMode: "ctrl",
  dshThemeMode: "dark",
  fontSize: 99, // invalid -> keep default
  minChars: 0, // invalid -> keep default
  maxChars: 4000,
  provider: "deepseek-official",
  model: "", // unpaired -> cleared
  excludedApps: "mstsc.exe, game.exe\nGAME.EXE",
  actions: {
    translate: { enabled: false },
    explain: { enabled: false },
    optimize: { enabled: false }
  }
});
assert.equal(cleaned.triggerMode, "ctrl");
assert.equal(cleaned.dshThemeMode, "dark");
assert.equal(cleaned.fontSize, DEFAULT_SETTINGS.fontSize);
assert.equal(cleaned.minChars, DEFAULT_SETTINGS.minChars);
assert.equal(cleaned.maxChars, 4000);
assert.equal(cleaned.provider, "");
assert.equal(cleaned.model, "");
assert.deepEqual(cleaned.excludedApps, ["mstsc.exe", "game.exe"]);
// At least one action stays enabled
assert.equal(cleaned.actions.translate.enabled, true);
assert.equal(cleaned.fastMode, true);

// Default effort strings are stripped even if explicitly supplied
assert.equal(sanitizeSettings({ reasoningEffort: "default" }).reasoningEffort, "");
assert.equal(sanitizeSettings({ reasoningEffort: "默认" }).reasoningEffort, "");
assert.deepEqual(
  filterReasoningEfforts([
    { id: "", name: "默认" },
    { id: "default", name: "Default" },
    { id: "high", name: "High" },
    { id: "low", name: "Low" },
    { id: "off", name: "Off" }
  ]).map((e) => e.id),
  ["high", "low", "off"]
);
assert.equal(
  pickFastestEffort([
    { id: "default", name: "默认" },
    { id: "high", name: "High" },
    { id: "low", name: "Low" },
    { id: "off", name: "Off" }
  ]),
  "off"
);

// Legacy v1 default prompts auto-upgrade cleanly; custom prompts are preserved
const upgraded = sanitizeSettings({ actions: { translate: { prompt: LEGACY_DEFAULT_PROMPTS.translate } } });
assert.equal(upgraded.actions.translate.prompt, DEFAULT_PROMPTS.translate);
const customFast = buildActionRequest(
  "explain",
  "closure",
  sanitizeSettings({ fastMode: true, actions: { explain: { prompt: "只用一句话解释。" } } })
);
assert.match(customFast.system, /只用一句话解释/);
assert.match(customFast.system, /过度思考/);

// ---- 2. Action prompt building ----
const trReq = buildActionRequest("translate", "  hello world  ", sanitizeSettings({ translateTarget: "ja" }));
assert.equal(trReq.userText, "hello world");
assert.match(trReq.system, /日本語/);

const optReq = buildActionRequest("optimize", "写个爬虫", sanitizeSettings({}));
assert.equal(optReq.userText, "写个爬虫");
assert.equal(optReq.system, DEFAULT_PROMPTS.optimize);

// ---- 3. Live multi-provider model catalog & route resolution ----
const llmCalls = [];
let prepareCallCount = 0;
let prepareBarrier = null;
const mockLlm = {
  listProviders() {
    return [
      { id: "deepseek-official", name: "DeepSeek" },
      { id: "workbuddy", name: "WorkBuddy" },
      { id: "broken-provider", name: "Broken" }
    ];
  },
  async listModels(providerId) {
    if (providerId === "deepseek-official") {
      return [
        { provider: providerId, id: "deepseek-chat", name: "DeepSeek Chat" },
        { provider: providerId, id: "deepseek-reasoner", name: "DeepSeek Reasoner" }
      ];
    }
    if (providerId === "workbuddy") {
      return [
        { provider: providerId, id: "claude-sonnet-4", name: "Claude Sonnet 4" },
        { provider: providerId, id: "hy4flash-free", name: "Hy4 flash" }
      ];
    }
    throw new Error("provider offline");
  },
  async resolveModelInfo(providerId, modelId) {
    if (modelId === "deepseek-reasoner") {
      return {
        provider: providerId,
        id: modelId,
        name: "DeepSeek Reasoner",
        reasoning: {
          efforts: [
            { id: "default", name: "默认" }, // upstream default entry MUST be stripped!
            { id: "off", name: "关闭" },
            { id: "low", name: "低" },
            { id: "high", name: "高" }
          ],
          defaultEffort: "high"
        }
      };
    }
    if (modelId === "hy4flash-free") {
      return {
        provider: providerId,
        id: modelId,
        name: "Hy4 flash",
        reasoning: {
          efforts: [{ id: "high", name: "High" }],
          defaultEffort: "high"
        }
      };
    }
    return { provider: providerId, id: modelId, name: modelId };
  },
  async prepareCall(config, signal, configure) {
    prepareCallCount += 1;
    if (prepareBarrier) await prepareBarrier;
    const modelInfo = await this.resolveModelInfo(config.provider, config.model);
    let proposed = { ...config };
    if (typeof configure === "function") {
      const { provider, model, ...controls } = config;
      proposed = { ...configure(controls, modelInfo), provider, model };
    }
    if (proposed.reasoningEffort === "unsupported-tier") {
      throw new Error("UNSUPPORTED_REASONING_EFFORT");
    }
    if (modelInfo.reasoning?.efforts?.length && proposed.reasoningEffort) {
      if (!modelInfo.reasoning.efforts.some((e) => e.id === proposed.reasoningEffort)) {
        throw new Error("UNSUPPORTED_REASONING_EFFORT");
      }
    }
    let dispatched = false;
    return {
      config: Object.freeze({ ...proposed }),
      stream(options) {
        // DSH's one-shot prepared handle rejects any control changed after configure.
        assert.equal(dispatched, false);
        dispatched = true;
        for (const key of ["provider", "model", "reasoningEffort", "maxTokens", "temperature", "stop"]) {
          assert.deepEqual(options[key], proposed[key], `Prepared control changed: ${key}`);
        }
        llmCalls.push(options);
        return (async function* () {
          const fixture = options.messages[0].content[0].text;
          if (fixture.startsWith("END_")) {
            const kind = fixture.slice(4);
            if (kind !== "stop") yield { type: "text-delta", text: "已有正文" };
            if (kind !== "disconnect") yield { type: "finish", reason: { kind } };
            return;
          }
          if (options.messages[0].content[0].text === "TRIGGER_ERROR") {
            yield {
              type: "finish",
              reason: { kind: "error", failure: { code: "AUTH", message: "API Key 无效" } }
            };
            return;
          }
          if (options.messages[0].content[0].text === "TRIGGER_SLOW") {
            yield { type: "reasoning-delta", index: 0, text: "thinking..." };
            await new Promise((resolve) => {
              const t = setTimeout(resolve, 4000);
              options.signal?.addEventListener("abort", () => {
                clearTimeout(t);
                resolve();
              }, { once: true });
            });
            if (options.signal?.aborted) {
              yield { type: "finish", reason: { kind: "aborted", failure: { code: "ABORTED", message: "aborted" } } };
              return;
            }
            yield { type: "text-delta", index: 1, text: "late" };
            yield { type: "finish", reason: { kind: "stop" } };
            return;
          }
          yield { type: "reasoning-delta", index: 0, text: "step1" };
          yield { type: "text-delta", index: 1, text: "你好，" };
          yield { type: "text-delta", index: 1, text: "世界" };
          yield { type: "finish", reason: { kind: "stop" } };
        })();
      }
    };
  }
};

const mockDefaultModel = {
  currentSelection() {
    return { provider: "deepseek-official", model: "deepseek-chat" };
  }
};

const catalog = await buildLiveModelCatalog(mockLlm, mockDefaultModel);
assert.equal(catalog.groups.length, 2);
assert.equal(catalog.failures.length, 1);
assert.equal(catalog.groups[0].models[1].reasoning.efforts.length, 3);
assert.deepEqual(catalog.defaultSelection, { provider: "deepseek-official", model: "deepseek-chat" });

// Route priority: action override -> plugin default -> DSH default -> fallback
const rDefault = await resolveEffectiveRoute("translate", sanitizeSettings({}), mockLlm, mockDefaultModel);
assert.equal(rDefault.provider, "deepseek-official");
assert.equal(rDefault.model, "deepseek-chat");

const rActionOverride = await resolveEffectiveRoute(
  "explain",
  sanitizeSettings({
    provider: "deepseek-official",
    model: "deepseek-reasoner",
    actions: { explain: { provider: "workbuddy", model: "claude-sonnet-4" } }
  }),
  mockLlm,
  mockDefaultModel
);
assert.equal(rActionOverride.provider, "workbuddy");
assert.equal(rActionOverride.model, "claude-sonnet-4");
await assert.rejects(resolveEffectiveRoute("explain", sanitizeSettings({}), mockLlm, mockDefaultModel,
  { provider: "removed-provider", model: "chosen-model" }), /removed-provider/);
const unlisted = await resolveEffectiveRoute("translate", sanitizeSettings({}), mockLlm, mockDefaultModel,
  { provider: "workbuddy", model: "custom-unlisted-id" });
assert.equal(unlisted.model, "custom-unlisted-id");

let activeLookups = 0, peakLookups = 0;
const largeCatalog = await buildLiveModelCatalog({
  listProviders: () => [{ id: "many" }],
  listModels: async () => Array.from({ length: 32 }, (_, i) => ({ id: String(i) })),
  async resolveModelInfo() {
    peakLookups = Math.max(peakLookups, ++activeLookups);
    await new Promise(setImmediate);
    activeLookups--;
    return {};
  }
});
assert.equal(largeCatalog.groups[0].models.length, 32);
assert.equal(peakLookups, 6);

// One stalled provider or optional reasoning lookup must not block healthy routes.
let lateList, lateInfo, metadataSignal;
const stalledCatalog = {
  listProviders: () => [{ id: "offline" }, { id: "online" }],
  listModels: (id) => id === "offline"
    ? new Promise((resolve) => { lateList = resolve; })
    : [{ id: "a" }, { id: "b" }],
  resolveModelInfo(_provider, model, signal) {
    metadataSignal = signal;
    return model === "a" ? new Promise((resolve) => { lateInfo = resolve; })
      : { reasoning: { efforts: [{ id: "low" }] } };
  }
};
const partial = await buildLiveModelCatalog(stalledCatalog, null, undefined, 25);
assert.equal(metadataSignal.aborted, true);
assert.deepEqual(partial.groups.map((group) => group.id), ["online"]);
assert.match(partial.failures[0].message, /超时/);
assert.equal(partial.groups[0].models[1].reasoning.efforts[0].id, "low");
const snapshot = structuredClone(partial);
lateList([{ id: "late" }]);
lateInfo({ reasoning: { efforts: [{ id: "high" }] } });
await new Promise(setImmediate);
assert.deepEqual(partial, snapshot, "late results must not mutate the published catalog");
const cancelled = new AbortController();
const pendingCatalog = buildLiveModelCatalog(stalledCatalog, null, cancelled.signal);
cancelled.abort();
await assert.rejects(pendingCatalog, { name: "AbortError" });
const firstAvailable = await resolveEffectiveRoute("translate", {}, {
  listProviders: () => [{ id: "unavailable" }, { id: "first" }, { id: "second" }],
  async listModels(provider) {
    if (provider === "unavailable") throw new Error("offline");
    if (provider === "first") await new Promise(setImmediate);
    return [{ id: "text" }];
  }
}, null);
assert.equal(firstAvailable.provider, "first", "startup fallback respects DSH provider order");

// ---- 4. Full Host Plugin + Mock Helper Pipe Streaming + Burn-After-Reading ----
const helperSentLines = [];
let mockHelperChild = null;
let spawnCount = 0;
let shutdownBarrier = null;
let failNextSpawn = false;

function createMockChild() {
  spawnCount += 1;
  const child = new EventEmitter();
  child.pid = 40000 + spawnCount;
  child.killed = false;
  child.stdin = new PassThrough();
  child.stdout = new PassThrough();
  child.stderr = new PassThrough();
  child.kill = () => {
    child.killed = true;
    child.emit("exit", 0);
  };
  let buf = "";
  child.stdin.on("data", (chunk) => {
    buf += chunk.toString("utf8");
    let nl;
    while ((nl = buf.indexOf("\n")) >= 0) {
      const line = buf.slice(0, nl).trim();
      buf = buf.slice(nl + 1);
      if (!line) continue;
      const parsed = JSON.parse(line);
      helperSentLines.push(parsed);
      if (parsed.type === "shutdown") {
        if (shutdownBarrier) shutdownBarrier.then(child.kill);
        else child.kill();
      }
    }
  });
  mockHelperChild = child;
  if (failNextSpawn) {
    failNextSpawn = false;
    child.pid = undefined;
    setImmediate(() => {
      child.emit("error", new Error("fixture spawn failed"));
      child.emit("close", -1);
    });
  } else {
    setImmediate(() => child.stdout.write(JSON.stringify({ type: "ready", pid: child.pid }) + "\n"));
  }
  return child;
}

let registeredRoute = null;
let allowAuth = true;
let mockThemePref = "system";
const settingsListeners = {};

let trayDescriptor;
const mockCtx = {
  on(event, fn) {
    if (event === "desktop/tray-controls") fn(entry => { trayDescriptor = entry; });
    return () => {};
  },
  fiber: {},
  effect(fn) {
    const res = fn();
    if (typeof res === "function") cleanups.push(res);
    return () => {};
  },
  inject(deps, cb) {
    if (deps.includes("llm")) {
      cb({ llm: mockLlm, effect: () => () => {} });
    }
    if (deps.includes("agentDefaultModel")) {
      cb({ agentDefaultModel: mockDefaultModel, effect: () => () => {} });
    }
    if (deps.includes("settings")) {
      cb({
        settings: {
          configure: () => () => {},
          describe: () => [{ ns: "ui-theme", value: { preference: mockThemePref } }]
        },
        on(evt, fn) {
          if (!settingsListeners[evt]) settingsListeners[evt] = [];
          settingsListeners[evt].push(fn);
          return () => {};
        }
      });
    }
    if (deps.includes("webServer")) {
      cb({
        connection: {
          admit: () => (allowAuth ? {} : { rejection: "unauthorized" })
        },
        webServer: {
          register(route) {
            registeredRoute = route;
            return () => {};
          }
        },
        effect(fn) {
          fn();
          return () => {};
        },
        inject() {}
      });
    }
  }
};

apply(mockCtx, { spawnHelper: createMockChild, requestIdleMs: 250 });
await new Promise((r) => setTimeout(r, 30));
assert.equal(trayDescriptor, undefined, "no secondary tray switch for global selection");
assert.equal(spawnCount, 1, "one helper per active plugin");
assert.ok(registeredRoute && registeredRoute.path === "/dsh-select/api");
assert.ok(mockHelperChild, "Helper process should auto-start when enabled");

// Helper announces ready -> host syncs config AND live models
const readyConfig = helperSentLines.find((m) => m.type === "config");
const readyModels = helperSentLines.find((m) => m.type === "models");
assert.ok(readyConfig && readyConfig.actions.length === 3);
assert.ok(readyConfig.actionConfigs && readyConfig.actionConfigs.translate && readyConfig.defaultPrompts);
assert.equal(readyConfig.fastMode, true);
assert.ok(!Object.hasOwn(readyConfig, "enabled"), "no second enable flag on the native pipe");
assert.ok(readyModels && readyModels.catalog.groups.length === 2);
// Ensure upstream "default" reasoning effort was stripped in pushed catalog
const pushedReasoner = readyModels.catalog.groups[0].models.find((m) => m.id === "deepseek-reasoner");
assert.deepEqual(pushedReasoner.reasoning.efforts.map((e) => e.id), ["off", "low", "high"]);

// One-time ("仅本次") model & reasoning effort override must NOT change saved DSH settings
mockHelperChild.stdout.write(
  `${JSON.stringify({
    type: "run",
    requestId: "req-onetime",
    action: "explain",
    text: "one-time model test",
    override: { provider: "deepseek-official", model: "deepseek-reasoner", reasoningEffort: "low" }
  })}\n`
);
await new Promise((r) => setTimeout(r, 45));
assert.equal(llmCalls.at(-1).provider, "deepseek-official");
assert.equal(llmCalls.at(-1).model, "deepseek-reasoner");
assert.equal(llmCalls.at(-1).reasoningEffort, "low");
// Reasoning active ("low") -> NEVER cap maxTokens so chain-of-thought cannot truncate output
assert.equal(llmCalls.at(-1).maxTokens, undefined);
assert.equal(loadSettings().provider, "");
assert.equal(loadSettings().model, "");

// Unset effort on reasoning model automatically selects fastest tier ("off") + safe fast maxTokens
mockHelperChild.stdout.write(
  `${JSON.stringify({
    type: "run",
    requestId: "req-fast-effort",
    action: "translate",
    text: "hello world",
    override: { provider: "deepseek-official", model: "deepseek-reasoner", reasoningEffort: "" }
  })}\n`
);
await new Promise((r) => setTimeout(r, 45));
assert.equal(llmCalls.at(-1).reasoningEffort, "off");
assert.ok(typeof llmCalls.at(-1).maxTokens === "number" && llmCalls.at(-1).maxTokens >= 512);

// Forced-high model (like hy4flash-free) resolves "high" in ONE prepareCall even if "off" was requested
const beforePrepCount = prepareCallCount;
mockHelperChild.stdout.write(
  `${JSON.stringify({
    type: "run",
    requestId: "req-forced-high",
    action: "translate",
    text: "quick test",
    override: { provider: "workbuddy", model: "hy4flash-free", reasoningEffort: "off" }
  })}\n`
);
await new Promise((r) => setTimeout(r, 45));
assert.equal(prepareCallCount - beforePrepCount, 1, "Must resolve forced-high in a single prepareCall without retry");
assert.equal(llmCalls.at(-1).reasoningEffort, "high");
assert.equal(llmCalls.at(-1).maxTokens, undefined);

// Zero-text route pre-warm ("warm") hits cache on subsequent "run" (0 extra prepareCall)
const beforeWarmPrep = prepareCallCount;
const beforeWarmStream = llmCalls.length;
mockHelperChild.stdout.write(`${JSON.stringify({ type: "warm" })}\n`);
await new Promise((r) => setTimeout(r, 35));
assert.equal(prepareCallCount, beforeWarmPrep + 1);
assert.equal(llmCalls.length, beforeWarmStream, "warm must never invoke stream()");
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "run", requestId: "req-warm-hit", action: "translate", text: "warm cache" })}\n`
);
await new Promise((r) => setTimeout(r, 45));
assert.equal(prepareCallCount, beforeWarmPrep + 1, "run must consume pre-warmed prepareCall handle");
assert.equal(llmCalls.length, beforeWarmStream + 1);

// A short selection's prepared cap cannot be reused for a longer translation.
mockHelperChild.stdout.write(JSON.stringify({ type: "warm", textLength: 5 }) + "\n");
await new Promise(setImmediate);
const beforeLongRun = prepareCallCount;
mockHelperChild.stdout.write(JSON.stringify({ type: "run", action: "translate", requestId: "req-long", text: "长".repeat(5000) }) + "\n");
await new Promise(setImmediate);
assert.equal(prepareCallCount, beforeLongRun + 1);
assert.equal(llmCalls.at(-1).maxTokens, undefined);

// Clicking before preparation finishes reuses the same one-shot handle.
let finishPreparing;
prepareBarrier = new Promise((resolve) => { finishPreparing = resolve; });
const beforeEarlyClick = prepareCallCount;
mockHelperChild.stdout.write(JSON.stringify({ type: "warm", textLength: 300 }) + "\n");
mockHelperChild.stdout.write(JSON.stringify({ type: "run", action: "translate", requestId: "early-click", text: "x".repeat(300) }) + "\n");
await new Promise(setImmediate);
assert.equal(prepareCallCount, beforeEarlyClick + 1, "an early click claims the in-flight warmup");
finishPreparing();
prepareBarrier = null;
await new Promise(setImmediate);
assert.equal(helperSentLines.at(-1).requestId, "early-click");
assert.equal(helperSentLines.at(-1).type, "done");

// Native SettingsWindowForm direct updateSettings + preview over stdio (no DSH frontend required)
mockHelperChild.stdout.write(
  `${JSON.stringify({
    type: "updateSettings",
    patch: {
      triggerMode: "alt",
      translateTarget: "en",
      fontSize: 14,
      fastMode: false,
      excludedApps: "mstsc.exe, custom.exe",
      actions: { optimize: { enabled: false } }
    }
  })}\n`
);
await new Promise((r) => setTimeout(r, 45));
const nativeSaved = loadSettings();
assert.equal(nativeSaved.triggerMode, "alt");
assert.equal(nativeSaved.translateTarget, "en");
assert.equal(nativeSaved.fontSize, 14);
assert.equal(nativeSaved.fastMode, false);
assert.deepEqual(nativeSaved.excludedApps, ["mstsc.exe", "custom.exe"]);
assert.equal(nativeSaved.actions.optimize.enabled, false);
const beforeDisabledRun = llmCalls.length;
mockHelperChild.stdout.write(JSON.stringify({ type: "run", action: "optimize", requestId: "req-disabled", text: "sample" }) + "\n");
await new Promise(setImmediate);
assert.equal(llmCalls.length, beforeDisabledRun);
assert.match(helperSentLines.at(-1).message, /未启用/);
mockHelperChild.stdout.write(`${JSON.stringify({ type: "preview", action: "explain" })}\n`);
await new Promise((r) => setTimeout(r, 30));
assert.equal(helperSentLines.at(-1).type, "preview");
assert.equal(helperSentLines.at(-1).action, "explain");
// Restore defaults for downstream tests
mockHelperChild.stdout.write(
  `${JSON.stringify({
    type: "updateSettings",
    patch: { triggerMode: "auto", translateTarget: "auto", fontSize: 13, fastMode: true, actions: { optimize: { enabled: true } } }
  })}\n`
);
await new Promise((r) => setTimeout(r, 35));

// Next normal run without override reverts automatically back to DSH default model
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "run", requestId: "req-after-onetime", action: "explain", text: "back to default" })}\n`
);
await new Promise((r) => setTimeout(r, 45));
assert.equal(llmCalls.at(-1).provider, "deepseek-official");
assert.equal(llmCalls.at(-1).model, "deepseek-chat");

// Unchecked "仅本次" sends updateModel -> persists permanently to settings.json
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "updateModel", provider: "workbuddy", model: "claude-sonnet-4", reasoningEffort: "" })}\n`
);
await new Promise((r) => setTimeout(r, 40));
assert.equal(loadSettings().provider, "workbuddy");
assert.equal(loadSettings().model, "claude-sonnet-4");

// Reset back to default before remaining assertions
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "updateModel", provider: "", model: "", reasoningEffort: "" })}\n`
);
await new Promise((r) => setTimeout(r, 40));
assert.equal(loadSettings().provider, "");
assert.equal(loadSettings().model, "");

// Helper triggers an ephemeral translate request
const secretPhrase = "TOP_SECRET_EPHEMERAL_TEXT_9981";
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "run", requestId: "req-1", action: "translate", text: secretPhrase })}\n`
);
await new Promise((r) => setTimeout(r, 50));

const req1Msgs = helperSentLines.filter((m) => m.requestId === "req-1");
assert.equal(req1Msgs[0].type, "reasoning");
assert.equal(req1Msgs[1].type, "delta");
assert.equal(req1Msgs[1].text, "你好，");
assert.equal(req1Msgs[2].type, "delta");
assert.equal(req1Msgs[2].text, "世界");
assert.equal(req1Msgs[3].type, "done");

// Verify NO sessionId was passed to llm adapter
assert.equal(llmCalls.at(-1).sessionId, undefined);

// Verify error handling
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "run", requestId: "req-err", action: "explain", text: "TRIGGER_ERROR" })}\n`
);
await new Promise((r) => setTimeout(r, 40));
const errMsg = helperSentLines.find((m) => m.requestId === "req-err" && m.type === "error");
assert.ok(errMsg && errMsg.message.includes("API Key"));
for (const [ending, expected] of [["stop", /没有返回正文/], ["max-tokens", /上限/], ["aborted", /中止/], ["content-filter", /未完整/], ["disconnect", /完成前结束/]]) {
  const requestId = "req-end-" + ending;
  mockHelperChild.stdout.write(JSON.stringify({ type: "run", requestId, action: "translate", text: "END_" + ending }) + "\n");
  await new Promise(setImmediate);
  const frames = helperSentLines.filter((m) => m.requestId === requestId);
  assert.equal(frames.at(-1).type, "error");
  assert.match(frames.at(-1).message, expected);
  assert.equal(frames.some((m) => m.type === "done"), false);
}

// Verify mid-stream cancel aborts AbortSignal immediately
mockHelperChild.stdout.write(
  `${JSON.stringify({ type: "run", requestId: "req-cancel", action: "explain", text: "TRIGGER_SLOW" })}\n`
);
await new Promise((r) => setTimeout(r, 40));
const slowCall = llmCalls.at(-1);
assert.equal(slowCall.signal.aborted, false);
mockHelperChild.stdout.write(`${JSON.stringify({ type: "cancel", requestId: "req-cancel" })}\n`);
await new Promise((r) => setTimeout(r, 40));
assert.equal(slowCall.signal.aborted, true);
mockHelperChild.stdout.write(JSON.stringify({ type: "run", requestId: "req-timeout", action: "translate", text: "TRIGGER_SLOW" }) + "\n");
await new Promise((resolve) => setTimeout(resolve, 330));
assert.equal(llmCalls.at(-1).signal.aborted, true);
const timeoutFrames = helperSentLines.filter((m) => m.requestId === "req-timeout");
assert.deepEqual(timeoutFrames.map((m) => m.type), ["reasoning", "error"]);
assert.match(timeoutFrames.at(-1).message, /未响应/);
assert.ok(!helperSentLines.some((m) => m.requestId === "req-cancel" && m.type === "error"));

// ---- 5. HTTP API routes & Auth Fence ----
async function invokeApi(method, subPath, bodyObj, options = {}) {
  const req = new EventEmitter();
  req.method = method;
  req.url = `/dsh-select/api${subPath}`;
  req.headers = options.headers || {};
  let statusCode = 0;
  let rawOut = "";
  const res = {
    writeHead(code) { statusCode = code; },
    end(chunk) { rawOut += chunk || ""; }
  };
  const promise = registeredRoute.handler(req, res);
  if (options.rawBody !== undefined) {
    req.emit("data", Buffer.from(options.rawBody, "utf8"));
  } else if (bodyObj !== undefined) {
    req.emit("data", Buffer.from(JSON.stringify(bodyObj), "utf8"));
  }
  req.emit("end");
  await promise;
  return { status: statusCode, data: JSON.parse(rawOut) };
}

allowAuth = false;
const denied = await invokeApi("GET", "/state");
assert.equal(denied.status, 403);
assert.equal((await invokeApi("GET", "/runtime")).status, 403);
allowAuth = true;

const stateRes = await invokeApi("GET", "/state");
assert.equal(stateRes.status, 200);
assert.equal(stateRes.data.catalog.groups.length, 2);
assert.equal(stateRes.data.runtime.helperRunning, true);
mockHelperChild.stdout.write(JSON.stringify({ type: "selectionStatus", route: "document" }) + "\n");
mockHelperChild.stdout.write(JSON.stringify({ type: "selectionStatus", route: "arbitrary selection content" }) + "\n");
assert.equal((await invokeApi("GET", "/state")).data.runtime.selectionRoute, "document");

// Theme sync preserves "system" against bare resolvedDark fallback
const keepSys = await invokeApi("POST", "/theme", { resolvedDark: false });
assert.equal(keepSys.data.dshThemeMode, "system");
const setDark = await invokeApi("POST", "/theme", { mode: "dark" });
assert.equal(setDark.data.dshThemeMode, "dark");
assert.equal(helperSentLines.at(-1).dshThemeMode, "dark");

// Preview action sends preview message to helper
const prevRes = await invokeApi("POST", "/preview", { action: "optimize" });
assert.equal(prevRes.status, 200);
assert.equal(prevRes.data.delivered, true);
assert.equal(helperSentLines.at(-1).type, "preview");
assert.equal(helperSentLines.at(-1).action, "optimize");

// Changing models or sending a stale master switch cannot change the plugin lifecycle.
const saveRes = await invokeApi("POST", "/settings", {
  provider: "workbuddy",
  model: "claude-sonnet-4"
});
assert.equal(saveRes.status, 200);
assert.equal(loadSettings().provider, "workbuddy");
assert.equal(loadSettings().model, "claude-sonnet-4");

const activeHelper = mockHelperChild;
for (const enabled of [false, true]) {
  const legacy = await invokeApi("POST", "/settings", { enabled, translateTarget: "ja" });
  assert.equal(legacy.data.runtime.helperReady, true);
  assert.equal(legacy.data.settings.translateTarget, "ja");
  assert.ok(!Object.hasOwn(legacy.data.settings, "enabled"));
  assert.ok(!Object.hasOwn(JSON.parse(fs.readFileSync(getSettingsFilePath(), "utf8")), "enabled"));
  assert.equal(mockHelperChild, activeHelper);
}
mockHelperChild.stdout.write(JSON.stringify({ type: "updateSettings", patch: { enabled: false, translateTarget: "auto" } }) + "\n");
await new Promise(setImmediate);
assert.equal(loadSettings().translateTarget, "auto");
assert.equal(activeHelper.killed, false);
assert.equal((await invokeApi("POST", "/preview", { action: "translate" })).data.delivered, true);
const beforeRestart = mockHelperChild;
let finishShutdown;
shutdownBarrier = new Promise((resolve) => { finishShutdown = resolve; });
const restarting = invokeApi("POST", "/restart", { rebuild: false });
await new Promise(setImmediate);
assert.equal(mockHelperChild, beforeRestart, "must await old process exit before taking its mutex");
const beforeStaleRun = llmCalls.length;
beforeRestart.stdout.write(JSON.stringify({ type: "run", requestId: "stale", action: "translate", text: "stale" }) + "\n");
finishShutdown();
shutdownBarrier = null;
const newRuntime = (await restarting).data.runtime;
assert.equal(newRuntime.helperReady, true);
assert.notEqual(newRuntime.helperPid, beforeRestart.pid);
assert.equal(llmCalls.length, beforeStaleRun, "old helper cannot start new calls");
failNextSpawn = true;
const failedRestart = await invokeApi("POST", "/restart", {});
assert.equal(failedRestart.status, 503);
assert.match(failedRestart.data.error, /fixture spawn failed/);
const recovered = await invokeApi("POST", "/restart", {});
assert.equal(recovered.data.runtime.helperReady, true);

// ---- 6. Burn-After-Reading Disk Audit ----
const runtimeDir = getRuntimeDir();
const files = fs.existsSync(runtimeDir) ? fs.readdirSync(runtimeDir) : [];
for (const f of files) {
  const full = path.join(runtimeDir, f);
  if (fs.statSync(full).isFile()) {
    const content = fs.readFileSync(full, "utf8");
    assert.ok(!content.includes(secretPhrase), `Selected text leaked into ${f}!`);
    assert.ok(!content.includes("你好，"), `AI result leaked into ${f}!`);
  }
}

// ---- 7. Client UI Module Slot Registration Smoke Test ----
const clientCode = fs.readFileSync(new URL("../lib/client.js", import.meta.url), "utf8");
let loadedModule = null;
const registeredSlots = [];
const sandbox = {
  window: {
    __ModuleLoader__: {
      load(def) {
        loadedModule = def;
      }
    }
  },
  document: {
    documentElement: { lang: "zh-CN", dataset: {}, classList: { contains: () => false } },
    body: { hasAttribute: () => false, getAttribute: () => null },
    getElementById: () => null,
    createElement: () => ({}),
    head: { appendChild: () => {} }
  },
  navigator: { language: "zh-CN" },
  MutationObserver: class {
    observe() {}
    disconnect() {}
  },
  fetch: async () => ({ ok: true, json: async () => ({ ok: true }) })
};
vm.runInNewContext(clientCode, sandbox);
assert.ok(loadedModule && loadedModule.id === "dsh-select");
const clientExports = loadedModule.factory((mod) => {
  if (mod === "react") {
    return {
      createElement: () => null,
      useState: (v) => [v, () => {}],
      useEffect: () => {},
      useCallback: (fn) => fn,
      useRef: (v) => ({ current: v })
    };
  }
  throw new Error(`Unexpected require: ${mod}`);
});
clientExports.apply({
  inject() {},
  on() {},
  effect() {},
  slots: {
    inject(name, cb) { cb(); },
    register(meta, component) {
      registeredSlots.push({ meta, component });
      return () => {};
    }
  }
});
assert.equal(registeredSlots.length, 2);
assert.equal(registeredSlots[0].meta.name, "settings.section.icon");
assert.equal(registeredSlots[0].meta.id, "dsh-select");
assert.equal(registeredSlots[1].meta.name, "settings.section");
assert.equal(registeredSlots[1].meta.id, "dsh-select");

// ---- 8. Scenario Prompt Templates, CRLF Normalization & Inference ----
for (const actionId of ["translate", "explain", "optimize"]) {
  const list = PROMPT_TEMPLATES[actionId];
  assert.ok(Array.isArray(list) && list.length >= 5, `${actionId} must have >= 5 templates`);
  assert.equal(list[0].id, "general", `${actionId} index 0 must be general`);
  assert.equal(DEFAULT_PROMPTS[actionId], list[0].prompt);
  assert.deepEqual(getTemplatesForAction(actionId), list);
  for (const tpl of list) {
    assert.ok(tpl.id && tpl.labelZh && tpl.labelEn && tpl.descZh && tpl.descEn && tpl.prompt);
    assert.ok(!tpl.prompt.includes("\r"), `${actionId}/${tpl.id} prompt must be LF-normalized`);
    assert.equal(findPromptTemplate(actionId, tpl.id), tpl);
    assert.equal(inferTemplateId(actionId, tpl.prompt), tpl.id);
    if (actionId === "translate") {
      assert.ok(tpl.prompt.includes("{{TARGET_RULE}}"), `translate/${tpl.id} must include {{TARGET_RULE}}`);
    }
  }
}
// Scenario coverage assertions across actions
assert.ok(findPromptTemplate("translate", "tech") && findPromptTemplate("translate", "academic") && findPromptTemplate("translate", "office") && findPromptTemplate("translate", "ui"));
assert.ok(findPromptTemplate("explain", "tech") && findPromptTemplate("explain", "academic") && findPromptTemplate("explain", "office") && findPromptTemplate("explain", "ai_prompt"));
assert.ok(findPromptTemplate("optimize", "ai_eng") && findPromptTemplate("optimize", "coding") && findPromptTemplate("optimize", "academic") && findPromptTemplate("optimize", "office"));
assert.deepEqual(getTemplatesForAction("unknown-action"), []);
assert.equal(findPromptTemplate("translate", "nonexistent"), null);
assert.equal(findPromptTemplate("translate", "  "), null);

// CRLF / CR normalization & inferTemplateId
assert.equal(normalizePromptLineEndings("  line1\r\nline2\rline3  "), "line1\nline2\nline3");
assert.equal(normalizePromptLineEndings(null), "");
const techExplainCrlf = findPromptTemplate("explain", "tech").prompt.replace(/\n/g, "\r\n");
assert.equal(inferTemplateId("explain", `  ${techExplainCrlf}  `), "tech");
const legacyOptCrlf = LEGACY_DEFAULT_PROMPTS.optimize.replace(/\n/g, "\r\n");
assert.equal(inferTemplateId("optimize", legacyOptCrlf), "general");
assert.equal(inferTemplateId("translate", "   "), "general");
assert.equal(inferTemplateId("explain", "完全自定义的提示词"), "custom");

// ---- 9. buildActionRequest Built-in vs Custom Fast Mode & CRLF ----
const builtInTechTranslate = buildActionRequest(
  "translate",
  "const x = 1;",
  sanitizeSettings({
    fastMode: true,
    translateTarget: "en",
    actions: { translate: { templateId: "tech", prompt: findPromptTemplate("translate", "tech").prompt.replace(/\n/g, "\r\n") } }
  })
);
assert.ok(!builtInTechTranslate.system.includes("{{TARGET_RULE}}"));
assert.match(builtInTechTranslate.system, /idiomatic English/);
assert.ok(!builtInTechTranslate.system.includes("过度思考"), "Built-in scenario template must NOT get redundant FAST_MODE_SUFFIX");

const builtInCodingOpt = buildActionRequest(
  "optimize",
  "写个登录页",
  sanitizeSettings({ fastMode: true, actions: { optimize: { templateId: "coding" } } })
);
assert.equal(builtInCodingOpt.system, findPromptTemplate("optimize", "coding").prompt);
assert.ok(!builtInCodingOpt.system.includes("过度思考"));

const customFastDisabled = buildActionRequest(
  "explain",
  "foo",
  sanitizeSettings({ fastMode: false, actions: { explain: { prompt: "自定义解释\r\n第二行" } } })
);
assert.equal(customFastDisabled.system, "自定义解释\n第二行");
assert.ok(!customFastDisabled.system.includes("过度思考"));

const customAlreadyFast = buildActionRequest(
  "explain",
  "foo",
  sanitizeSettings({ fastMode: true, actions: { explain: { prompt: "禁止过度思考，直接回答。" } } })
);
assert.equal(customAlreadyFast.system, "禁止过度思考，直接回答。");

const emptyPromptWithTpl = buildActionRequest("explain", "foo", {
  fastMode: true,
  actions: { explain: { templateId: "academic", prompt: "" } }
});
assert.equal(emptyPromptWithTpl.system, findPromptTemplate("explain", "academic").prompt);

// ---- 10. sanitizeSettings / sanitizeActionEntry Precedence & Legacy Migration ----
// Case A: hasPrompt === true
const caseAEmptyValidTpl = sanitizeSettings({
  actions: { translate: { templateId: "academic", prompt: "  \r\n  " } }
});
assert.equal(caseAEmptyValidTpl.actions.translate.templateId, "academic");
assert.equal(caseAEmptyValidTpl.actions.translate.prompt, findPromptTemplate("translate", "academic").prompt);

const caseAEmptyInvalidTpl = sanitizeSettings({
  actions: { translate: { templateId: "bogus-id", prompt: "" } }
});
assert.equal(caseAEmptyInvalidTpl.actions.translate.templateId, "general");
assert.equal(caseAEmptyInvalidTpl.actions.translate.prompt, DEFAULT_PROMPTS.translate);

const caseALegacyCrlf = sanitizeSettings({
  actions: { explain: { templateId: "custom", prompt: LEGACY_DEFAULT_PROMPTS.explain.replace(/\n/g, "\r\n") } }
});
assert.equal(caseALegacyCrlf.actions.explain.templateId, "general");
assert.equal(caseALegacyCrlf.actions.explain.prompt, DEFAULT_PROMPTS.explain);

const caseACustomWithStaleTplId = sanitizeSettings({
  actions: { optimize: { templateId: "coding", prompt: "我的定制提示词\r\n请分点作答" } }
});
assert.equal(caseACustomWithStaleTplId.actions.optimize.templateId, "custom");
assert.equal(caseACustomWithStaleTplId.actions.optimize.prompt, "我的定制提示词\n请分点作答");

const caseACrlfBuiltIn = sanitizeSettings({
  actions: { optimize: { prompt: findPromptTemplate("optimize", "ai_eng").prompt.replace(/\n/g, "\r\n") } }
});
assert.equal(caseACrlfBuiltIn.actions.optimize.templateId, "ai_eng");
assert.equal(caseACrlfBuiltIn.actions.optimize.prompt, findPromptTemplate("optimize", "ai_eng").prompt);

// Case B: hasPrompt === false (prompt omitted)
const caseBValidTpl = sanitizeSettings({
  actions: { explain: { templateId: "ai_prompt" } }
});
assert.equal(caseBValidTpl.actions.explain.templateId, "ai_prompt");
assert.equal(caseBValidTpl.actions.explain.prompt, findPromptTemplate("explain", "ai_prompt").prompt);

const caseBCustomBase = sanitizeSettings({
  actions: { explain: { prompt: "保留我的自定义模板" } }
});
const caseBCustomKeep = sanitizeSettings(
  { actions: { explain: { templateId: "custom" } } },
  caseBCustomBase
);
assert.equal(caseBCustomKeep.actions.explain.templateId, "custom");
assert.equal(caseBCustomKeep.actions.explain.prompt, "保留我的自定义模板");

const caseBInvalidTplNeverPersists = sanitizeSettings(
  { actions: { explain: { templateId: "invalid-template-xyz" } } },
  caseBCustomBase
);
assert.equal(caseBInvalidTplNeverPersists.actions.explain.templateId, "custom");
assert.equal(caseBInvalidTplNeverPersists.actions.explain.prompt, "保留我的自定义模板");

// Legacy settings.json on disk without templateId migrates cleanly via loadSettings()
const legacyDiskSettings = {
  triggerMode: "auto",
  actions: {
    translate: { enabled: true, prompt: LEGACY_DEFAULT_PROMPTS.translate.replace(/\n/g, "\r\n") },
    explain: { enabled: true, prompt: findPromptTemplate("explain", "office").prompt },
    optimize: { enabled: true, prompt: "旧版自定义优化提示词" }
  }
};
fs.mkdirSync(getRuntimeDir(), { recursive: true });
fs.writeFileSync(getSettingsFilePath(), JSON.stringify(legacyDiskSettings, null, 2), "utf8");
const migrated = loadSettings();
assert.equal(migrated.actions.translate.templateId, "general");
assert.equal(migrated.actions.translate.prompt, DEFAULT_PROMPTS.translate);
assert.equal(migrated.actions.explain.templateId, "office");
assert.equal(migrated.actions.optimize.templateId, "custom");
assert.equal(migrated.actions.optimize.prompt, "旧版自定义优化提示词");

// ---- 11. Strict Reasoning Effort Exclusion ----
for (const bad of ["", "  ", "default", "DEFAULT", "默认", "auto", "Automatic", "自动", "model default", "Model Default", "跟随模型默认"]) {
  assert.equal(isDefaultEffortEntry(bad), true, `${JSON.stringify(bad)} must be treated as default effort`);
  assert.equal(isDefaultEffortEntry({ id: bad, name: "High" }), true);
  assert.equal(isDefaultEffortEntry({ id: "low", name: bad.trim() === "" ? "Low" : bad }), bad.trim() === "" ? false : true);
  assert.equal(sanitizeSettings({ reasoningEffort: bad }).reasoningEffort, "");
  assert.equal(
    sanitizeSettings({ actions: { translate: { provider: "p", model: "m", reasoningEffort: bad } } }).actions.translate.reasoningEffort,
    ""
  );
}
const filteredEfforts = filterReasoningEfforts([
  { id: "", name: "Empty" },
  { id: "default", name: "Default" },
  { id: "默认", name: "默认" },
  { id: "model default", name: "Model Default" },
  { id: "跟随模型默认", name: "跟随模型默认" },
  { id: "x", name: "model default" },
  { id: "y", name: "跟随模型默认" },
  { id: "off", name: "Off" },
  { id: "LOW", name: "Low" },
  { id: "low", name: "Duplicate Low" },
  { id: "high", name: "High" }
]);
assert.deepEqual(filteredEfforts.map((e) => e.id), ["off", "LOW", "high"]);

// ---- 12. Host Config Payload & HTTP API State/Template Persistence ----
const stateWithTemplates = await invokeApi("GET", "/state");
assert.equal(stateWithTemplates.status, 200);
assert.ok(stateWithTemplates.data.defaults.templates);
assert.equal(stateWithTemplates.data.defaults.templates.translate.length, PROMPT_TEMPLATES.translate.length);
assert.equal(stateWithTemplates.data.settings.actions.translate.templateId, "general");
for (const grp of stateWithTemplates.data.catalog.groups) {
  for (const mod of grp.models) {
    for (const ef of mod.reasoning?.efforts || []) {
      assert.equal(isDefaultEffortEntry(ef), false, `Catalog /state leaked default effort: ${JSON.stringify(ef)}`);
    }
  }
}

const switchTplRes = await invokeApi("POST", "/settings", {
  actions: {
    explain: { templateId: "tech" },
    optimize: { templateId: "bogus_tpl", prompt: "用户自定义\r\n两行提示词" }
  }
});
assert.equal(switchTplRes.status, 200);
assert.equal(switchTplRes.data.settings.actions.explain.templateId, "tech");
assert.equal(switchTplRes.data.settings.actions.explain.prompt, findPromptTemplate("explain", "tech").prompt);
assert.equal(switchTplRes.data.settings.actions.optimize.templateId, "custom");
assert.equal(switchTplRes.data.settings.actions.optimize.prompt, "用户自定义\n两行提示词");
assert.equal(loadSettings().actions.explain.templateId, "tech");
assert.equal(loadSettings().actions.optimize.templateId, "custom");

const latestConfigPush = [...helperSentLines].reverse().find((m) => m.type === "config");
assert.ok(latestConfigPush && latestConfigPush.promptTemplates);
assert.equal(latestConfigPush.promptTemplates.optimize.length, PROMPT_TEMPLATES.optimize.length);
assert.equal(latestConfigPush.actionConfigs.explain.templateId, "tech");
assert.equal(latestConfigPush.actionConfigs.optimize.templateId, "custom");

// ---- 13. Client UI Slider, Template Pills & Dirty Draft Preservation Tests ----
{
  let apiSettings = sanitizeSettings({
    provider: "deepseek-official",
    model: "deepseek-reasoner",
    reasoningEffort: "off",
    excludedApps: ["mstsc.exe", "vmware.exe"]
  });
  const apiCatalog = {
    defaultSelection: { provider: "deepseek-official", model: "deepseek-chat" },
    groups: [
      {
        id: "deepseek-official",
        name: "DeepSeek",
        models: [
          {
            provider: "deepseek-official",
            id: "deepseek-reasoner",
            name: "DeepSeek Reasoner",
            reasoning: {
              efforts: [
                { id: "default", name: "默认" },
                { id: "off", name: "关闭" },
                { id: "low", name: "低" },
                { id: "high", name: "高" }
              ]
            }
          },
          {
            provider: "deepseek-official",
            id: "hy4flash-free",
            name: "Hy4 flash",
            reasoning: { efforts: [{ id: "high", name: "High" }] }
          },
          {
            provider: "deepseek-official",
            id: "direct-model",
            name: "Direct Model"
          }
        ]
      }
    ]
  };
  const postedSettings = [];
  let delayedSave = null;
  const windowListeners = {};
  const styleNodes = [];
  let loadedClientDef = null;

  const uiSandbox = {
    window: {
      __ModuleLoader__: {
        load(def) { loadedClientDef = def; }
      },
      addEventListener(evt, fn) {
        if (!windowListeners[evt]) windowListeners[evt] = [];
        windowListeners[evt].push(fn);
      },
      removeEventListener(evt, fn) {
        if (!windowListeners[evt]) return;
        windowListeners[evt] = windowListeners[evt].filter((f) => f !== fn);
      }
    },
    document: {
      documentElement: { lang: "zh-CN", dataset: {}, classList: { contains: () => false } },
      body: { hasAttribute: () => false, getAttribute: () => null },
      getElementById: (id) => styleNodes.find((n) => n.id === id) || null,
      createElement: () => ({}),
      head: { appendChild: (el) => styleNodes.push(el) }
    },
    navigator: { language: "zh-CN" },
    MutationObserver: class { observe() {} disconnect() {} },
    setTimeout,
    clearTimeout,
    fetch: async (url, init = {}) => {
      const method = (init.method || "GET").toUpperCase();
      if (url === "/dsh-select/api/theme") {
        return { ok: true, json: async () => ({ ok: true, dshThemeMode: "system" }) };
      }
      if (url === "/dsh-select/api/runtime" && method === "GET") {
        return { ok: true, json: async () => ({ ok: true, runtime: {
          supported: true, helperRunning: true, helperReady: true, helperPid: 12345,
          pluginVersion: "1.3.0", helperVersion: "1.3.0",
          metrics: { requests: 5, completed: 4, failures: 1, rateLimits: 1, warmed: 4, hits: 3, firstTextMs: 333,
            timing: { action: "translate", effort: "off", sawReasoning: true, prepareMs: 3,
            responseMs: 100, reasoningMs: 230, renderedMs: 339 } }
        } }) };
      }
      if (url === "/dsh-select/api/state" && method === "GET") {
        return {
          ok: true,
          json: async () => ({
            ok: true,
            settings: structuredClone(apiSettings),
            catalog: structuredClone(apiCatalog),
            defaults: {
              prompts: DEFAULT_PROMPTS,
              templates: PROMPT_TEMPLATES,
              modes: { faithful: "严格保真", polish: "轻度润色" },
              translateTargets: Object.values(TRANSLATE_TARGETS),
              actions: [
                { id: "translate", labelZh: "翻译", labelEn: "Translate" },
                { id: "explain", labelZh: "解释", labelEn: "Explain" },
                { id: "optimize", labelZh: "优化提示词", labelEn: "Optimize Prompt" }
              ]
            },
            runtime: { supported: true, helperRunning: true, helperReady: true, helperPid: 12345,
                pluginVersion: "old", helperVersion: "new", metrics: { completed: 1, firstTextMs: 0 } }
          })
        };
      }
      if (url === "/dsh-select/api/settings" && method === "POST") {
        const patch = JSON.parse(init.body || "{}");
        postedSettings.push(patch);
        if (delayedSave) await delayedSave;
        apiSettings = sanitizeSettings(patch, apiSettings);
        return {
          ok: true,
          json: async () => ({
            ok: true,
            settings: structuredClone(apiSettings),
            runtime: { supported: true, helperRunning: true, helperReady: true, helperPid: 12345 }
          })
        };
      }
      return { ok: true, json: async () => ({ ok: true }) };
    }
  };

  vm.runInNewContext(clientCode, uiSandbox);

  // Minimal deterministic React hook + VDOM test harness
  const hookStore = new Map();
  let currentPath = "";
  let hookIdx = 0;
  let pendingEffects = [];
  let rootTree = null;
  let RootComp = null;

  function renderComponent(comp, props, compPath) {
    const prevPath = currentPath;
    const prevIdx = hookIdx;
    currentPath = compPath;
    hookIdx = 0;
    if (!hookStore.has(compPath)) {
      hookStore.set(compPath, { hooks: [], cleanups: [] });
    }
    const out = comp(props || {});
    currentPath = prevPath;
    hookIdx = prevIdx;
    return expandVdom(out, compPath);
  }

  function expandVdom(node, basePath) {
    if (node == null || typeof node === "boolean" || typeof node === "string" || typeof node === "number") {
      return node;
    }
    if (Array.isArray(node)) {
      return node.map((child, i) => expandVdom(child, `${basePath}[${i}]`));
    }
    if (typeof node.type === "function") {
      const keyPart = node.key != null ? `k:${node.key}` : node.type.name || "Fn";
      return renderComponent(node.type, node.props, `${basePath}/${keyPart}`);
    }
    const children = Array.isArray(node.props?.children)
      ? node.props.children
      : node.props?.children !== undefined
      ? [node.props.children]
      : [];
    return {
      ...node,
      props: {
        ...node.props,
        children: expandVdom(children, `${basePath}/${node.type}`)
      }
    };
  }

  function rerender() {
    if (!RootComp) return;
    pendingEffects = [];
    rootTree = renderComponent(RootComp, {}, "root");
    const toRun = pendingEffects.splice(0);
    for (const item of toRun) {
      const slot = hookStore.get(item.path);
      if (slot.cleanups[item.idx]) {
        try { slot.cleanups[item.idx](); } catch {}
      }
      const cleanup = item.fn();
      if (typeof cleanup === "function") slot.cleanups[item.idx] = cleanup;
    }
  }

  const fakeReact = {
    createElement(type, props, ...children) {
      const flat = children.flat(Infinity).filter((c) => c !== null && c !== undefined && c !== false);
      return {
        type,
        key: props && props.key !== undefined ? props.key : null,
        props: { ...(props || {}), children: flat }
      };
    },
    useState(init) {
      const slot = hookStore.get(currentPath);
      const idx = hookIdx++;
      if (!(idx in slot.hooks)) {
        slot.hooks[idx] = typeof init === "function" ? init() : init;
      }
      const setState = (val) => {
        slot.hooks[idx] = typeof val === "function" ? val(slot.hooks[idx]) : val;
        rerender();
      };
      return [slot.hooks[idx], setState];
    },
    useRef(init) {
      const slot = hookStore.get(currentPath);
      const idx = hookIdx++;
      if (!(idx in slot.hooks)) {
        slot.hooks[idx] = { current: init };
      }
      return slot.hooks[idx];
    },
    useCallback(fn, deps) {
      const slot = hookStore.get(currentPath);
      const idx = hookIdx++;
      const prev = slot.hooks[idx];
      const changed =
        !prev || !deps || !prev.deps || deps.length !== prev.deps.length || deps.some((d, i) => d !== prev.deps[i]);
      if (changed) {
        slot.hooks[idx] = { fn, deps };
      }
      return slot.hooks[idx].fn;
    },
    useEffect(fn, deps) {
      const slot = hookStore.get(currentPath);
      const idx = hookIdx++;
      const prev = slot.hooks[idx];
      const changed =
        !prev || !deps || !prev.deps || deps.length !== prev.deps.length || deps.some((d, i) => d !== prev.deps[i]);
      if (changed) {
        slot.hooks[idx] = { deps };
        pendingEffects.push({ path: currentPath, idx, fn });
      }
    }
  };

  function findAll(node, pred, acc = []) {
    if (!node || typeof node !== "object") return acc;
    if (Array.isArray(node)) {
      for (const item of node) findAll(item, pred, acc);
      return acc;
    }
    if (pred(node)) acc.push(node);
    if (node.props?.children) findAll(node.props.children, pred, acc);
    return acc;
  }
  function textOf(node) {
    if (node == null || typeof node === "boolean") return "";
    if (typeof node === "string" || typeof node === "number") return String(node);
    if (Array.isArray(node)) return node.map(textOf).join("");
    return textOf(node.props?.children);
  }

  const uiExports = loadedClientDef.factory((mod) => {
    if (mod === "react") return fakeReact;
    throw new Error(`Unexpected require: ${mod}`);
  });
  const uiSlots = [];
  uiExports.apply({
    inject() {},
    on() {},
    effect() {},
    slots: {
      inject(name, cb) { cb(); },
      register(meta, comp) { uiSlots.push({ meta, comp }); return () => {}; }
    }
  });
  RootComp = uiSlots.find((s) => s.meta.name === "settings.section").comp;
  rerender();
  await new Promise((r) => setTimeout(r, 30));
  rerender();

  const css = styleNodes.find((node) => node.id === "dsh-select-settings-style").textContent;
  const colors = Array.from(css.replace(/^\s*--dsel-slider-[^;]+;/gm, "").matchAll(/#([a-f0-9]{2})([a-f0-9]{2})([a-f0-9]{2})(?:[a-f0-9]{2})?\b/gi));
  assert.ok(colors.length > 0 && colors.every(([, r, g, b]) => r === g && g === b), "neutral palette outside the effort slider");
  assert.ok(textOf(rootTree).includes("重启 DSH 服务"));
  assert.ok(textOf(rootTree).includes("0 ms"));
  const chooser = findAll(rootTree, n => n.props?.className?.includes("dsel-model"))[0];
  assert.ok(findAll(chooser, n => n.type === "option" && n.props["aria-description"] === "deepseek-reasoner")
    .some(n => textOf(n) === "DeepSeek Reasoner"), "model ID available without repeating the name");

  assert.equal(findAll(rootTree, n => n.props?.title != null).length, 0, "controls do not open redundant browser tooltips");
  assert.ok(textOf(rootTree).includes("12345"), "helper PID is available in diagnostics");
  assert.ok(textOf(rootTree).includes("保存到对话"));
  // The centered model picker is part of the effort slider. The leftmost stop has no fill.
  const sliders = findAll(rootTree, (n) => n.props?.role === "slider");
  assert.equal(sliders.length, 1);
  assert.equal(sliders[0].props["aria-valuenow"], 0);
  assert.equal(sliders[0].props["aria-valuemax"], 2);
  assert.equal(sliders[0].props["aria-valuetext"], "关闭");
  const sliderWraps = findAll(rootTree, (n) => n.props?.className?.includes("dsel-effort-slider"));
  assert.equal(findAll(sliderWraps[0], n => n.type === "svg").length, 0, "no fast mode icon in the effort header");
  assert.equal(findAll(sliderWraps[0], n => n.type === "select")[0], chooser, "model name still opens the real selector");
  assert.match(css, /--dsel-slider-fill: #0285ff/);
  assert.match(css, /\.dsel-effort-thumb \{[^}]*width: 26px;[^}]*height: 26px;/);
  assert.equal(findAll(sliders[0], (n) => n.props?.className?.includes("dsel-effort-fill")).length, 0, "idx=0 must skip left fill");
  assert.equal(findAll(sliders[0], (n) => n.props?.className?.includes("dsel-effort-dot")).length, 2, "active stop dot must be omitted");

  const refreshMetrics = findAll(rootTree, n => n.type === "button" && textOf(n) === "刷新统计")[0];
  await refreshMetrics.props.onClick();
  await new Promise(setImmediate);
  for (const label of ["点击到首字显示", "339 ms", "333 ms", "3 ms", "100 ms", "230 ms", "仍返回了思考内容", "1 次服务限流"]) {
    assert.ok(textOf(rootTree).includes(label), label);
  }
  assert.equal(postedSettings.length, 0, "refreshing metrics does not write settings");

  // Keyboard ArrowRight on slider advances from "off" -> "low" and persists
  sliders[0].props.onKeyDown({ key: "ArrowRight", preventDefault() {} });
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(postedSettings.at(-1).reasoningEffort, "low");
  assert.equal(apiSettings.reasoningEffort, "low");
  const updatedSliders = findAll(rootTree, (n) => n.props?.role === "slider");
  assert.equal(updatedSliders[0].props["aria-valuenow"], 1);
  assert.equal(findAll(updatedSliders[0], (n) => n.props?.className?.includes("dsel-effort-fill")).length, 1, "idx>0 must render left fill");

  assert.ok(!textOf(rootTree).includes("启用全局划词"));
  assert.ok(textOf(rootTree).includes("全局划词运行中"));
  assert.equal(findAll(rootTree, n => n.type === "button" && textOf(n) === "重启监听")[0].props.disabled, false);
  const targetPicker = () => findAll(rootTree, n => n.type === "select" && n.props["aria-label"] === "翻译目标语言")[0];
  assert.deepEqual(findAll(targetPicker(), n => n.type === "option").map(textOf), ["智能中英互译", "简体中文", "英文", "日文"]);
  assert.match(textOf(rootTree), /中文译为英文，其他语言译为简体中文/);
  assert.match(css, /\.dsel-select\s*\{[^}]*white-space:\s*nowrap/);
  targetPicker().props.onChange({ target: { value: "ja" } });
  await new Promise(setImmediate);
  assert.equal(apiSettings.translateTarget, "ja");
  assert.equal(targetPicker().props.value, "ja");
  assert.ok(!textOf(rootTree).includes("中文译为英文，其他语言译为简体中文"));
  const tabs = () => findAll(rootTree, n => n.props?.role === "tab");
  const visiblePages = () => findAll(rootTree, n => n.props?.role === "tabpanel" && !n.props.hidden);
  assert.deepEqual(tabs().map(textOf), ["基础设置", "AI 功能", "规则与排除"]);
  assert.equal(visiblePages().length, 1);
  assert.equal(visiblePages()[0].props.id, tabs()[0].props["aria-controls"]);
  for (const toggle of findAll(rootTree, n => n.props?.role === "switch")) {
    assert.ok(toggle.props["aria-label"], "Each switch has an accessible name");
  }
  let activeTab = -1;
  tabs()[0].props.onKeyDown({ key: "ArrowRight", preventDefault() {},
    currentTarget: { parentElement: { children: tabs().map((_, i) => ({ focus: () => { activeTab = i; } })) } } });
  assert.equal(activeTab, 1);
  assert.equal(tabs()[1].props["aria-selected"], "true");
  assert.equal(visiblePages()[0].props.id, tabs()[1].props["aria-controls"]);
  // Expand "translate" action -> verify grouped <select> dropdown (replaces pill buttons), select "tech" -> persists templateId & prompt
  const configButtons = findAll(rootTree, (n) => n.type === "button" && textOf(n) === "自定义");
  assert.equal(configButtons.length, 3);
  configButtons[0].props.onClick();
  assert.equal(findAll(rootTree, (n) => n.props?.className?.includes("dsel-tpl-pill")).length, 0, "Legacy template pill strip must be replaced by dropdown");
  const tplSelect = findAll(rootTree, (n) => n.type === "select" && n.props?.className?.includes("dsel-tpl-select"))[0];
  assert.ok(tplSelect, "Template dropdown select must exist");
  const builtinGroup = findAll(tplSelect, (n) => n.type === "optgroup" && n.props?.label === "内置模板")[0];
  assert.ok(builtinGroup, "Built-in optgroup must exist");
  const tplOptions = findAll(builtinGroup, (n) => n.type === "option");
  assert.equal(tplOptions.length, 5);
  assert.ok(tplOptions.some((o) => o.props?.value === "tech" && textOf(o) === "代码技术"));
  tplSelect.props.onChange({ target: { value: "tech" } });
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.templateId, "tech");
  assert.equal(apiSettings.actions.translate.prompt, findPromptTemplate("translate", "tech").prompt);

  // Template CRUD in web settings UI: Add custom template, Edit it, Delete via two-click confirm, Override built-in & Restore built-ins
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "新增")[0].props.onClick();
  const addEditor = findAll(rootTree, (n) => n.props?.className === "dsel-tpl-editor")[0];
  assert.ok(addEditor, "Inline add-template editor must render");
  findAll(addEditor, (n) => n.type === "input")[0].props.onChange({ target: { value: "双语种草" } });
  findAll(rootTree, (n) => n.type === "textarea")[0].props.onChange({ target: { value: "译为自然流畅的双语种草文案。" } });
  const postedBeforeSwitch = postedSettings.length;
  tabs()[2].props.onClick();
  assert.equal(visiblePages()[0].props.id, tabs()[2].props["aria-controls"]);
  tabs()[1].props.onClick();
  assert.equal(findAll(visiblePages()[0], n => n.type === "textarea")[0].props.value, "译为自然流畅的双语种草文案。");
  assert.equal(findAll(visiblePages()[0], n => n.props?.["aria-label"] === "模板名称")[0].props.value, "双语种草");
  assert.equal(postedSettings.length, postedBeforeSwitch, "Tab changes must not submit a draft");
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "保存模板")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.customTemplates.length, 1);
  const createdTplId = apiSettings.actions.translate.customTemplates[0].id;
  assert.equal(apiSettings.actions.translate.customTemplates[0].label, "双语种草");
  assert.equal(apiSettings.actions.translate.templateId, createdTplId);
  const customOptGroup = findAll(rootTree, (n) => n.type === "optgroup" && n.props?.label === "自定义模板")[0];
  assert.ok(customOptGroup && findAll(customOptGroup, (n) => n.type === "option" && textOf(n) === "双语种草").length === 1);

  // Edit the newly created custom template
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "修改")[0].props.onClick();
  const editEditor = findAll(rootTree, (n) => n.props?.className === "dsel-tpl-editor")[0];
  findAll(editEditor, (n) => n.type === "input")[0].props.onChange({ target: { value: "双语种草 Pro" } });
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "保存模板")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.customTemplates[0].label, "双语种草 Pro");

  // Delete requires two clicks (first toggles danger confirm button, second executes)
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "删除")[0].props.onClick();
  const confirmDelBtn = findAll(rootTree, (n) => n.type === "button" && textOf(n) === "确认删除")[0];
  assert.ok(confirmDelBtn && confirmDelBtn.props.className.includes("dsel-btn-danger"));
  assert.equal(apiSettings.actions.translate.customTemplates.length, 1, "First click must only arm delete confirm");
  confirmDelBtn.props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.customTemplates.length, 0);
  assert.equal(apiSettings.actions.translate.templateId, "general");

  // Override a built-in template, verify " · 已修改" suffix, reset single built-in via "恢复默认", then test hiding "general" + reset + "恢复内置"
  findAll(rootTree, (n) => n.type === "select" && n.props?.className?.includes("dsel-tpl-select"))[0].props.onChange({ target: { value: "tech" } });
  await new Promise((r) => setTimeout(r, 25));
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "修改")[0].props.onClick();
  findAll(rootTree, (n) => n.type === "textarea")[0].props.onChange({ target: { value: "修订版技术翻译提示词。{{TARGET_RULE}}" } });
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "保存模板")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.ok(findAll(rootTree, (n) => n.type === "option" && textOf(n).includes("代码技术 · 已修改")).length === 1);
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "恢复默认")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.templateId, "tech", "Resetting a modified built-in restores that built-in factory prompt");
  assert.equal(apiSettings.actions.translate.prompt, findPromptTemplate("translate", "tech").prompt);
  assert.equal(apiSettings.actions.translate.customTemplates.length, 0);

  // Delete built-in "general", then verify "恢复默认" un-hides "general" cleanly
  findAll(rootTree, (n) => n.type === "select" && n.props?.className?.includes("dsel-tpl-select"))[0].props.onChange({ target: { value: "general" } });
  await new Promise((r) => setTimeout(r, 25));
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "删除")[0].props.onClick();
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "确认删除")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.ok(apiSettings.actions.translate.hiddenTemplates.includes("general"));
  const restoreBuiltinsBtn = findAll(rootTree, (n) => n.type === "button" && textOf(n) === "恢复内置")[0];
  assert.ok(restoreBuiltinsBtn, "Restore built-ins button must appear after hiding a built-in");
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "恢复默认")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.hiddenTemplates.includes("general"), false, "Reset must un-hide general");
  assert.equal(apiSettings.actions.translate.templateId, "general");

  // Also verify "恢复内置" restores hidden/modified built-ins while preserving extra custom templates
  findAll(rootTree, (n) => n.type === "select" && n.props?.className?.includes("dsel-tpl-select"))[0].props.onChange({ target: { value: "office" } });
  await new Promise((r) => setTimeout(r, 25));
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "删除")[0].props.onClick();
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "确认删除")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.ok(apiSettings.actions.translate.hiddenTemplates.includes("office"));
  findAll(rootTree, (n) => n.type === "button" && textOf(n) === "恢复内置")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings.actions.translate.hiddenTemplates.length, 0);
  assert.equal(apiSettings.actions.translate.customTemplates.length, 0);
  assert.equal(apiSettings.actions.translate.templateId, "general");

  // Dirty draft preservation: edit translate prompt + excludedApps, trigger window focus refresh, verify drafts preserved!
  const promptArea = findAll(rootTree, (n) => n.type === "textarea")[0];
  promptArea.props.onChange({ target: { value: "未保存的翻译草稿" } });
  const excludedInput = findAll(rootTree, (n) => n.type === "input" && n.props?.placeholder?.includes("mstsc.exe"))[0];
  excludedInput.props.onChange({ target: { value: "mstsc.exe, dirty-app.exe" } });

  // Verify "已自定义" badge + dirty button indicator appear immediately
  assert.ok(findAll(rootTree, (n) => n.props?.className?.includes("dsel-pill-custom") && textOf(n) === "已自定义").length >= 1);
  assert.ok(findAll(rootTree, (n) => n.props?.className?.includes("dsel-btn-dirty")).length >= 2);

  // Mutate server-side non-dirty explain prompt & trigger window focus refresh
  apiSettings = sanitizeSettings({ actions: { explain: { templateId: "academic" } } }, apiSettings);
  for (const fn of windowListeners.focus || []) fn();
  await new Promise((r) => setTimeout(r, 30));

  assert.equal(findAll(rootTree, (n) => n.type === "textarea")[0].props.value, "未保存的翻译草稿", "Dirty prompt draft must survive focus refresh");
  assert.equal(findAll(rootTree, (n) => n.type === "input" && n.props?.placeholder?.includes("mstsc.exe"))[0].props.value, "mstsc.exe, dirty-app.exe", "Dirty excludedApps draft must survive focus refresh");

  // Save ONLY excludedApps -> dirty excluded clears, while dirty translate prompt draft remains intact!
  const saveExcludedBtn = findAll(rootTree, (n) => n.type === "button" && textOf(n) === "保存")[0];
  saveExcludedBtn.props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.ok(apiSettings.excludedApps.includes("dirty-app.exe"));
  assert.equal(findAll(rootTree, (n) => n.type === "textarea")[0].props.value, "未保存的翻译草稿", "Saving excludedApps must NOT clobber dirty prompt draft");

  // Edit again while a save is in flight; the returned settings must not replace that draft.
  let unblockSave;
  delayedSave = new Promise((resolve) => { unblockSave = resolve; });
  const promptBox = () => findAll(rootTree, (n) => n.type === "textarea")[0];
  const savePrompt = () => findAll(rootTree, (n) => n.type === "button" && textOf(n).includes("保存提示词"))[0].props.onClick();
  promptBox().props.onChange({ target: { value: "先提交" } });
  savePrompt();
  await new Promise(setImmediate);
  promptBox().props.onChange({ target: { value: "稍后提交" } });
  savePrompt();
  await new Promise(setImmediate);
  assert.equal(postedSettings.at(-1).actions.translate.prompt, "先提交");
  promptBox().props.onChange({ target: { value: "仍在编辑" } });
  unblockSave();
  delayedSave = null;
  await new Promise(setImmediate);
  assert.equal(apiSettings.actions.translate.prompt, "稍后提交");
  assert.equal(promptBox().props.value, "仍在编辑");

  // Single-stop locked model renders muted locked subtitle and non-interactive slider
  apiSettings = sanitizeSettings({ provider: "deepseek-official", model: "hy4flash-free" }, apiSettings);
  for (const fn of windowListeners.focus || []) fn();
  await new Promise((r) => setTimeout(r, 30));
  const lockedSlider = findAll(rootTree, (n) => n.props?.className?.includes("dsel-effort-slider"))[0];
  assert.match(textOf(lockedSlider), /固定 · .+/);
  const lockedTrack = findAll(lockedSlider, n => n.props?.role === "slider")[0];
  assert.equal(lockedTrack.props["aria-disabled"], "true");
  assert.equal(lockedTrack.props.tabIndex, -1);

  // Direct-output model (0 efforts) renders non-adjustable notice
  apiSettings = sanitizeSettings({ provider: "deepseek-official", model: "direct-model" }, apiSettings);
  for (const fn of windowListeners.focus || []) fn();
  await new Promise((r) => setTimeout(r, 30));
  const emptySlider = findAll(rootTree, (n) => n.props?.className?.includes("dsel-effort-empty"))[0];
  assert.ok(textOf(emptySlider).includes("不支持调节 · 当前模型直接输出"));

  const wfButton = label => findAll(rootTree, n => n.type === "button" && textOf(n) === label)[0];
  const wfEditor = () => findAll(rootTree, n => n.props?.className === "dsel-editor")[0];
  assert.equal(apiSettings.hotkeysEnabled, false);
  assert.equal(apiSettings.customActions.length, 0);
  wfButton("＋ 新建 AI 功能").props.onClick();
  findAll(wfEditor(), n => n.type === "input")[0].props.onChange({ target: { value: "大纲" } });
  findAll(wfEditor(), n => n.type === "textarea")[0].props.onChange({ target: { value: "提取大纲" } });
  const customModel = () => findAll(wfEditor(), n => n.type === "select" && n.props["aria-label"] === "选择模型")[0];
  const chooseModel = id => {
    const value = id ? findAll(customModel(), n => n.type === "option" && n.props.value && JSON.parse(n.props.value)[1] === id)[0].props.value : "";
    customModel().props.onChange({ target: { value } });
  };
  const policy = value => findAll(wfEditor(), n => n.type === "select" && n.props["aria-label"] === "响应策略")[0]
    .props.onChange({ target: { value } });
  const tracks = () => findAll(wfEditor(), n => n.props?.role === "slider");
  assert.equal(tracks().length, 0);
  chooseModel("hy4flash-free");
  assert.equal(tracks()[0].props["aria-disabled"], "true");
  chooseModel("direct-model");
  assert.equal(tracks().length, 0);
  chooseModel("deepseek-reasoner");
  assert.equal(tracks().length, 1);
  assert.equal(findAll(wfEditor(), n => n.type === "select").length, 2);
  assert.equal(tracks()[0].props["aria-valuenow"], 0);
  tracks()[0].props.onKeyDown({ key: "End", preventDefault() {} });
  assert.equal(tracks()[0].props["aria-valuetext"], "高");
  policy("model");
  assert.equal(tracks().length, 0);
  policy("inherit");
  assert.equal(tracks()[0].props["aria-valuetext"], "高");
  wfButton("保存功能").props.onClick();
  await new Promise(setImmediate);
  assert.equal(apiSettings.customActions[0].prompt, "提取大纲");
  assert.equal(apiSettings.customActions[0].model, "deepseek-reasoner");
  assert.equal(apiSettings.customActions[0].reasoningEffort, "high");
  wfButton("移除").props.onClick();
  wfButton("确认移除").props.onClick();
  await new Promise(setImmediate);
  assert.equal(apiSettings.customActions.length, 0);
  assert.equal(apiSettings.hotkeysEnabled, false);
  wfButton("＋ 添加应用").props.onClick();
  findAll(wfEditor(), n => n.type === "input")[0].props.onChange({ target: { value: "Code.exe" } });
  wfButton("保存规则").props.onClick();
  await new Promise(setImmediate);
  assert.equal(apiSettings.appRules[0].exe, "code.exe");

  // Run all effect cleanups so no timers keep Node event loop alive
  for (const slot of hookStore.values()) {
    for (const c of slot.cleanups) {
      if (typeof c === "function") c();
    }
  }
}

// ---- 14. Round 1 Permanent Regression Tests (Parity, Security, Validation & Client Polish) ----
// 14.1 filterReasoningEfforts with string entries
const strFiltered = filterReasoningEfforts(["off", "default", "model default", "跟随模型默认", "high"]);
assert.deepEqual(strFiltered, [
  { id: "off", name: "Off" },
  { id: "high", name: "High" }
]);

// 14.2 sanitizeActionEntry clears orphaned reasoningEffort when provider or model is empty
const withActionRoute = sanitizeSettings({
  actions: { translate: { provider: "deepseek-official", model: "deepseek-reasoner", reasoningEffort: "high" } }
});
assert.equal(withActionRoute.actions.translate.reasoningEffort, "high");
const clearedByEmptyModel = sanitizeSettings(
  { actions: { translate: { provider: "deepseek-official", model: "", reasoningEffort: "high" } } },
  withActionRoute
);
assert.equal(clearedByEmptyModel.actions.translate.provider, "");
assert.equal(clearedByEmptyModel.actions.translate.model, "");
assert.equal(clearedByEmptyModel.actions.translate.reasoningEffort, "");
const clearedByEmptyEffortRoute = sanitizeSettings({
  actions: { explain: { provider: "", model: "", reasoningEffort: "high" } }
});
assert.equal(clearedByEmptyEffortRoute.actions.explain.reasoningEffort, "");

// 14.3 Native UI and effort aliases across the compiled helper sources.
const nativeDir = new URL("../native/", import.meta.url);
const nativeSource = fs.readdirSync(nativeDir).filter((file) => file.endsWith(".cs"))
  .map((file) => fs.readFileSync(new URL(file, nativeDir), "utf8")).join("\n");
assert.deepEqual(readyConfig.promptTemplates, PROMPT_TEMPLATES);
assert.deepEqual(readyConfig.defaultPrompts, DEFAULT_PROMPTS);
const isDefIdx = nativeSource.indexOf("public static bool IsDefaultEffort(");
const isDefBody = nativeSource.slice(isDefIdx, nativeSource.indexOf("public static int GetSpeedRank", isDefIdx));
assert.ok(isDefBody.includes('lid == "model default"') && isDefBody.includes('lid == "跟随模型默认"'), "C# IsDefaultEffort must check lid for model default & 跟随模型默认");
assert.ok(isDefBody.includes('lname == "model default"') && isDefBody.includes('lname == "跟随模型默认"'), "C# IsDefaultEffort must check lname for model default & 跟随模型默认");

// 14.4 HTTP API security (cross-origin 403), malformed/array JSON 400 & settings/document-updated theme push
const crossOriginRes = await invokeApi(
  "POST",
  "/settings",
  { fontSize: 15 },
  { headers: { origin: "https://evil.example", host: "127.0.0.1:3000" } }
);
assert.equal(crossOriginRes.status, 403);
const sameOriginRes = await invokeApi(
  "POST",
  "/settings",
  { fontSize: 15 },
  { headers: { origin: "http://127.0.0.1:3000", host: "127.0.0.1:3000" } }
);
assert.equal(sameOriginRes.status, 200);
assert.equal(sameOriginRes.data.settings.fontSize, 15);

const badJsonRes = await invokeApi("POST", "/settings", undefined, { rawBody: "{bad json" });
assert.equal(badJsonRes.status, 400);
const arrayJsonRes = await invokeApi("POST", "/settings", undefined, { rawBody: "[1, 2, 3]" });
assert.equal(arrayJsonRes.status, 400);

mockThemePref = "light";
for (const fn of settingsListeners["settings/document-updated"] || []) fn("ui-theme");
assert.equal(loadSettings().dshThemeMode, "light");
assert.equal([...helperSentLines].reverse().find((m) => m.type === "config").dshThemeMode, "light");

// 14.5 Slider gestures, alert dismissal, locale changes and prompt save/reset
{
  let apiSettings2 = sanitizeSettings({
    provider: "deepseek-official",
    model: "deepseek-reasoner",
    reasoningEffort: "off"
  });
  const apiCatalog2 = {
    defaultSelection: { provider: "deepseek-official", model: "deepseek-reasoner" },
    groups: [
      {
        id: "deepseek-official",
        name: "DeepSeek",
        models: [
          {
            provider: "deepseek-official",
            id: "deepseek-reasoner",
            name: "DeepSeek Reasoner",
            reasoning: {
              efforts: [
                { id: "off", name: "Off" },
                { id: "low", name: "Low" },
                { id: "high", name: "High" }
              ]
            }
          },
          {
            provider: "deepseek-official",
            id: "hy4flash-free",
            name: "Hy4 flash",
            reasoning: { efforts: [{ id: "high", name: "High" }] }
          }
        ]
      }
    ]
  };
  let failNextSettingsPost = false;
  const winListeners2 = {};
  const ctxHandlers2 = {};
  let clientDef2 = null;

  const uiSandbox2 = {
    window: {
      __ModuleLoader__: { load(def) { clientDef2 = def; } },
      addEventListener(evt, fn) {
        if (!winListeners2[evt]) winListeners2[evt] = [];
        winListeners2[evt].push(fn);
      },
      removeEventListener(evt, fn) {
        if (!winListeners2[evt]) return;
        winListeners2[evt] = winListeners2[evt].filter((f) => f !== fn);
      }
    },
    document: {
      documentElement: { lang: "zh-CN", dataset: {}, classList: { contains: () => false } },
      body: { hasAttribute: () => false, getAttribute: () => null },
      getElementById: () => null,
      createElement: () => ({}),
      head: { appendChild: () => {} }
    },
    navigator: { language: "zh-CN" },
    MutationObserver: class { observe() {} disconnect() {} },
    setTimeout,
    clearTimeout,
    fetch: async (url, init = {}) => {
      const method = (init.method || "GET").toUpperCase();
      if (url === "/dsh-select/api/theme") {
        return { ok: true, json: async () => ({ ok: true, dshThemeMode: "system" }) };
      }
      if (url === "/dsh-select/api/state" && method === "GET") {
        return {
          ok: true,
          json: async () => ({
            ok: true,
            settings: structuredClone(apiSettings2),
            catalog: structuredClone(apiCatalog2),
            defaults: {
              prompts: DEFAULT_PROMPTS,
              templates: PROMPT_TEMPLATES,
              translateTargets: Object.values(TRANSLATE_TARGETS),
              actions: [
                { id: "translate", labelZh: "翻译", labelEn: "Translate" },
                { id: "explain", labelZh: "解释", labelEn: "Explain" },
                { id: "optimize", labelZh: "优化提示词", labelEn: "Optimize Prompt" }
              ]
            },
            runtime: { supported: true, helperRunning: true, helperPid: 22334 }
          })
        };
      }
      if (url === "/dsh-select/api/settings" && method === "POST") {
        if (failNextSettingsPost) {
          failNextSettingsPost = false;
          return { ok: false, status: 500, json: async () => ({ ok: false, error: "模拟保存失败" }) };
        }
        const patch = JSON.parse(init.body || "{}");
        apiSettings2 = sanitizeSettings(patch, apiSettings2);
        return {
          ok: true,
          json: async () => ({
            ok: true,
            settings: structuredClone(apiSettings2),
            runtime: { supported: true, helperRunning: true, helperPid: 22334 }
          })
        };
      }
      return { ok: true, json: async () => ({ ok: true }) };
    }
  };

  vm.runInNewContext(clientCode, uiSandbox2);

  const hookStore2 = new Map();
  let curPath2 = "";
  let hookIdx2 = 0;
  let pendingEff2 = [];
  let tree2 = null;
  let Comp2 = null;

  function render2(comp, props, compPath) {
    const prevP = curPath2;
    const prevI = hookIdx2;
    curPath2 = compPath;
    hookIdx2 = 0;
    if (!hookStore2.has(compPath)) hookStore2.set(compPath, { hooks: [], cleanups: [] });
    const out = comp(props || {});
    curPath2 = prevP;
    hookIdx2 = prevI;
    return expand2(out, compPath);
  }
  function expand2(node, basePath) {
    if (node == null || typeof node === "boolean" || typeof node === "string" || typeof node === "number") return node;
    if (Array.isArray(node)) return node.map((c, i) => expand2(c, `${basePath}[${i}]`));
    if (typeof node.type === "function") {
      const k = node.key != null ? `k:${node.key}` : node.type.name || "Fn";
      return render2(node.type, node.props, `${basePath}/${k}`);
    }
    if (node.props?.ref && typeof node.props.ref === "object" && !node.props.ref.current) {
      node.props.ref.current = {
        getBoundingClientRect: () => ({ left: 0, width: 280 }),
        focus() {}
      };
    }
    const children = Array.isArray(node.props?.children)
      ? node.props.children
      : node.props?.children !== undefined
      ? [node.props.children]
      : [];
    return { ...node, props: { ...node.props, children: expand2(children, `${basePath}/${node.type}`) } };
  }
  function rerender2() {
    if (!Comp2) return;
    pendingEff2 = [];
    tree2 = render2(Comp2, {}, "root");
    for (const item of pendingEff2.splice(0)) {
      const slot = hookStore2.get(item.path);
      if (slot.cleanups[item.idx]) {
        try { slot.cleanups[item.idx](); } catch {}
      }
      const c = item.fn();
      if (typeof c === "function") slot.cleanups[item.idx] = c;
    }
  }
  const react2 = {
    createElement(type, props, ...children) {
      const flat = children.flat(Infinity).filter((c) => c !== null && c !== undefined && c !== false);
      return { type, key: props && props.key !== undefined ? props.key : null, props: { ...(props || {}), children: flat } };
    },
    useState(init) {
      const slot = hookStore2.get(curPath2);
      const idx = hookIdx2++;
      if (!(idx in slot.hooks)) slot.hooks[idx] = typeof init === "function" ? init() : init;
      return [slot.hooks[idx], (v) => { slot.hooks[idx] = typeof v === "function" ? v(slot.hooks[idx]) : v; rerender2(); }];
    },
    useRef(init) {
      const slot = hookStore2.get(curPath2);
      const idx = hookIdx2++;
      if (!(idx in slot.hooks)) slot.hooks[idx] = { current: init };
      return slot.hooks[idx];
    },
    useCallback(fn, deps) {
      const slot = hookStore2.get(curPath2);
      const idx = hookIdx2++;
      const prev = slot.hooks[idx];
      const changed = !prev || !deps || !prev.deps || deps.length !== prev.deps.length || deps.some((d, i) => d !== prev.deps[i]);
      if (changed) slot.hooks[idx] = { fn, deps };
      return slot.hooks[idx].fn;
    },
    useEffect(fn, deps) {
      const slot = hookStore2.get(curPath2);
      const idx = hookIdx2++;
      const prev = slot.hooks[idx];
      const changed = !prev || !deps || !prev.deps || deps.length !== prev.deps.length || deps.some((d, i) => d !== prev.deps[i]);
      if (changed) {
        slot.hooks[idx] = { deps };
        pendingEff2.push({ path: curPath2, idx, fn });
      }
    }
  };
  const findAll2 = (node, pred, acc = []) => {
    if (!node || typeof node !== "object") return acc;
    if (Array.isArray(node)) { for (const x of node) findAll2(x, pred, acc); return acc; }
    if (pred(node)) acc.push(node);
    if (node.props?.children) findAll2(node.props.children, pred, acc);
    return acc;
  };
  const textOf2 = (node) => {
    if (node == null || typeof node === "boolean") return "";
    if (typeof node === "string" || typeof node === "number") return String(node);
    if (Array.isArray(node)) return node.map(textOf2).join("");
    return textOf2(node.props?.children);
  };

  const exports2 = clientDef2.factory((mod) => {
    if (mod === "react") return react2;
    throw new Error(`Unexpected require: ${mod}`);
  });
  const slots2 = [];
  exports2.apply({
    inject() {},
    on(evt, fn) {
      if (!ctxHandlers2[evt]) ctxHandlers2[evt] = [];
      ctxHandlers2[evt].push(fn);
    },
    effect() {},
    slots: {
      inject(name, cb) { cb(); },
      register(meta, comp) { slots2.push({ meta, comp }); return () => {}; }
    }
  });
  Comp2 = slots2.find((s) => s.meta.name === "settings.section").comp;
  rerender2();
  await new Promise((r) => setTimeout(r, 30));
  rerender2();

  // Pointer click on slider preserves glide (no dsel-effort-dragging) and commits stop
  const sliderTrack = findAll2(tree2, (n) => n.props?.role === "slider")[0];
  const readout = () => textOf2(findAll2(tree2, n => n.props?.className === "dsel-effort-tier")[0]);
  sliderTrack.props.onPointerMove({ clientX: 267 });
  assert.equal(readout(), "关闭 → 高", "hover previews the target in the existing readout");
  assert.equal(findAll2(tree2, n => n.props?.role === "slider")[0].props["aria-valuetext"], "关闭");
  assert.equal(findAll2(tree2, n => n.props?.className === "dsel-effort-tooltip").length, 0);
  assert.equal(apiSettings2.reasoningEffort, "off");
  sliderTrack.props.onPointerLeave();
  assert.equal(readout(), "关闭");
  sliderTrack.props.onPointerDown({ button: 0, clientX: 267, preventDefault() {} });
  const wrapAfterDown = findAll2(tree2, (n) => n.props?.className?.includes("dsel-effort-slider"))[0];
  assert.equal(wrapAfterDown.props.className.includes("dsel-effort-dragging"), false, "Click down without move must preserve CSS glide");
  for (const fn of winListeners2.pointerup || []) fn({});
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings2.reasoningEffort, "high");

  // Pointer move >= 3px activates dsel-effort-dragging and pointerup clears the inline preview
  const sliderTrack2 = findAll2(tree2, (n) => n.props?.role === "slider")[0];
  sliderTrack2.props.onPointerDown({ button: 0, clientX: 267, preventDefault() {} });
  for (const fn of winListeners2.pointermove || []) fn({ clientX: 140 });
  const wrapDuringDrag = findAll2(tree2, (n) => n.props?.className?.includes("dsel-effort-slider"))[0];
  assert.equal(wrapDuringDrag.props.className.includes("dsel-effort-dragging"), true, "Pointer drag must activate dsel-effort-dragging");
  for (const fn of winListeners2.pointerup || []) fn({ clientX: 140 });
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings2.reasoningEffort, "low");
  assert.equal(readout(), "低", "pointerup restores the committed label");

  // A canceled gesture should not write a new setting.
  const cancelTrack = findAll2(tree2, n => n.props?.role === "slider")[0];
  cancelTrack.props.onPointerDown({ button: 0, pointerId: 5, clientX: 140, preventDefault() {} });
  for (const fn of winListeners2.pointermove || []) fn({ pointerId: 5, clientX: 267 });
  for (const fn of winListeners2.pointercancel || []) fn({ pointerId: 5 });
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings2.reasoningEffort, "low");
  assert.equal(findAll2(tree2, n => n.props?.className?.includes("dsel-effort-dragging")).length, 0);

  // Error banner renders role="alert" + dismiss button
  failNextSettingsPost = true;
  findAll2(tree2, (n) => n.props?.role === "slider")[0].props.onKeyDown({ key: "ArrowRight", preventDefault() {} });
  await new Promise((r) => setTimeout(r, 25));
  const alertEl = findAll2(tree2, (n) => n.props?.role === "alert")[0];
  assert.ok(alertEl && textOf2(alertEl).includes("模拟保存失败"));
  const heading = findAll2(tree2, n => n.type === "header")[0];
  assert.ok(textOf2(heading).includes("模拟保存失败"), "errors stay in the heading, clear of the action buttons");
  const dismissBtn = findAll2(alertEl, (n) => n.props?.className === "dsel-notice-close")[0];
  assert.ok(dismissBtn);
  dismissBtn.props.onClick();
  assert.equal(findAll2(tree2, (n) => n.props?.role === "alert").length, 0);

  // Live locale/change updates " · 仅高思考" -> " · Only High"
  assert.ok(findAll2(tree2, (n) => n.type === "option" && textOf2(n).includes(" · 仅高思考")).length >= 1);
  for (const fn of ctxHandlers2["locale/change"] || []) fn("en-US");
  assert.ok(findAll2(tree2, (n) => n.type === "option" && textOf2(n).includes(" · Only High")).length >= 1);
  for (const fn of ctxHandlers2["locale/change"] || []) fn("zh-CN");

  // Save edited prompt, save empty prompt (falls back to general), and click "恢复默认"
  findAll2(tree2, (n) => n.type === "button" && textOf2(n) === "自定义")[0].props.onClick();
  findAll2(tree2, (n) => n.type === "textarea")[0].props.onChange({ target: { value: "我的编辑提示词" } });
  findAll2(tree2, (n) => n.type === "button" && textOf2(n).includes("保存提示词"))[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings2.actions.translate.templateId, "custom");
  assert.equal(apiSettings2.actions.translate.prompt, "我的编辑提示词");

  findAll2(tree2, (n) => n.type === "textarea")[0].props.onChange({ target: { value: "   " } });
  findAll2(tree2, (n) => n.type === "button" && textOf2(n).includes("保存提示词"))[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings2.actions.translate.templateId, "general");
  assert.equal(apiSettings2.actions.translate.prompt, DEFAULT_PROMPTS.translate);

  findAll2(tree2, (n) => n.type === "textarea")[0].props.onChange({ target: { value: "临时修改" } });
  findAll2(tree2, (n) => n.type === "button" && textOf2(n) === "恢复默认")[0].props.onClick();
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(apiSettings2.actions.translate.templateId, "general");
  assert.equal(apiSettings2.actions.translate.prompt, DEFAULT_PROMPTS.translate);
  assert.equal(findAll2(tree2, (n) => n.type === "textarea")[0].props.value, DEFAULT_PROMPTS.translate);

  for (const slot of hookStore2.values()) {
    for (const c of slot.cleanups) {
      if (typeof c === "function") c();
    }
  }
}

// ---- 15. v6 Slider polish & Scenario Template CRUD schema / stdio / C# parity tests ----
{
  // 15.1 getEffectiveTemplates: override built-in, append custom, hide built-in, keep >= 1 template
  const mergedTpls = getEffectiveTemplates(
    "translate",
    [
      { id: "tech", label: "工程代码", prompt: "定制技术翻译。{{TARGET_RULE}}" },
      { id: "tpl_pr", label: "PR 审查", prompt: "翻译并精简 GitHub PR 评论。" }
    ],
    ["ui"]
  );
  assert.equal(mergedTpls.some((t) => t.id === "ui"), false, "Hidden built-in must be omitted");
  const ovTech = mergedTpls.find((t) => t.id === "tech");
  assert.ok(ovTech && ovTech.isBuiltin === true && ovTech.isModified === true && ovTech.labelZh === "工程代码");
  const customPr = mergedTpls.find((t) => t.id === "tpl_pr");
  assert.ok(customPr && customPr.isCustom === true && customPr.labelZh === "PR 审查");

  // Guard: hiding every built-in with zero extra custom templates retains at least 1 built-in
  const allBuiltinIds = PROMPT_TEMPLATES.translate.map((t) => t.id);
  const guarded = getEffectiveTemplates("translate", [], allBuiltinIds);
  assert.equal(guarded.length >= 1, true, "Must always retain at least 1 template");

  // 15.2 sanitizeSettings: reserved "custom" rejected, no-op built-in override dropped, hidden-all guarded, max 32 cap
  const factoryTech = PROMPT_TEMPLATES.translate.find((t) => t.id === "tech");
  const crudSan = sanitizeSettings({
    actions: {
      translate: {
        customTemplates: [
          { id: "custom", label: "非法保留字", prompt: "should be dropped" },
          { id: "tech", label: factoryTech.labelZh, prompt: factoryTech.prompt }, // no-op -> dropped
          { id: "tpl_keep", label: "周报润色", prompt: "润色为简洁中文周报。" },
          { id: "tpl_keep", label: "周报润色 v2", prompt: "润色为简洁中文周报 v2。" } // dedup keeps last
        ],
        hiddenTemplates: allBuiltinIds,
        templateId: "tpl_keep",
        prompt: "润色为简洁中文周报 v2。"
      }
    }
  });
  assert.equal(crudSan.actions.translate.customTemplates.length, 1);
  assert.equal(crudSan.actions.translate.customTemplates[0].id, "tpl_keep");
  assert.equal(crudSan.actions.translate.customTemplates[0].label, "周报润色 v2");
  assert.equal(crudSan.actions.translate.templateId, "tpl_keep");
  assert.equal(crudSan.actions.translate.hiddenTemplates.length, allBuiltinIds.length, "All built-ins may be hidden when a custom template exists");

  // Deleting the last custom template while all built-ins are hidden automatically restores "general"
  const afterDeleteCustom = sanitizeSettings(
    {
      actions: {
        translate: {
          customTemplates: [],
          hiddenTemplates: allBuiltinIds,
          templateId: "",
          prompt: ""
        }
      }
    },
    crudSan
  );
  assert.equal(afterDeleteCustom.actions.translate.hiddenTemplates.includes("general"), false, "general must be un-hidden when 0 custom templates remain");
  assert.equal(afterDeleteCustom.actions.translate.templateId, "general");

  // Max 32 custom templates cap
  const manyTpls = Array.from({ length: 40 }, (_, i) => ({
    id: `tpl_cap_${i}`,
    label: `模板 ${i}`,
    prompt: `提示词内容 ${i}`
  }));
  const capped = sanitizeSettings({ actions: { explain: { customTemplates: manyTpls } } });
  assert.equal(capped.actions.explain.customTemplates.length, 32);

  // Identical prompt between new custom template and built-in preserves explicit templateId
  const samePrompt = sanitizeSettings({
    actions: {
      optimize: {
        customTemplates: [{ id: "tpl_clone", label: "通用副本", prompt: DEFAULT_PROMPTS.optimize }],
        templateId: "tpl_clone",
        prompt: DEFAULT_PROMPTS.optimize
      }
    }
  });
  assert.equal(samePrompt.actions.optimize.templateId, "tpl_clone");

  // buildActionRequest uses overridden built-in prompt when actionCfg.prompt is empty
  const reqFromOverride = buildActionRequest("translate", "hello", {
    translateTarget: "zh",
    fastMode: false,
    actions: {
      translate: {
        templateId: "tech",
        prompt: "",
        customTemplates: [{ id: "tech", label: "代码", prompt: "OVERRIDE_PROMPT {{TARGET_RULE}}" }],
        hiddenTemplates: []
      }
    }
  });
  assert.ok(reqFromOverride.system.includes("OVERRIDE_PROMPT"));

  // 15.3 HTTP POST /settings broadcasts customTemplates & hiddenTemplates inside helper config payload
  const crudPostRes = await invokeApi("POST", "/settings", {
    actions: {
      translate: {
        customTemplates: [{ id: "tpl_wire", label: "同步测试", prompt: "同步测试提示词。" }],
        hiddenTemplates: ["office"],
        templateId: "tpl_wire",
        prompt: "同步测试提示词。"
      }
    }
  });
  assert.equal(crudPostRes.status, 200);
  const latestCfgMsg = [...helperSentLines].reverse().find((m) => m.type === "config");
  assert.ok(latestCfgMsg && latestCfgMsg.actionConfigs?.translate);
  assert.equal(latestCfgMsg.actionConfigs.translate.customTemplates.length, 1);
  assert.equal(latestCfgMsg.actionConfigs.translate.customTemplates[0].id, "tpl_wire");
  assert.deepEqual(latestCfgMsg.actionConfigs.translate.hiddenTemplates, ["office"]);
  assert.equal(latestCfgMsg.actionConfigs.translate.templateId, "tpl_wire");
  const largeTemplates = Array.from({ length: 12 }, (_, i) => ({
    id: "tpl_long_" + i, label: "长模板 " + i, prompt: "字".repeat(3500)
  }));
  const largeSave = await invokeApi("POST", "/settings", { actions: { explain: { customTemplates: largeTemplates } } });
  assert.equal(largeSave.status, 200);
  assert.equal(loadSettings().actions.explain.customTemplates.at(-1).prompt.length, 3500);

  // 15.4 Native C# & Web client static parity assertions
  assert.ok(nativeSource.includes("ComputeMagneticDragX("), "Native slider must use magnetic drag helper");
  assert.ok(nativeSource.includes("StepSpring("), "Native slider must use damped spring helper");
  assert.ok(nativeSource.includes("RebuildTemplateDropdownRows("), "Native settings must use grouped template dropdown");
  assert.ok(nativeSource.includes("_tplNameBox.Font = null;"), "Native settings must detach _tplNameBox.Font before disposing old font");
  assert.equal(nativeSource.includes("_templatePillRects"), false, "Legacy native template pill rects must be removed");
  assert.ok(nativeSource.includes("MeasureContentHeightPx("), "ModernRichTextBox must synchronously measure RTF height via EM_FORMATRANGE");
  assert.ok(nativeSource.includes("EM_FORMATRANGE"), "Native helper must declare EM_FORMATRANGE for accurate auto-height");
  assert.ok(nativeSource.includes("ShouldPassThroughHitTest"), "ResultWindowForm children must forward edge WM_NCHITTEST via HTTRANSPARENT");
  assert.ok(nativeSource.includes("WS_THICKFRAME"), "ResultWindowForm must include WS_THICKFRAME for native 8-direction resizing");
  assert.ok(nativeSource.includes("Size != _sizeBeforeSizeMove"), "Moving ResultWindowForm without resizing must not lock out auto-height");
}

} finally {
  // Cleanup plugin lifecycle & temp DSH_HOME even on failure
  for (const fn of cleanups) {
    try { fn(); } catch {}
  }
  fs.rmSync(tmpHome, { recursive: true, force: true });
}

console.log("ALL dsh-select host, ephemeral streaming, model routing & client UI tests passed!");
