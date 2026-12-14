import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import fs from "node:fs";
import { createRequire } from "node:module";
import os from "node:os";
import path from "node:path";
import readline from "node:readline";
import { PassThrough } from "node:stream";
import test from "node:test";
import { pathToFileURL } from "node:url";
import { apply } from "../lib/index.js";
import { createSessionSaver, listWorkspaces } from "../lib/conversation.js";

// Use the user's installed SDK with an in-memory adapter. No provider credentials or
// network requests are involved. An explicit SDK location must resolve successfully.
function findDshPackage() {
  if (process.env.DSH_TEST_PACKAGE_ROOT) return path.resolve(process.env.DSH_TEST_PACKAGE_ROOT, "package.json");
  try { return createRequire(import.meta.url).resolve("@deepseek-ai/dsh/package.json"); } catch {}
  const prefixes = [process.env.npm_config_global_prefix, process.env.APPDATA && path.join(process.env.APPDATA, "npm")];
  for (const prefix of prefixes.filter(Boolean)) {
    for (const subdir of ["node_modules", "lib/node_modules"]) {
      const pkg = path.join(prefix, subdir, "@deepseek-ai", "dsh", "package.json");
      if (fs.existsSync(pkg)) return pkg;
    }
  }
}

const pkg = findDshPackage();
test("Cordis alone starts and stops one helper per activation, even after a legacy opt-out", {
  skip: pkg ? false : "No local DSH SDK found", timeout: 10000
}, async (t) => {
  const { Context } = await import(pathToFileURL(createRequire(pkg).resolve("@deepseek-ai/cordis")));
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-lifecycle-"));
  const previousHome = process.env.DSH_HOME;
  process.env.DSH_HOME = tmp;
  t.after(() => {
    if (previousHome === undefined) delete process.env.DSH_HOME;
    else process.env.DSH_HOME = previousHome;
    fs.rmSync(tmp, { recursive: true, force: true });
  });
  const ctx = new Context();
  const file = path.join(tmp, "dsh-select", "settings.json");
  const legacy = JSON.stringify({ enabled: false, triggerMode: "ctrl", actions: { explain: { enabled: false } } });
  fs.mkdirSync(path.dirname(file));
  fs.writeFileSync(file, legacy);
  let spawns = 0;
  for (let activation = 1; activation <= 2; activation++) {
    const frames = [];
    const child = Object.assign(new EventEmitter(), { stdin: new PassThrough(), stdout: new PassThrough(), pid: activation });
    child.stdin.on("data", line => {
      const message = JSON.parse(line);
      frames.push(message);
      if (message.type === "shutdown") child.emit("exit", 0);
    });
    const plugin = ctx.plugin(host => apply(host, { spawnHelper() {
      spawns++;
      setImmediate(() => child.stdout.write(JSON.stringify({ type: "ready" }) + "\n"));
      return child;
    } }));
    try {
      await plugin;
      await new Promise(setImmediate);
      assert.equal(spawns, activation);
      const config = frames.find(msg => msg.type === "config");
      assert.equal(config.triggerMode, "ctrl");
      assert.equal(config.hotkeysEnabled, false);
      assert.equal(config.actionConfigs.explain.enabled, false);
      assert.ok(!Object.hasOwn(config, "enabled"));
    } finally {
      await plugin.dispose();
      child.stdout.end();
    }
    assert.equal(frames.filter(m => m.type === "shutdown").length, 1);
    assert.equal(child.stdin.writableEnded, true);
    assert.equal(fs.readFileSync(file, "utf8"), legacy, "loading never rewrites personal settings");
  }
});

