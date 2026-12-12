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
  } finally {
    await plugin.dispose();
    releaseAdapter();
    pipe.stdout.end();
  }
});
