import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { execFile } from "node:child_process";
import { fileURLToPath } from "node:url";
import { getRuntimeDir } from "./defaults.js";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const BUILD_VERSION = "v8-dsh-select-resize-autoheight";
const PKG_ROOT = path.resolve(__dirname, "..");
const NATIVE_DIR = path.join(PKG_ROOT, "native");
const SOURCE_CS = path.join(NATIVE_DIR, "DshSelect.cs");

function runPowerShell(script, timeoutMs = 90000) {
  return new Promise((resolve, reject) => {
    const encoded = Buffer.from(script, "utf16le").toString("base64");
    execFile(
      "powershell.exe",
      ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded],
      { windowsHide: true, timeout: timeoutMs, maxBuffer: 4 * 1024 * 1024 },
      (err, stdout, stderr) => {
        if (err) {
          const detail = (stderr || stdout || err.message || "").trim();
          reject(new Error(detail || `PowerShell exited with code ${err.code}`));
          return;
        }
        resolve({ stdout: String(stdout || ""), stderr: String(stderr || "") });
      }
    );
  });
}

function psQuote(value) {
  return `'${String(value).replace(/'/g, "''")}'`;
}

export function getHelperExePath() {
  return path.join(getRuntimeDir(), "DshSelect.exe");
}

export function getSourceFingerprint() {
  if (!fs.existsSync(SOURCE_CS)) return "";
  const hash = crypto.createHash("sha256");
  hash.update(BUILD_VERSION);
  hash.update(fs.readFileSync(SOURCE_CS));
  return hash.digest("hex").slice(0, 16);
}

export function getRuntimeStatus() {
  const runtimeDir = getRuntimeDir();
  const exePath = getHelperExePath();
  const metaPath = path.join(runtimeDir, "build-meta.json");

  let builtHash = "";
  try {
    if (fs.existsSync(metaPath)) {
      builtHash = JSON.parse(fs.readFileSync(metaPath, "utf8")).sourceHash || "";
    }
  } catch {
    builtHash = "";
  }

  const currentHash = getSourceFingerprint();
  const exeExists = fs.existsSync(exePath);

  return {
    platform: process.platform,
    supported: process.platform === "win32",
    runtimeDir,
    exePath,
    exeReady: exeExists,
    needsRebuild: Boolean(!exeExists || (currentHash && builtHash !== currentHash))
  };
}

let inflightBuild = null;
let buildSeq = 0;

export async function ensureHelperExecutable({ force = false } = {}) {
  if (process.platform !== "win32") {
    throw new Error("DSH Select native helper is currently only supported on Windows.");
  }
  if (!fs.existsSync(SOURCE_CS)) {
    throw new Error(`Missing native source file: ${SOURCE_CS}`);
  }

  while (inflightBuild) {
    if (!force) return inflightBuild;
    try {
      await inflightBuild;
    } catch {
      // proceed with forced rebuild if prior build failed
    }
  }

  const status = getRuntimeStatus();
  if (!force && status.exeReady && !status.needsRebuild) {
    return { rebuilt: false, exePath: status.exePath };
  }

  const buildPromise = (async () => {
    const runtimeDir = getRuntimeDir();
    fs.mkdirSync(runtimeDir, { recursive: true });

    const exePath = getHelperExePath();
    buildSeq += 1;
    const tmpExePath = path.join(runtimeDir, `DshSelect.${process.pid}.${buildSeq}.new.exe`);

    const compileScript = `
$ErrorActionPreference = 'Stop'
$fw64 = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319'
$csc = Join-Path $fw64 'csc.exe'
$wpf = Join-Path $fw64 'WPF'
if (-not (Test-Path $csc)) { throw 'Missing 64-bit .NET Framework csc.exe' }
$uiaClient = Join-Path $wpf 'UIAutomationClient.dll'
$uiaTypes  = Join-Path $wpf 'UIAutomationTypes.dll'
$argsList = @(
  '/nologo',
  '/target:winexe',
  '/platform:x64',
  '/optimize+',
  '/debug-',
  '/utf8output',
  ('/out:' + ${psQuote(tmpExePath)}),
  '/r:System.dll',
  '/r:System.Core.dll',
  '/r:System.Drawing.dll',
  '/r:System.Windows.Forms.dll',
  '/r:System.Web.Extensions.dll'
)
if (Test-Path $uiaClient) { $argsList += ('/r:' + $uiaClient) }
if (Test-Path $uiaTypes)  { $argsList += ('/r:' + $uiaTypes) }
$argsList += ${psQuote(SOURCE_CS)}
$out = & $csc @argsList 2>&1
if ($LASTEXITCODE -ne 0) {
  throw ("csc failed ($LASTEXITCODE): " + ($out -join [Environment]::NewLine))
}
`;

    try {
      await runPowerShell(compileScript, 90000);

      // Clean up any stale rotated executables from earlier live upgrades
      try {
        for (const f of fs.readdirSync(runtimeDir)) {
          if (/^DshSelect\.old\..*\.exe$/i.test(f)) {
            try { fs.unlinkSync(path.join(runtimeDir, f)); } catch {}
          }
        }
      } catch {}

      let swapped = false;
      try {
        fs.renameSync(tmpExePath, exePath);
        swapped = true;
      } catch {
        try {
          if (fs.existsSync(exePath)) {
            // Windows allows renaming a currently running executable even when deletion is blocked
            const oldExePath = path.join(runtimeDir, `DshSelect.old.${Date.now()}.exe`);
            fs.renameSync(exePath, oldExePath);
          }
          fs.renameSync(tmpExePath, exePath);
          swapped = true;
        } catch {
          if (!fs.existsSync(exePath)) {
            throw new Error("Unable to place compiled DshSelect.exe");
          }
        }
      }

      if (swapped) {
        fs.writeFileSync(
          path.join(runtimeDir, "build-meta.json"),
          JSON.stringify(
            {
              sourceHash: getSourceFingerprint(),
              builtAt: new Date().toISOString()
            },
            null,
            2
          ) + "\n",
          "utf8"
        );
      }

      return { rebuilt: swapped, exePath };
    } finally {
      try {
        if (fs.existsSync(tmpExePath)) fs.unlinkSync(tmpExePath);
      } catch {}
    }
  })();

  inflightBuild = buildPromise;
  try {
    return await buildPromise;
  } finally {
    if (inflightBuild === buildPromise) inflightBuild = null;
  }
}
