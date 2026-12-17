import assert from "node:assert/strict";
import { execFile, spawn } from "node:child_process";
import { once } from "node:events";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { createInterface } from "node:readline";
import test from "node:test";
import { fileURLToPath, pathToFileURL } from "node:url";
import { promisify } from "node:util";
import { compileNative } from "../lib/runtime-builder.js";

test("native build cache tracks every module and the shared templates", {
  skip: process.platform !== "win32", timeout: 100000
}, async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-build-"));
  const previousHome = process.env.DSH_HOME;
  try {
    const root = path.join(dir, "本地插件, v1");
    fs.mkdirSync(root);
    for (const entry of ["lib", "native", "package.json"]) {
      fs.cpSync(new URL("../" + entry, import.meta.url), path.join(root, entry), { recursive: true });
    }
    process.env.DSH_HOME = path.join(dir, "home");
    const builder = await import(pathToFileURL(path.join(root, "lib/runtime-builder.js")));
    const first = await builder.ensureHelperExecutable();
    assert.equal(first.rebuilt, true);
    assert.equal((await builder.ensureHelperExecutable()).rebuilt, false);
    const files = fs.readdirSync(path.join(root, "native")).filter((f) => f.endsWith(".cs"));
    for (const file of [...files.map((f) => "native/" + f), "lib/templates.json"]) {
      const source = path.join(root, file);
      const before = fs.readFileSync(source);
      fs.appendFileSync(source, "\n");
      assert.equal(builder.getRuntimeStatus().needsRebuild, true, file);
      fs.writeFileSync(source, before);
      assert.equal(builder.getRuntimeStatus().needsRebuild, false, file);
    }
    fs.unlinkSync(path.join(root, "native/Models.cs"));
    assert.equal(builder.getRuntimeStatus().needsRebuild, true);
    await assert.rejects(builder.ensureHelperExecutable(), /Models\.cs/);
    assert.ok(fs.existsSync(first.exePath), "a failed rebuild preserves the existing executable");
  } finally {
    if (previousHome === undefined) delete process.env.DSH_HOME;
    else process.env.DSH_HOME = previousHome;
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test("native Windows helper", {
  skip: process.platform !== "win32", timeout: 100000
}, async (t) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-native-"));
  try {
    const exe = path.join(dir, "NativeChecks.exe");
    const checks = fileURLToPath(new URL("./NativeChecks.cs", import.meta.url));
    await compileNative(exe, ["/main:DshSelect.NativeChecks", checks]);
    const run = (args) => promisify(execFile)(exe, args, { windowsHide: true, timeout: 15000 });
    await t.test("effort capsule, hit testing and continuous drag across four DPI scales", () => run(["slider"]));
    await t.test("monochrome menu layout, hover and submenu clicks at four DPI scales", () => run(["menus"]));
    await t.test("settings wait for confirmation and retain drafts on write failure", () => run(["settings"]));
    await t.test("templates, conversation limits, retry, partial output and clipboard guards", () => run(["window"]));
    await t.test("preview stays idle while waiting and batches streaming updates", () => run(["render"]));
    await t.test("an immediate reply during window creation is painted and acknowledged once", async (t) => {
      const child = spawn(exe, ["pipe"], { windowsHide: true, timeout: 15000 });
      const closed = once(child, "close");
      const send = (value) => child.stdin.write(JSON.stringify(value) + "\n");
      let error = "", painted = 0, requestId;
      child.stderr.setEncoding("utf8").on("data", s => { error += s; });
      try {
        for await (const line of createInterface({ input: child.stdout })) {
          const frame = JSON.parse(line);
          if (frame.type === "ready") {
            send({ type: "config", hotkeysEnabled: false });
            send({ type: "preview", action: "translate", text: "Hello" });
          } else if (frame.type === "run") {
            assert.equal(frame.text, "Hello");
            assert.equal(requestId, undefined);
            requestId = frame.requestId;
            send({ type: "delta", requestId, text: "\n " });
            send({ type: "delta", requestId, text: "你" });
            send({ type: "delta", requestId, text: "好" });
            send({ type: "done", requestId, provider: "fixture", model: "text" });
          } else if (frame.type === "firstRendered") {
            assert.deepEqual(Object.keys(frame).sort(), ["elapsedMs", "requestId", "type"]);
            assert.equal(frame.requestId, requestId);
            assert.ok(Number.isSafeInteger(frame.elapsedMs) && frame.elapsedMs >= 0);
            if (++painted === 1) child.stdin.end(JSON.stringify({ type: "shutdown" }) + "\n");
          }
        }
        const [code] = await closed;
        if (code === 77) return t.skip("Cannot create an isolated preview desktop in this session.");
        assert.equal(code, 0, error || "preview timed out");
        assert.equal(painted, 1);
      } finally {
        if (child.exitCode === null && child.signalCode === null) child.kill();
        await closed;
      }
    });
    await t.test("Windows UI Automation reads selections and excludes carets and passwords", () => run(["selection"]));
    await t.test("Win32 clipboard round trip on a private window station", async (t) => {
      try {
        await run(["clipboard"]);
      } catch (err) {
        if (err.code !== 77) throw err;
        t.skip("This Windows session cannot create a fresh window station for an isolated clipboard.");
      }
    });
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test("WebView2 reads the selected paragraph when keyboard focus stays on a button", {
  skip: process.platform !== "win32", timeout: 100000
}, async (t) => {
  const sdk = process.env.DSH_SELECT_WEBVIEW2_DIR;
  const names = ["Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll"];
  if (!sdk || !names.every(name => fs.existsSync(path.join(sdk, name)))) {
    return t.skip("Optional WebView2 test SDK not installed");
  }
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "dsh-select-webview-"));
  try {
    const exe = path.join(dir, "WebSelectionChecks.exe");
    for (const name of names) fs.copyFileSync(path.join(sdk, name), path.join(dir, name));
    await compileNative(exe, ["/main:DshSelect.WebSelectionChecks",
      fileURLToPath(new URL("./WebSelectionChecks.cs", import.meta.url)),
      ...names.slice(0, 2).map(name => "/r:" + path.join(dir, name))]);
    await promisify(execFile)(exe, [], { windowsHide: true, timeout: 15000 });
  } finally {
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 8, retryDelay: 150 });
  }
});
