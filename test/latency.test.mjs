import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { PassThrough } from "node:stream";
import test from "node:test";
import { setImmediate as nextTurn, setTimeout as wait } from "node:timers/promises";
import { apply, resolveEffectiveRoute } from "../lib/index.js";
import { saveSettings } from "../lib/defaults.js";

const route = { provider: "test", model: "chat" };
const delta = text => ({ type: "text-delta", text });
const finish = { type: "finish", reason: { kind: "stop" } };

test("the first available provider wins without waiting for lower-ranked adapters", async () => {
  const llm = {
    listProviders: () => [{ id: "empty" }, { id: "test" }, { id: "slow" }],
    listModels: id => id === "slow" ? new Promise(() => {}) : id === "test" ? [{ id: "chat" }] : []
  };
  const first = await Promise.race([resolveEffectiveRoute("translate", {}, llm), nextTurn("blocked")]);
  assert.deepEqual(first, { ...route, reasoningEffort: "" });
  const manual = await resolveEffectiveRoute("translate", {}, llm, null, { reasoningEffort: "high" });
  assert.deepEqual(manual, { ...route, reasoningEffort: "high" });
});

async function fixture(t, stream, options = {}) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-timing-"));
  const previous = process.env.DSH_HOME;
  process.env.DSH_HOME = dir;
  const cleanup = [];
  t.after(() => {
    for (const close of cleanup.reverse()) close();
    if (previous === undefined) delete process.env.DSH_HOME;
    else process.env.DSH_HOME = previous;
    fs.rmSync(dir, { recursive: true, force: true });
  });
  saveSettings({ ...route, reasoningEffort: "low", speeds: { translate: "fast", explain: "fast", optimize: "inherit" } });
  const helper = Object.assign(new EventEmitter(), { stdin: new PassThrough(), stdout: new PassThrough() });
  helper.stdin.on("end", () => helper.emit("exit", 0));
  const frames = [], calls = [], preparations = [];
  helper.stdin.setEncoding("utf8").on("data", data => frames.push(JSON.parse(data)));
  const send = msg => helper.stdout.write(JSON.stringify(msg) + "\n");
  const model = { id: "chat", reasoning: { efforts: ["auto", "high", "off", "low", "默认"], defaultEffort: "auto" } };
  const reads = { picker: 0, registry: 0 };
  let handler;
  const ctx = Object.assign(new EventEmitter(), {
    effect(fn) { const close = fn(); if (typeof close === "function") cleanup.push(close); },
    inject(deps, fn) { if (deps.every(key => key in ctx)) fn(ctx); },
    connection: { requestRejection() {} },
    webServer: { register(api) { handler = api.handler; } },
    modelController: { catalog() {
      reads.picker++;
      return { default: route, groups: [{ id: "test", models: [model] }] };
    } },
    llm: {
      listProviders: () => [{ id: "test" }],
      listModels() { reads.registry++; return [{ id: "fallback" }]; },
      prepareCall(config, signal, configure) {
        const result = configure(config, model);
        preparations.push({ config, signal });
        return { config: result, stream(options) { calls.push(options); return stream(options, send); } };
      }
    }
  });
  apply(ctx, { ...options, spawnHelper() { return helper; } });
  await nextTurn();
  send({ type: "ready" });
  await nextTurn();
  const run = (id, action, override) => send({ type: "run", action, requestId: id, text: "private selection", override });
  const metrics = async () => {
    let out;
    await handler({ method: "GET", url: "/dsh-select/api/runtime" }, {
      writeHead(code) { assert.equal(code, 200); },
      end(json) { out = JSON.parse(json); }
    });
    assert.deepEqual(Object.keys(out).sort(), ["ok", "runtime"]);
    return out.runtime.metrics;
  };
  return { ctx, model, reads, calls, preparations, frames, send, run, metrics };
}