test("three selection actions through installed Cordis and DSH LlmRuntime", {
  skip: pkg ? false : "No local DSH SDK found", timeout: 10000
}, async (t) => {
  const requireDsh = createRequire(pkg);
  const { Context } = await import(pathToFileURL(requireDsh.resolve("@deepseek-ai/cordis")));
  const { LlmAdapter, LlmRuntime } = await import(pathToFileURL(requireDsh.resolve("@deepseek-ai/dsh-llm")));
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-sdk-"));
  const previousHome = process.env.DSH_HOME;
  process.env.DSH_HOME = tmp;
  const ctx = new Context();
  const llm = ctx.plugin(LlmRuntime);
  t.after(async () => {
    await llm.dispose();
    if (previousHome === undefined) delete process.env.DSH_HOME;
    else process.env.DSH_HOME = previousHome;
    fs.rmSync(tmp, { recursive: true, force: true });
  });
  await llm;
  const calls = [];
  class FixtureAdapter extends LlmAdapter {
    async listModels(provider) {
      return [{ provider, id: "fixture", name: "Fixture" }];
    }
    async resolveModel(provider, id) {
      return { provider, id, name: id, defaultMaxTokens: 1024 };
    }
    async *stream(options) {
      calls.push(options);
      yield { type: "text-delta", index: 0, text: "fixture output" };
      yield { type: "finish", reason: { kind: "stop" } };
    }
  }
  const releaseAdapter = ctx.llm.registerAdapter(["local-fixture"], new FixtureAdapter());
  const pipe = new EventEmitter();
  pipe.pid = 1;
  pipe.stdin = new PassThrough();
  pipe.stdout = new PassThrough();
  const replies = readline.createInterface({ input: pipe.stdin })[Symbol.asyncIterator]();
  pipe.kill = () => { pipe.killed = true; pipe.emit("exit", 0); };
  pipe.stdin.on("end", pipe.kill);
  function send(msg) { pipe.stdout.write(JSON.stringify(msg) + "\n"); }
  async function receive(match) {
    while (true) {
      const line = await replies.next();
      assert.equal(line.done, false, "helper pipe closed before a reply");
      const msg = JSON.parse(line.value);
      if (msg.type === "error") assert.fail(msg.message);
      if (match(msg)) return msg;
    }
  }
  const plugin = ctx.plugin((host) => apply(host, { spawnHelper: () => {
    setImmediate(() => send({ type: "ready", pid: pipe.pid }));
    return pipe;
  } }));
  try {
    await receive((m) => m.type === "models" && m.catalog.groups.length > 0);
    for (const [action, text] of [["translate", "sample"], ["explain", "闭包"], ["optimize", "整理会议纪要"]]) {
      send({ type: "warm", textLength: text.length });
      send({ type: "run", action, text, requestId: action });
      const delta = await receive((m) => m.requestId === action && m.type === "delta");
      assert.equal(delta.text, "fixture output");
      await receive((m) => m.requestId === action && m.type === "done");
      assert.equal(calls.at(-1).messages[0].content[0].text, text);
      assert.equal(calls.at(-1).sessionId, undefined);
    }
    assert.deepEqual(calls.map((c) => c.maxTokens), [512, 640, 768]);
    assert.equal(new Set(calls.map((c) => c.system)).size, 3);
    send({ type: "run", action: "optimize", text: "整理会议纪要", requestId: "follow",
      followup: "进一步精简", turns: [{ question: "整理会议纪要", answer: "fixture output", provider: "local-fixture", model: "fixture" }] });
    await receive((m) => m.requestId === "follow" && m.type === "done");
    assert.deepEqual(calls.at(-1).messages.map(m => m.role), ["user", "assistant", "user"]);
    assert.equal(calls.at(-1).messages[2].content[0].text, "进一步精简");
    assert.equal(calls.at(-1).sessionId, undefined);
  } finally {
    await plugin.dispose();
    releaseAdapter();
    pipe.stdout.end();
  }
});

test("opt-in save creates a reopenable DSH v4 session in the selected real workspace", {
  skip: pkg ? false : "No local DSH SDK found", timeout: 18000
}, async (t) => {
  const requireDsh = createRequire(pkg);
  const sdk = (name) => import(pathToFileURL(requireDsh.resolve("@deepseek-ai/" + name)));
  const { Context } = await sdk("cordis");
  const ctx = new Context();
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-history-"));
  const fibers = [];
  t.after(async () => {
    try { for (const f of fibers.reverse()) await f.dispose(); }
    finally { fs.rmSync(dir, { recursive: true, force: true, maxRetries: 4 }); }
  });
  for (const [id, config] of [
    ["dsh-storage"], ["dsh-storage-json", { root: path.join(dir, "storage") }],
    ["dsh-storage-domain", { backend: "json" }],
    ["dsh-session-persistence-jsonl", { root: path.join(dir, "sessions") }], ["dsh-workspace"]
  ]) {
    const mod = await sdk(id);
    const fiber = ctx.plugin(mod.default || mod, config);
    fibers.push(fiber);
    await fiber;
  }
  const workspace = await ctx.workspaceRegistry.create(dir, "测试工作区");
  assert.equal(listWorkspaces(ctx)[0].id, workspace.id);
  assert.equal((await ctx.sessionPersistence.list()).length, 0);
  const save = createSessionSaver();
  const request = { saveId: "b".repeat(32), workspaceId: workspace.id, title: "划词 · 中文标题",
    turns: ["说明含义", "举例说明"].map(question => ({
      question, answer: "测试解答", provider: "fixture", model: "text", reasoning: "private"
    })) };
  const id = await save(ctx, request);
  assert.equal(await save(ctx, request), id);
  assert.deepEqual([...workspace.sessionIds], [id]);
  assert.equal((await ctx.sessionPersistence.list()).length, 1);
  const reader = await ctx.sessionPersistence.open(id, "read");
  try {
    const { events } = await reader.read();
    const { Session, SESSION_FORMAT_VERSION, deriveEventMessage } = await sdk("dsh-session");
    assert.equal(reader.header.id, id);
    assert.equal(reader.header.version, SESSION_FORMAT_VERSION);
    if (Session?.create) {
      assert.ok(Session.create(id, events, reader.header));
    } else {
      // DSH 0.3 moved session replay to the store. Validate the reopened log
      // and verify that the SDK projects both turns in their original order.
      const { validateSessionLog } = await sdk("dsh-session-store");
      validateSessionLog(reader.header, events);
      const messages = events.map(event => deriveEventMessage(event)).filter(Boolean);
      assert.deepEqual(messages.map(m => [m.role, m.content[0].text]),
        request.turns.flatMap(t => [["user", t.question], ["assistant", t.answer]]));
    }
    assert.equal(events.filter(e => e.type === "turn/end").length, 2);
    assert.equal(events.find(e => e.type === "session/title").data.title, request.title);
    assert.equal(events.filter(e => e.type === "user/message")[1].data.content[0].text, "举例说明");
    assert.equal(JSON.stringify(events).includes("private"), false);
  } finally { await reader.close(); }
});