test("DSH conversation catalog, refresh coalescing, registry fallback and effort priorities", async t => {
  const f = await fixture(t, () => [delta("first"), finish]);
  const catalog = () => f.frames.filter(frame => frame.type === "models").at(-1).catalog;
  const row = () => catalog().groups[0].models[0];
  assert.deepEqual(catalog().defaultSelection, route);
  assert.deepEqual(row().reasoning.efforts.map(e => e.id), ["high", "off", "low"]);
  assert.equal(row().reasoning.defaultEffort, undefined);
  const warm = { type: "warm", action: "translate", textLength: "private selection".length };
  f.send(warm);
  await nextTurn();
  assert.equal(f.calls.length, 0);
  assert.deepEqual(f.preparations[0].config, { ...route, reasoningEffort: "off" });
  f.run("t", "translate");
  f.run("e", "explain");
  f.run("o", "optimize");
  f.run("manual", "explain", { ...route, reasoningEffort: "high" });
  await nextTurn();
  assert.equal((await f.metrics()).hits, 1);
  assert.equal(f.calls.length, 4);
  assert.deepEqual(f.calls.map(c => c.reasoningEffort).sort(), ["high", "low", "off", "off"]);
  assert.ok(f.calls.every(c => !c.sessionId && !c.tools && (c.reasoningEffort === "off" || !c.maxTokens)));
  assert.deepEqual(f.reads, { picker: 1, registry: 0 });
  f.send(warm);
  await nextTurn();
  f.model.reasoning.efforts = ["high", "low"];
  f.ctx.emit("llm/models-updated");
  f.ctx.emit("settings/document-updated");
  f.ctx.emit("credentials/record-updated");
  await nextTurn();
  assert.ok(f.preparations.at(-1).signal.aborted);
  assert.deepEqual(f.reads, { picker: 2, registry: 0 });
  assert.deepEqual(row().reasoning.efforts.map(e => e.id), ["high", "low"]);
  f.run("no-off", "translate");
  await nextTurn();
  assert.equal(f.calls.at(-1).reasoningEffort, "low");
  f.ctx.modelController.catalog = () => { throw Error("unavailable"); };
  f.ctx.emit("llm/adapters-updated");
  await nextTurn();
  assert.equal(row().id, "fallback");
  assert.equal(f.reads.registry, 1);
});

test("a legacy streaming host only gets the short output cap for a known non-thinking tier", async t => {
  const f = await fixture(t, () => []);
  const calls = [];
  delete f.ctx.llm.prepareCall;
  f.ctx.llm.stream = options => { calls.push(options); return [delta("text"), finish]; };
  f.run("known", "translate");
  await nextTurn();
  assert.equal(calls[0].reasoningEffort, "off");
  assert.equal(calls[0].maxTokens, 512);
  delete f.model.reasoning;
  f.ctx.emit("llm/models-updated");
  await nextTurn();
  f.run("unknown", "translate");
  await nextTurn();
  assert.equal(calls[1].reasoningEffort, undefined);
  assert.equal(calls[1].maxTokens, undefined);
});

test("a provider retry interval is local to one route and never replays a selection", async t => {
  const initial = Date.now();
  let time = initial;
  t.mock.method(Date, "now", () => time);
  const f = await fixture(t, function* (call) {
    if (call.model === "chat" && time === initial) {
      yield { type: "finish", reason: { kind: "error", failure: {
        code: "RATE_LIMIT", status: 429, providerRetryAfterMs: 29000, message: "private details"
      } } };
    } else {
      yield delta("ok");
      yield finish;
    }
  });
  f.run("first", "translate");
  await nextTurn();
  assert.match(f.frames.at(-1).message, /429.*29 秒/);
  assert.doesNotMatch(f.frames.at(-1).message, /private/);
  time += 5000;
  f.send({ type: "warm", action: "translate", textLength: 2 });
  f.run("same", "explain");
  await nextTurn();
  assert.match(f.frames.at(-1).message, /24 秒/);
  assert.equal(f.preparations.length, 1);
  assert.equal(f.calls.length, 1);
  f.run("other", "explain", { ...route, model: "other" });
  await nextTurn();
  assert.equal(f.frames.at(-1).type, "done");
  time += 24000;
  await nextTurn();
  assert.equal(f.calls.length, 2);
  f.run("manual", "translate");
  await nextTurn();
  assert.equal(f.calls.length, 3);
  assert.equal(f.frames.at(-1).type, "done");
  assert.equal((await f.metrics()).rateLimits, 1);
});

test("an exception without a retry delay leaves manual retry available", async t => {
  const f = await fixture(t, function* () {
    if (f.calls.length === 1) throw Object.assign(Error("private"), { failure: { code: "RATE_LIMIT" } });
    yield delta("ok");
    yield finish;
  });
  f.run("limited", "translate");
  await nextTurn();
  assert.match(f.frames.at(-1).message, /429.*稍后/);
  f.run("retry", "translate");
  await nextTurn();
  assert.equal(f.frames.at(-1).type, "done");
  assert.equal(f.calls.length, 2);
});

test("a silent start gets one status, cleared on reply and never sent after cancellation", async t => {
  const f = await fixture(t, async function* (call) {
    if (call.reasoningEffort === "low") yield { type: "reasoning-delta", text: "hidden" };
    await wait(25);
    yield delta("text");
    yield finish;
  }, { slowStatusMs: 5 });
  f.run("waiting", "translate");
  f.run("thinking", "optimize");
  f.run("stopped", "explain");
  f.send({ type: "cancel", requestId: "stopped" });
  await nextTurn();
  await wait(50);
  const progress = f.frames.filter(m => m.type === "progress");
  assert.deepEqual(progress.map(m => m.requestId), ["waiting", "waiting"]);
  assert.match(progress[0].message, /尚未响应/);
  assert.equal(progress[1].message, "");
  assert.ok(!f.frames.some(m => m.requestId === "stopped"));
  assert.equal(f.calls.length, 2);
});

test("first visible text is immediate, bursts flush before finish, error and cancellation stay isolated", async t => {
  let firstSent = false;
  const f = await fixture(t, function* (call, send) {
    yield { type: "reasoning-delta", text: "private reasoning" };
    yield delta("\n ");
    yield delta("first");
    firstSent = f.frames.at(-1)?.text === "\n first";
    for (let i = 0; i < 100; i++) yield delta("x");
    if (call.reasoningEffort === "high") throw Error("failed");
    if (call.reasoningEffort === "low") send({ type: "cancel", requestId: "cancel" });
    yield finish;
  });
  const replies = id => f.frames.filter(frame => frame.requestId === id);
  f.run("success", "translate");
  await nextTurn();
  assert.ok(firstSent);
  assert.deepEqual(replies("success").map(m => m.type), ["reasoning", "delta", "delta", "done"]);
  assert.equal(replies("success")[2].text, "x".repeat(100));
  const { timing, firstTextMs } = await f.metrics();
  assert.equal(timing.prepareMs + timing.responseMs + timing.reasoningMs, firstTextMs);
  assert.equal(timing.effort, "off");
  assert.equal(timing.action, "translate");
  assert.ok(timing.sawReasoning);
  const ack = (requestId, elapsedMs) => f.send({ type: "firstRendered", requestId, elapsedMs });
  ack("other", 33);
  ack("success", -1);
  assert.equal((await f.metrics()).timing.renderedMs, null);
  ack("success", 45);
  ack("success", 66);
  assert.equal((await f.metrics()).timing.renderedMs, 45);
  f.run("cancel", "optimize");
  f.run("error", "translate", { reasoningEffort: "high" });
  await nextTurn();
  assert.deepEqual(replies("cancel").map(m => m.type), ["reasoning", "delta"]);
  assert.deepEqual(replies("error").map(m => m.type), ["reasoning", "delta", "delta", "error"]);
  assert.equal(replies("error")[2].text, "x".repeat(100));
  ack("success", 99);
  const stats = await f.metrics();
  assert.equal(stats.timing.renderedMs, null);
  assert.equal(stats.failures, 1);
  assert.equal(stats.completed, 1);
  assert.doesNotMatch(JSON.stringify([stats, f.frames]), /private (reasoning|selection)/);
});
