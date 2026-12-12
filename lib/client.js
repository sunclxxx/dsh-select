window.__ModuleLoader__.load({
  id: "dsh-select",
  factory: (require) => {
    var module = { exports: {} };
    var exports = module.exports;
    Object.defineProperty(exports, Symbol.toStringTag, { value: "Module" });

    const React = require("react");
    const h = React.createElement;
    const { useState, useEffect, useCallback, useRef } = React;

    const STYLE_ID = "dsh-select-codex-style";
    const API_BASE = "/dsh-select/api";

    let authoritativeLocale = "";
    const localeListeners = new Set();

    function extractLocaleCode(snapshot) {
      if (!snapshot) return "";
      if (typeof snapshot === "string") return snapshot.trim();
      const candidate =
        snapshot.active ||
        snapshot.locale ||
        snapshot.language ||
        snapshot.lang ||
        "";
      return typeof candidate === "string" ? candidate.trim() : "";
    }

    function notifyLocaleListeners() {
      for (const fn of localeListeners) {
        try {
          fn();
        } catch {
          // ignore listener errors
        }
      }
    }

    function setAuthoritativeLocale(next) {
      const code = extractLocaleCode(next);
      if (!code || code === authoritativeLocale) return;
      authoritativeLocale = code;
      notifyLocaleListeners();
    }

    function isZhLocale() {
      const docLang =
        typeof document !== "undefined" && document.documentElement
          ? document.documentElement.lang
          : "";
      const navLang =
        typeof navigator !== "undefined" ? navigator.language : "";
      const lang = (authoritativeLocale || docLang || navLang || "zh").toLowerCase();
      return lang.startsWith("zh");
    }

    let lastSyncedThemeMode = null;

    function detectDshThemePreference() {
      if (typeof document !== "undefined") {
        const src =
          document.documentElement &&
          document.documentElement.dataset &&
          document.documentElement.dataset.dsThemeSource;
        if (src === "system" || src === "dark" || src === "light") return src;
      }
      return null;
    }

    function detectDshDark() {
      if (typeof document === "undefined" || !document.body) return true;
      if (document.body.hasAttribute("data-ds-dark-theme")) {
        const val = document.body.getAttribute("data-ds-dark-theme");
        return val !== "false" && val !== "0";
      }
      if (document.documentElement.classList.contains("dark")) return true;
      return window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches;
    }

    function syncDshThemeToHost(modeOverride) {
      let mode = null;
      if (modeOverride === "dark" || modeOverride === "light" || modeOverride === "system") {
        mode = modeOverride;
      } else {
        mode = detectDshThemePreference();
      }
      const payload = mode ? { mode } : { resolvedDark: detectDshDark() };
      const cacheKey = mode || (payload.resolvedDark ? "resolved:dark" : "resolved:light");
      if (cacheKey === lastSyncedThemeMode) return;
      lastSyncedThemeMode = cacheKey;

      fetch(API_BASE + "/theme", {
        method: "POST",
        credentials: "same-origin",
        headers: { "content-type": "application/json" },
        body: JSON.stringify(payload)
      }).catch(() => {
        lastSyncedThemeMode = null;
      });
    }

    function syncFromThemeSnapshot(snapshot) {
      if (!snapshot) return;
      if (snapshot.preference === "system") {
        syncDshThemeToHost("system");
        return;
      }
      const scheme = snapshot.active && snapshot.active.colorScheme;
      if (scheme === "dark" || scheme === "light") {
        syncDshThemeToHost(scheme);
      } else if (snapshot.preference === "dark" || snapshot.preference === "light") {
        syncDshThemeToHost(snapshot.preference);
      }
    }

    function ensureStyles() {
      if (document.getElementById(STYLE_ID)) return;
      const style = document.createElement("style");
      style.id = STYLE_ID;
      style.textContent = `
.dsel-wrap {
  --dsel-ink: #111114;
  --dsel-surface: var(--dsw-alias-bg-layer-3, #fafafa);
  --dsel-surface-subtle: var(--dsw-alias-bg-layer-2, #f3f3f6);
  --dsel-input-bg: var(--dsw-alias-bg-layer-1, #ffffff);
  --dsel-border: var(--dsw-alias-border-l2, rgba(0, 0, 0, 0.09));
  --dsel-border-soft: var(--dsw-alias-border-l1, rgba(0, 0, 0, 0.06));
  --dsel-text: var(--dsw-alias-label-primary, #111114);
  --dsel-muted: var(--dsw-alias-label-tertiary, #71717a);
  --dsel-switch-off: rgba(113, 113, 122, 0.28);
  --dsel-switch-on: #111114;
  --dsel-thumb-on: #ffffff;
  --dsel-btn-primary-bg: #111114;
  --dsel-btn-primary-fg: #ffffff;
  --dsel-btn-primary-hover: #27272c;
  --dsel-accent: #1976d2;
  --dsel-accent-text: #1976d2;
  --dsel-accent-soft: rgba(25, 118, 210, 0.1);
  --dsel-accent-border: rgba(25, 118, 210, 0.36);
  --dsel-slider-track: #e5e7eb;
  --dsel-slider-fill: #1976d2;
  --dsel-slider-fill-locked: #94a3b8;
  --dsel-slider-dot-filled: rgba(12, 45, 95, 0.45);
  --dsel-slider-dot-empty: #9ca3af;
  --dsel-slider-thumb-bg: #ffffff;
  --dsel-slider-thumb-border: #d1d5db;
  --dsel-slider-thumb-halo: rgba(25, 118, 210, 0.18);
  --dsel-tooltip-bg: #18181b;
  --dsel-tooltip-fg: #ffffff;
  --dsel-custom-bg: rgba(245, 158, 11, 0.12);
  --dsel-custom-fg: #b45309;
  --dsel-custom-border: rgba(245, 158, 11, 0.34);
  display: flex;
  flex-direction: column;
  gap: 20px;
  width: 100%;
  max-width: 720px;
  padding-bottom: 28px;
}
body[data-ds-dark-theme]:not([data-ds-dark-theme="false"]):not([data-ds-dark-theme="0"]) .dsel-wrap {
  --dsel-ink: #f4f4f6;
  --dsel-surface: var(--dsw-alias-bg-layer-3, #1e1e24);
  --dsel-surface-subtle: var(--dsw-alias-bg-layer-2, #25252d);
  --dsel-input-bg: var(--dsw-alias-bg-layer-1, #18181c);
  --dsel-border: var(--dsw-alias-border-l2, rgba(255, 255, 255, 0.12));
  --dsel-border-soft: var(--dsw-alias-border-l1, rgba(255, 255, 255, 0.07));
  --dsel-text: var(--dsw-alias-label-primary, #f4f4f6);
  --dsel-muted: var(--dsw-alias-label-tertiary, #a1a1aa);
  --dsel-switch-off: rgba(161, 161, 170, 0.24);
  --dsel-switch-on: #f4f4f6;
  --dsel-thumb-on: #0d0d0f;
  --dsel-btn-primary-bg: #f4f4f6;
  --dsel-btn-primary-fg: #0d0d0f;
  --dsel-btn-primary-hover: #e2e2e8;
  --dsel-accent: #2f81f7;
  --dsel-accent-text: #4f9cf9;
  --dsel-accent-soft: rgba(79, 156, 249, 0.15);
  --dsel-accent-border: rgba(79, 156, 249, 0.42);
  --dsel-slider-track: #2b2c35;
  --dsel-slider-fill: #2f81f7;
  --dsel-slider-fill-locked: #525866;
  --dsel-slider-dot-filled: rgba(255, 255, 255, 0.65);
  --dsel-slider-dot-empty: #6b6d7c;
  --dsel-slider-thumb-bg: #f8fafc;
  --dsel-slider-thumb-border: #474b59;
  --dsel-slider-thumb-halo: rgba(79, 156, 249, 0.28);
  --dsel-tooltip-bg: #f4f4f6;
  --dsel-tooltip-fg: #111114;
  --dsel-custom-bg: rgba(251, 191, 36, 0.14);
  --dsel-custom-fg: #fbbf24;
  --dsel-custom-border: rgba(251, 191, 36, 0.34);
}
@keyframes dselFadeSlideIn {
  from {
    opacity: 0;
    transform: translateY(-4px);
  }
  to {
    opacity: 1;
    transform: translateY(0);
  }
}
.dsel-subtitle {
  margin: 0;
  font-size: 13px;
  line-height: 20px;
  color: var(--dsel-muted);
}
.dsel-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 12px;
  padding: 14px 16px;
  border: 1px solid var(--dsel-border);
  border-radius: 12px;
  background: var(--dsel-surface);
  transition: border-color 0.18s ease, box-shadow 0.18s ease;
}
.dsel-status-left {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}
.dsel-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  flex: none;
  transition: background-color 0.2s ease, box-shadow 0.2s ease;
}
.dsel-dot-on { background: #22c55e; box-shadow: 0 0 0 3px rgba(34, 197, 94, 0.16); }
.dsel-dot-off { background: #f59e0b; box-shadow: 0 0 0 3px rgba(245, 158, 11, 0.14); }
.dsel-dot-err { background: #ef4444; box-shadow: 0 0 0 3px rgba(239, 68, 68, 0.16); }
.dsel-status-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--dsel-text);
}
.dsel-status-sub {
  font-size: 12px;
  color: var(--dsel-muted);
  font-variant-numeric: tabular-nums;
}
.dsel-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}
.dsel-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  height: 30px;
  padding: 0 12px;
  border-radius: 8px;
  border: 1px solid var(--dsel-border);
  background: transparent;
  color: var(--dsel-text);
  font: inherit;
  font-size: 12px;
  font-weight: 500;
  cursor: pointer;
  transition: background 0.15s ease, border-color 0.15s ease, transform 0.12s ease, opacity 0.15s ease;
}
.dsel-btn:hover:not(:disabled) {
  background: var(--dsw-alias-interactive-bg-hover, rgba(128, 128, 128, 0.1));
}
.dsel-btn:active:not(:disabled) {
  transform: scale(0.98);
}
.dsel-btn:focus-visible,
.dsel-select:focus-visible,
.dsel-input:focus-visible,
.dsel-textarea:focus-visible,
.dsel-switch:focus-visible,
.dsel-tpl-select:focus-visible,
.dsel-notice-close:focus-visible {
  outline: 2px solid var(--dsel-accent);
  outline-offset: 2px;
}
.dsel-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.dsel-btn-primary {
  background: var(--dsel-btn-primary-bg);
  border-color: var(--dsel-btn-primary-bg);
  color: var(--dsel-btn-primary-fg);
}
.dsel-btn-primary:hover:not(:disabled) {
  background: var(--dsel-btn-primary-hover);
  border-color: var(--dsel-btn-primary-hover);
}
.dsel-btn-sm {
  height: 26px;
  padding: 0 9px;
  font-size: 11px;
}
.dsel-btn-dirty {
  box-shadow: 0 0 0 2px var(--dsel-accent-soft);
}
.dsel-dirty-dot {
  width: 5px;
  height: 5px;
  border-radius: 50%;
  background: currentColor;
  opacity: 0.85;
}
.dsel-fold { border-top: 1px solid var(--dsel-border-soft); color: var(--dsel-text); font-size: 13px; }
.dsel-fold > summary { cursor: pointer; padding: 13px 16px; font-weight: 500; }
.dsel-fold[open] > summary, .dsel-fold > summary:hover { background: var(--dsel-surface-subtle); }
.dsel-editor { display: grid; gap: 12px; padding: 12px; background: var(--dsel-surface-subtle); border-radius: 9px; }
.dsel-inline { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.dsel-inline .dsel-field { flex: 1 1 140px; }
.dsel-grid { display: grid; gap: 10px; grid-template-columns: repeat(auto-fit, minmax(min(170px, 100%), 1fr)); }
.dsel-fold .dsel-field { display: grid; gap: 6px; min-width: 0; font-size: 12px; color: var(--dsel-muted); }
.dsel-fold .dsel-input, .dsel-fold .dsel-select { width: 100%; max-width: 100%; min-width: 0; }
.dsel-fold .dsel-select { flex: 1 1 135px; }
.dsel-stat { display: grid; gap: 5px; padding: 10px; background: var(--dsel-surface-subtle); border-radius: 8px; }
.dsel-group {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.dsel-group-label {
  padding: 0 2px;
  font-size: 12px;
  font-weight: 600;
  letter-spacing: 0.01em;
  color: var(--dsel-muted);
}
.dsel-card {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--dsel-border);
  border-radius: 12px;
  background: var(--dsel-surface);
  overflow: hidden;
}
.dsel-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 13px 16px;
  border-bottom: 1px solid var(--dsel-border-soft);
  transition: background 0.14s ease;
}
.dsel-row:last-child {
  border-bottom: none;
}
.dsel-row-col {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 13px 16px;
  border-bottom: 1px solid var(--dsel-border-soft);
  transition: background 0.16s ease;
}
.dsel-row-col-open {
  background: var(--dsel-surface-subtle);
  box-shadow: inset 2px 0 0 var(--dsel-accent);
}
.dsel-row-col:last-child {
  border-bottom: none;
}
.dsel-row-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}
.dsel-row-info {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}
.dsel-row-title {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 7px;
  font-size: 13px;
  font-weight: 500;
  color: var(--dsel-text);
}
.dsel-row-desc {
  font-size: 12px;
  line-height: 17px;
  color: var(--dsel-muted);
}
.dsel-pill {
  display: inline-flex;
  align-items: center;
  height: 19px;
  padding: 0 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 400;
  color: var(--dsel-muted);
  background: var(--dsel-surface-subtle);
  border: 1px solid var(--dsel-border-soft);
  max-width: 240px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.dsel-pill-custom {
  color: var(--dsel-custom-fg);
  background: var(--dsel-custom-bg);
  border-color: var(--dsel-custom-border);
  font-weight: 500;
}
.dsel-ctrl-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
}
.dsel-select {
  height: 30px;
  min-width: 190px;
  max-width: 300px;
  padding: 0 10px;
  border-radius: 8px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-input-bg);
  color: var(--dsel-text);
  font: inherit;
  font-size: 12px;
  outline: none;
  cursor: pointer;
  transition: border-color 0.14s ease;
}
.dsel-select:focus {
  border-color: var(--dsel-ink);
}
.dsel-input {
  flex: 1;
  min-width: 0;
  height: 32px;
  padding: 0 10px;
  border-radius: 8px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-input-bg);
  color: var(--dsel-text);
  font: inherit;
  font-size: 12px;
  outline: none;
  transition: border-color 0.14s ease;
}
.dsel-input:focus {
  border-color: var(--dsel-ink);
}
.dsel-textarea {
  width: 100%;
  box-sizing: border-box;
  min-height: 96px;
  padding: 9px 10px;
  border-radius: 8px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-input-bg);
  color: var(--dsel-text);
  font: inherit;
  font-size: 12px;
  line-height: 18px;
  resize: vertical;
  outline: none;
  transition: border-color 0.14s ease;
}
.dsel-textarea:focus {
  border-color: var(--dsel-ink);
}
.dsel-action-detail {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 13px;
  border-radius: 10px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-surface);
  animation: dselFadeSlideIn 0.16s ease-out;
}
.dsel-field-line {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}
.dsel-field-label {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  font-size: 12px;
  font-weight: 500;
  color: var(--dsel-muted);
}
.dsel-tpl-section {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.dsel-tpl-controls {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.dsel-tpl-select {
  min-width: 170px;
}
.dsel-btn-danger {
  border-color: rgba(239, 68, 68, 0.48);
  color: #ef4444;
  background: rgba(239, 68, 68, 0.08);
}
.dsel-btn-danger:hover:not(:disabled) {
  background: rgba(239, 68, 68, 0.16);
  border-color: rgba(239, 68, 68, 0.65);
}
.dsel-tpl-editor {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 10px;
  border-radius: 8px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-input-bg);
  animation: dselFadeSlideIn 0.14s ease-out;
}
.dsel-tpl-editor-tag {
  font-size: 11px;
  font-weight: 500;
  color: var(--dsel-muted);
  white-space: nowrap;
}
.dsel-tpl-desc {
  font-size: 11.5px;
  line-height: 17px;
  color: var(--dsel-muted);
}
.dsel-effort-slider {
  display: flex;
  flex-direction: column;
  gap: 7px;
  width: 280px;
  max-width: 100%;
  flex: none;
  user-select: none;
}
.dsel-effort-empty {
  padding: 8px 12px;
  border-radius: 10px;
  background: var(--dsel-surface-subtle);
  border: 1px solid var(--dsel-border-soft);
  box-sizing: border-box;
}
.dsel-effort-header {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  min-height: 32px;
  gap: 2px;
}
.dsel-effort-top {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  min-height: 20px;
}
.dsel-effort-tier {
  font-size: 14px;
  line-height: 19px;
  font-weight: 600;
  color: var(--dsel-accent-text);
  text-align: center;
  letter-spacing: -0.01em;
  transition: color 0.18s ease, transform 0.18s cubic-bezier(0.22, 1.18, 0.36, 1);
}
.dsel-effort-dragging .dsel-effort-tier {
  transform: scale(1.04);
}
.dsel-effort-tier-muted {
  color: var(--dsel-muted);
  font-size: 12.5px;
  font-weight: 500;
}
.dsel-effort-model {
  font-size: 11.5px;
  line-height: 15px;
  color: var(--dsel-muted);
  text-align: center;
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  padding: 0 8px;
}
.dsel-effort-track-wrap {
  position: relative;
  width: 100%;
  height: 26px;
  cursor: pointer;
  touch-action: none;
  outline: none;
  border-radius: 999px;
}
.dsel-effort-track-wrap:focus-visible {
  box-shadow: 0 0 0 2px var(--dsel-input-bg), 0 0 0 4px var(--dsel-accent);
}
.dsel-effort-track-locked {
  cursor: not-allowed;
}
.dsel-effort-track {
  position: relative;
  width: 100%;
  height: 26px;
  border-radius: 999px;
  background: var(--dsel-slider-track);
  overflow: hidden;
  box-shadow: inset 0 1px 2px rgba(0, 0, 0, 0.06);
}
.dsel-effort-fill {
  position: absolute;
  top: 0;
  left: 0;
  height: 100%;
  border-radius: 999px;
  background: var(--dsel-slider-fill);
  transition: width 0.24s cubic-bezier(0.22, 1.04, 0.36, 1);
  will-change: width;
  pointer-events: none;
}
.dsel-effort-fill-locked {
  background: var(--dsel-slider-fill-locked);
  opacity: 0.72;
}
.dsel-effort-dragging .dsel-effort-fill,
.dsel-effort-dragging .dsel-effort-thumb {
  transition: transform 0.14s cubic-bezier(0.22, 1, 0.36, 1), box-shadow 0.14s ease;
}
.dsel-effort-dot {
  position: absolute;
  top: 50%;
  width: 4.5px;
  height: 4.5px;
  border-radius: 50%;
  transform: translate(-50%, -50%);
  pointer-events: none;
  transition: background-color 0.16s ease, transform 0.16s cubic-bezier(0.22, 1, 0.36, 1), opacity 0.14s ease;
}
.dsel-effort-dot-filled {
  background: var(--dsel-slider-dot-filled);
}
.dsel-effort-dot-empty {
  background: var(--dsel-slider-dot-empty);
}
.dsel-effort-dot-hover {
  transform: translate(-50%, -50%) scale(1.45);
}
.dsel-effort-thumb {
  position: absolute;
  top: 50%;
  width: 26px;
  height: 26px;
  box-sizing: border-box;
  border-radius: 50%;
  transform: translate(-50%, -50%) scale(1);
  background: var(--dsel-slider-thumb-bg);
  border: 1.5px solid var(--dsel-slider-thumb-border);
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.16), 0 0.5px 1px rgba(0, 0, 0, 0.08);
  pointer-events: none;
  will-change: left, transform;
  transition: left 0.24s cubic-bezier(0.22, 1.04, 0.36, 1), box-shadow 0.18s ease, transform 0.18s cubic-bezier(0.22, 1.14, 0.36, 1);
}
.dsel-effort-track-wrap:hover:not(.dsel-effort-track-locked) .dsel-effort-thumb {
  transform: translate(-50%, -50%) scale(1.06);
  box-shadow: 0 2px 6px rgba(0, 0, 0, 0.18), 0 0 0 4px var(--dsel-slider-thumb-halo);
}
.dsel-effort-dragging .dsel-effort-thumb {
  transform: translate(-50%, -50%) scale(1.1);
  box-shadow: 0 3px 9px rgba(0, 0, 0, 0.22), 0 0 0 5px var(--dsel-slider-thumb-halo);
}
.dsel-effort-track-locked .dsel-effort-thumb {
  opacity: 0.92;
  box-shadow: 0 1px 2px rgba(0, 0, 0, 0.12);
}
.dsel-effort-tooltip {
  position: absolute;
  bottom: calc(100% + 7px);
  transform: translateX(-50%);
  padding: 3px 8px;
  border-radius: 6px;
  background: var(--dsel-tooltip-bg);
  color: var(--dsel-tooltip-fg);
  font-size: 11px;
  font-weight: 500;
  line-height: 15px;
  white-space: nowrap;
  pointer-events: none;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.18);
  z-index: 4;
  animation: dselFadeSlideIn 0.12s ease-out;
}
.dsel-switch {
  position: relative;
  flex: none;
  width: 36px;
  height: 20px;
  border-radius: 999px;
  border: none;
  padding: 0;
  cursor: pointer;
  background: var(--dsel-switch-off);
  transition: background 0.16s ease, opacity 0.16s ease;
}
.dsel-switch[data-checked="true"] {
  background: var(--dsel-switch-on);
}
.dsel-switch:disabled {
  opacity: 0.4;
  cursor: not-allowed;
}
.dsel-switch-thumb {
  position: absolute;
  top: 2px;
  left: 2px;
  width: 16px;
  height: 16px;
  border-radius: 50%;
  background: #ffffff;
  transition: transform 0.16s ease, background 0.16s ease;
}
.dsel-switch[data-checked="true"] .dsel-switch-thumb {
  transform: translateX(16px);
  background: var(--dsel-thumb-on);
}
.dsel-notice {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 9px 12px;
  border-radius: 8px;
  font-size: 12px;
  line-height: 18px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-surface-subtle);
  color: var(--dsel-text);
  animation: dselFadeSlideIn 0.16s ease-out;
}
.dsel-notice-err {
  border-color: rgba(239, 68, 68, 0.35);
  color: #ef4444;
}
.dsel-notice-close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  border: none;
  border-radius: 4px;
  padding: 0;
  background: transparent;
  color: inherit;
  font: inherit;
  font-size: 14px;
  line-height: 1;
  cursor: pointer;
  opacity: 0.7;
  flex: none;
}
.dsel-notice-close:hover {
  opacity: 1;
  background: var(--dsw-alias-interactive-bg-hover, rgba(128, 128, 128, 0.12));
}
.dsel-privacy-note {
  padding: 11px 14px;
  border-radius: 10px;
  border: 1px dashed var(--dsel-border);
  font-size: 12px;
  line-height: 18px;
  color: var(--dsel-muted);
}
@media (prefers-reduced-motion: reduce) {
  .dsel-btn,
  .dsel-switch,
  .dsel-switch-thumb,
  .dsel-effort-fill,
  .dsel-effort-thumb,
  .dsel-effort-dot,
  .dsel-effort-tooltip,
  .dsel-effort-tier,
  .dsel-action-detail,
  .dsel-notice,
  .dsel-tpl-editor,
  .dsel-row-col {
    transition: none !important;
    animation: none !important;
  }
}
@media (max-width: 600px) {
  .dsel-row {
    flex-direction: column;
    align-items: stretch;
  }
  .dsel-effort-slider {
    width: 100%;
  }
}
`;
      document.head.appendChild(style);
    }

    async function apiRequest(path, method = "GET", body) {
      const res = await fetch(API_BASE + path, {
        method,
        credentials: "same-origin",
        headers: body !== undefined ? { "content-type": "application/json" } : undefined,
        body: body !== undefined ? JSON.stringify(body) : undefined
      });
      const data = await res.json().catch(() => ({ ok: false, error: `HTTP ${res.status}` }));
      if (!res.ok || !data.ok) {
        throw new Error(data.error || `Request failed (${res.status})`);
      }
      return data;
    }

    function encodeRouteKey(provider, model) {
      if (!provider || !model) return "";
      return JSON.stringify([provider, model]);
    }

    function decodeRouteKey(key) {
      if (!key) return { provider: "", model: "" };
      try {
        const pair = JSON.parse(key);
        if (Array.isArray(pair) && pair.length === 2) {
          return { provider: String(pair[0] || ""), model: String(pair[1] || "") };
        }
      } catch {}
      return { provider: "", model: "" };
    }

    const EFFORT_SPEED_ORDER = [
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
    ];

    function normalizePromptLineEndings(text) {
      return typeof text === "string" ? text.replace(/\r\n?/g, "\n").trim() : "";
    }

    function getTemplatesForAction(defaults, actionId) {
      const list = defaults?.templates?.[actionId];
      if (Array.isArray(list) && list.length) return list;
      // Older hosts supply only the default prompt for each action.
      const prompt = defaults?.prompts?.[actionId];
      return prompt ? [{ id: "general", labelZh: "通用", labelEn: "General", prompt }] : [];
    }

    function getEffectiveTemplatesForAction(defaults, actionId, cfg) {
      const builtins = getTemplatesForAction(defaults, actionId);
      const customList = Array.isArray(cfg && cfg.customTemplates) ? cfg.customTemplates : [];
      const hiddenList = Array.isArray(cfg && cfg.hiddenTemplates) ? cfg.hiddenTemplates : [];
      const builtinIds = new Set(builtins.map((b) => b.id));
      const overrideMap = new Map();
      const extraCustom = [];

      for (const ct of customList) {
        if (!ct || typeof ct !== "object") continue;
        const id = String(ct.id || "").trim();
        const label = String(ct.label || ct.labelZh || "").trim();
        const prompt = normalizePromptLineEndings(ct.prompt || "");
        const desc = String(ct.desc || ct.descZh || "").trim();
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
        hiddenList.map((x) => String(x || "").trim()).filter((id) => builtinIds.has(id) && !overrideMap.has(id))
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

      if (visibleBuiltins.length === 0 && extraCustom.length === 0 && builtins.length > 0) {
        visibleBuiltins.push({ ...builtins[0], isBuiltin: true, isModified: false, isCustom: false });
      }

      return {
        builtins: visibleBuiltins,
        custom: extraCustom,
        all: [...visibleBuiltins, ...extraCustom],
        hasBuiltinChanges: hiddenSet.size > 0 || overrideMap.size > 0
      };
    }

    function generateCustomTemplateId() {
      return `user_${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 6)}`;
    }

    function isDefaultEffortEntry(entry) {
      if (!entry) return true;
      if (typeof entry === "string") {
        const s = entry.trim().toLowerCase();
        return !s || s === "default" || s === "默认" || s === "model default" || s === "跟随模型默认";
      }
      const id = String(entry.id || "").trim().toLowerCase();
      const name = String(entry.name || "").trim().toLowerCase();
      if (!id || id === "default" || id === "默认" || id === "model default" || id === "跟随模型默认") return true;
      if (name === "default" || name === "默认" || name === "model default" || name === "跟随模型默认") return true;
      return false;
    }

    function filterEfforts(efforts) {
      if (!Array.isArray(efforts)) return [];
      const seen = new Set();
      const out = [];
      for (const ef of efforts) {
        if (!ef || isDefaultEffortEntry(ef)) continue;
        const id = typeof ef === "string" ? ef.trim() : String(ef.id).trim();
        const key = id.toLowerCase();
        if (!id || seen.has(key)) continue;
        seen.add(key);
        const name = typeof ef === "string" ? id : String(ef.name || id).trim();
        out.push({ id, name });
      }
      return out;
    }

    function pickFastestEffort(efforts) {
      const list = filterEfforts(efforts);
      if (list.length === 0) return "";
      const rank = (id) => {
        const i = EFFORT_SPEED_ORDER.indexOf(String(id || "").toLowerCase());
        return i >= 0 ? i : 100;
      };
      let best = list[0];
      for (let i = 1; i < list.length; i++) {
        if (rank(list[i].id) < rank(best.id)) best = list[i];
      }
      return best.id;
    }

    function resolveConcreteEffort(current, efforts) {
      const list = filterEfforts(efforts);
      if (list.length === 0) return "";
      const cur = String(current || "").trim();
      const found = list.find((e) => e.id === cur) || list.find((e) => e.id.toLowerCase() === cur.toLowerCase());
      return found ? found.id : pickFastestEffort(list);
    }

    function formatEffortShortLabel(ef, zh) {
      const id = String((ef && ef.id) || "").trim().toLowerCase();
      if (zh) {
        if (id === "off" || id === "none" || id === "disabled") return "关闭";
        if (id === "minimal" || id === "min") return "极低";
        if (id === "low") return "低";
        if (id === "medium" || id === "med" || id === "normal") return "中";
        if (id === "high") return "高";
        if (id === "xhigh") return "极高";
        if (id === "max") return "最高";
      } else {
        if (id === "off" || id === "none" || id === "disabled") return "Off";
        if (id === "minimal" || id === "min") return "Minimal";
        if (id === "low") return "Low";
        if (id === "medium" || id === "med" || id === "normal") return "Medium";
        if (id === "high") return "High";
        if (id === "xhigh") return "Extra High";
        if (id === "max") return "Max";
      }
      return (ef && (ef.name || ef.id)) || "";
    }

    function computeMagneticFrac(rawRel, count) {
      if (count <= 1) return 0;
      const clamped = Math.max(0, Math.min(1, rawRel));
      const pos = clamped * (count - 1);
      const nearest = Math.round(pos);
      const delta = pos - nearest; // [-0.5, 0.5]
      // Subtle detent pull near each notch for tactile continuous dragging
      const pulledPos = pos - 0.24 * Math.sin(delta * Math.PI);
      return Math.max(0, Math.min(1, pulledPos / (count - 1)));
    }

    function ReasoningEffortSlider({ efforts, value, modelLabel, disabled, zh, onChange }) {
      const cleanEfforts = filterEfforts(efforts);
      const count = cleanEfforts.length;
      const trackRef = useRef(null);
      const [dragIdx, setDragIdx] = useState(null);
      const [dragFrac, setDragFrac] = useState(null);
      const [isDragging, setIsDragging] = useState(false);
      const [hoverIdx, setHoverIdx] = useState(null);
      const draggingRef = useRef(false);
      const dragIdxRef = useRef(null);
      const cleanupDragRef = useRef(null);

      useEffect(
        () => () => {
          if (cleanupDragRef.current) {
            cleanupDragRef.current();
            cleanupDragRef.current = null;
          }
        },
        []
      );

      if (count === 0) {
        return h(
          "div",
          { className: "dsel-effort-slider dsel-effort-empty" },
          h(
            "div",
            { className: "dsel-effort-header" },
            h(
              "div",
              { className: "dsel-effort-top" },
              h(
                "span",
                { className: "dsel-effort-tier dsel-effort-tier-muted" },
                zh ? "不支持调节 · 当前模型直接输出" : "Not Adjustable · Direct Output"
              )
            ),
            modelLabel ? h("div", { className: "dsel-effort-model", title: modelLabel }, modelLabel) : null
          )
        );
      }

      const isSingleLocked = count === 1;
      const isLocked = isSingleLocked || Boolean(disabled);
      const concreteId = resolveConcreteEffort(value, cleanEfforts);
      const committedIdx = Math.max(0, cleanEfforts.findIndex((e) => e.id === concreteId));
      const activeIdx = !isLocked && isDragging && dragIdx !== null ? dragIdx : committedIdx;
      const activeEffort = cleanEfforts[activeIdx] || cleanEfforts[0];
      const visualFrac = isSingleLocked
        ? 1
        : !isLocked && isDragging && dragFrac !== null
        ? dragFrac
        : activeIdx / (count - 1);
      const showLeftFill = isSingleLocked || activeIdx > 0 || visualFrac > 0.004;

      const calcRelFromClientX = (clientX) => {
        const el = trackRef.current;
        if (!el || count <= 1) return 0;
        const rect = el.getBoundingClientRect();
        const pad = 13;
        const usable = Math.max(1, rect.width - pad * 2);
        return Math.max(0, Math.min(1, (clientX - rect.left - pad) / usable));
      };

      const calcIdxFromClientX = (clientX) => {
        if (count <= 1) return 0;
        return Math.round(calcRelFromClientX(clientX) * (count - 1));
      };

      const handlePointerDown = (e) => {
        if (isLocked || e.button !== 0) return;
        e.preventDefault();
        if (trackRef.current && typeof trackRef.current.focus === "function") {
          trackRef.current.focus({ preventScroll: true });
        }
        if (cleanupDragRef.current) {
          cleanupDragRef.current();
          cleanupDragRef.current = null;
        }
        const downX = e.clientX;
        const initialIdx = calcIdxFromClientX(downX);
        let hasDragged = false;
        draggingRef.current = false;
        dragIdxRef.current = initialIdx;

        const onMove = (ev) => {
          const rawRel = calcRelFromClientX(ev.clientX);
          const nextIdx = Math.round(rawRel * (count - 1));
          if (!hasDragged && (Math.abs(ev.clientX - downX) >= 3 || nextIdx !== initialIdx)) {
            hasDragged = true;
            draggingRef.current = true;
            setIsDragging(true);
          }
          if (hasDragged) {
            dragIdxRef.current = nextIdx;
            setDragIdx(nextIdx);
            setDragFrac(computeMagneticFrac(rawRel, count));
            setHoverIdx(nextIdx);
          }
        };
        const finishDrag = () => {
          window.removeEventListener("pointermove", onMove);
          window.removeEventListener("pointerup", finishDrag);
          window.removeEventListener("pointercancel", finishDrag);
          cleanupDragRef.current = null;
          const finalIdx = hasDragged ? dragIdxRef.current : initialIdx;
          draggingRef.current = false;
          dragIdxRef.current = null;
          setIsDragging(false);
          setDragIdx(null);
          setDragFrac(null);
          setHoverIdx(null);
          if (finalIdx !== null && finalIdx !== committedIdx && cleanEfforts[finalIdx] && onChange) {
            onChange(cleanEfforts[finalIdx].id);
          }
        };
        cleanupDragRef.current = () => {
          window.removeEventListener("pointermove", onMove);
          window.removeEventListener("pointerup", finishDrag);
          window.removeEventListener("pointercancel", finishDrag);
        };
        window.addEventListener("pointermove", onMove);
        window.addEventListener("pointerup", finishDrag);
        window.addEventListener("pointercancel", finishDrag);
      };

      const handleKeyDown = (e) => {
        if (isLocked) return;
        let nextIdx = committedIdx;
        if (e.key === "ArrowLeft" || e.key === "ArrowDown") {
          nextIdx = Math.max(0, committedIdx - 1);
        } else if (e.key === "ArrowRight" || e.key === "ArrowUp") {
          nextIdx = Math.min(count - 1, committedIdx + 1);
        } else if (e.key === "Home") {
          nextIdx = 0;
        } else if (e.key === "End") {
          nextIdx = count - 1;
        } else {
          return;
        }
        e.preventDefault();
        if (nextIdx !== committedIdx && cleanEfforts[nextIdx] && onChange) {
          onChange(cleanEfforts[nextIdx].id);
        }
      };

      const activeLabel = formatEffortShortLabel(activeEffort, zh);
      const subtitleText = isSingleLocked
        ? modelLabel
          ? zh
            ? `${modelLabel} · 固定单一档位（不可切换）`
            : `${modelLabel} · Single fixed tier (locked)`
          : zh
          ? "固定单一档位（不可切换）"
          : "Single fixed tier (locked)"
        : modelLabel || "";

      const thumbLeft = `calc(13px + (100% - 26px) * ${visualFrac})`;
      const fillWidth = `calc(26px + (100% - 26px) * ${visualFrac})`;
      const showTooltip =
        !isLocked && !isDragging && hoverIdx !== null && hoverIdx !== activeIdx && cleanEfforts[hoverIdx];
      const hoverFrac = showTooltip ? hoverIdx / (count - 1) : 0;

      return h(
        "div",
        {
          className: `dsel-effort-slider${!isLocked && isDragging ? " dsel-effort-dragging" : ""}`
        },
        h(
          "div",
          { className: "dsel-effort-header" },
          h(
            "div",
            { className: "dsel-effort-top" },
            h(
              "span",
              {
                className: `dsel-effort-tier${isSingleLocked ? " dsel-effort-tier-muted" : ""}`
              },
              activeLabel
            )
          ),
          subtitleText
            ? h("div", { className: "dsel-effort-model", title: subtitleText }, subtitleText)
            : null
        ),
        h(
          "div",
          {
            ref: trackRef,
            role: "slider",
            tabIndex: isLocked ? -1 : 0,
            "aria-label": zh ? "思考强度" : "Reasoning Effort",
            "aria-valuemin": 0,
            "aria-valuemax": Math.max(0, count - 1),
            "aria-valuenow": activeIdx,
            "aria-valuetext": activeLabel,
            "aria-disabled": String(isLocked),
            className: `dsel-effort-track-wrap${isLocked ? " dsel-effort-track-locked" : ""}`,
            onPointerDown: handlePointerDown,
            onPointerMove: (e) => {
              if (!isLocked && !draggingRef.current) {
                setHoverIdx(calcIdxFromClientX(e.clientX));
              }
            },
            onPointerLeave: () => {
              if (!draggingRef.current) setHoverIdx(null);
            },
            onKeyDown: handleKeyDown
          },
          showTooltip
            ? h(
                "div",
                {
                  className: "dsel-effort-tooltip",
                  style: { left: `calc(13px + (100% - 26px) * ${hoverFrac})` }
                },
                formatEffortShortLabel(cleanEfforts[hoverIdx], zh)
              )
            : null,
          h(
            "div",
            { className: "dsel-effort-track" },
            showLeftFill
              ? h("div", {
                  className: `dsel-effort-fill${isSingleLocked ? " dsel-effort-fill-locked" : ""}`,
                  style: { width: isSingleLocked ? "100%" : fillWidth }
                })
              : null,
            !isSingleLocked
              ? cleanEfforts.map((ef, idx) => {
                  if (idx === activeIdx) return null;
                  const dotFrac = idx / (count - 1);
                  const isFilled = dotFrac < visualFrac;
                  const isHoverDot = !isDragging && hoverIdx === idx;
                  const dist = Math.abs(dotFrac - visualFrac) * (count - 1);
                  const dotOpacity = dist < 0.28 ? 0 : dist < 0.5 ? (dist - 0.28) / 0.22 : 1;
                  return h("span", {
                    key: ef.id,
                    className: `dsel-effort-dot ${
                      isFilled ? "dsel-effort-dot-filled" : "dsel-effort-dot-empty"
                    }${isHoverDot ? " dsel-effort-dot-hover" : ""}`,
                    style: {
                      left: `calc(13px + (100% - 26px) * ${dotFrac})`,
                      ...(dotOpacity < 1 ? { opacity: dotOpacity } : {})
                    }
                  });
                })
              : null
          ),
          h("span", {
            className: "dsel-effort-thumb",
            style: { left: thumbLeft }
          })
        )
      );
    }

    function findCatalogModel(catalog, provider, model) {
      if (!catalog || !Array.isArray(catalog.groups) || !provider || !model) return null;
      for (const group of catalog.groups) {
        if (group.id !== provider) continue;
        for (const m of group.models || []) {
          if (m.id === model) return { group, model: m };
        }
      }
      return null;
    }

    function getModelEfforts(catalog, provider, model) {
      const meta = findCatalogModel(catalog, provider, model);
      return filterEfforts(meta && meta.model.reasoning && meta.model.reasoning.efforts);
    }

    function ToggleSwitch({ checked, disabled, onChange }) {
      return h(
        "button",
        {
          type: "button",
          role: "switch",
          "aria-checked": String(Boolean(checked)),
          "data-checked": String(Boolean(checked)),
          className: "dsel-switch",
          disabled: Boolean(disabled),
          onClick: () => !disabled && onChange(!checked)
        },
        h("span", { className: "dsel-switch-thumb" })
      );
    }

    function SettingRow({ title, desc, control }) {
      return h(
        "div",
        { className: "dsel-row" },
        h(
          "div",
          { className: "dsel-row-info" },
          h("div", { className: "dsel-row-title" }, title),
          desc ? h("div", { className: "dsel-row-desc" }, desc) : null
        ),
        control
      );
    }

    function ModelSelectBox({ catalog, provider, model, emptyLabel, onChange, disabled, zh }) {
      const value = encodeRouteKey(provider, model);
      const groups = (catalog && catalog.groups) || [];
      const hasCurrent = !value || Boolean(findCatalogModel(catalog, provider, model));

      return h(
        "select",
        {
          className: "dsel-select",
          value,
          disabled: Boolean(disabled),
          onChange: (e) => onChange(decodeRouteKey(e.target.value))
        },
        h("option", { value: "" }, emptyLabel),
        !hasCurrent
          ? h("option", { value }, `${provider} / ${model}`)
          : null,
        groups.map((group) =>
          h(
            "optgroup",
            { key: group.id, label: group.name || group.id },
            (group.models || []).map((m) => {
              const effs = filterEfforts(m.reasoning && m.reasoning.efforts);
              const canOff = effs.length === 0 || effs.some((e) => ["off", "none", "disabled"].includes(e.id.toLowerCase()));
              const baseLabel = m.name && m.name !== m.id ? `${m.name} (${m.id})` : m.id;
              const hint = canOff
                ? ""
                : effs.length === 1 && ["high", "xhigh", "max"].includes(effs[0].id.toLowerCase())
                ? zh
                  ? " · 仅高思考"
                  : " · Only High"
                : "";
              return h(
                "option",
                { key: `${group.id}:${m.id}`, value: encodeRouteKey(group.id, m.id) },
                baseLabel + hint
              );
            })
          )
        )
      );
    }

    // 16x16 pixel-art signature icon: DeepSeek whale/fish vertically skewered on a capital "I"-beam cursor
    const NAV_ICON_GRID = [
      "...##########...",
      ".......##.......",
      "......####......",
      ".....######.....",
      "....##.#####....",
      "....########....",
      "....#..#####+...",
      "....#..#######..",
      "....#..######...",
      ".....#.#####....",
      ".....######.....",
      "......####......",
      "....###..###....",
      "...###.##.###...",
      ".......##.......",
      "...##########..."
    ];

    const NAV_ICON_RECTS = (() => {
      const out = [];
      for (let y = 0; y < NAV_ICON_GRID.length; y++) {
        const row = NAV_ICON_GRID[y];
        let x = 0;
        while (x < row.length) {
          const ch = row[x];
          if (ch !== "#" && ch !== "+") {
            x++;
            continue;
          }
          let end = x + 1;
          while (end < row.length && row[end] === ch) end++;
          out.push({ x, y, w: end - x, mid: ch === "+" });
          x = end;
        }
      }
      return out;
    })();

    function NavIcon({ size }) {
      const s = size || 16;
      return h(
        "svg",
        {
          width: s,
          height: s,
          viewBox: "0 0 16 16",
          fill: "currentColor",
          shapeRendering: "crispEdges"
        },
        NAV_ICON_RECTS.map((r, i) =>
          h("rect", {
            key: i,
            x: r.x,
            y: r.y,
            width: r.w,
            height: 1,
            ...(r.mid ? { opacity: 0.72 } : {})
          })
        )
      );
    }

    // Editing advanced preferences is explicit. Drafts survive a rejected write.
    function WorkflowPreferences({ settings: s, catalog, defaults, runtime, zh, updateSetting, refresh, flash }) {
      const [action, setAction] = useState(null);
      const [rule, setRule] = useState(null);
      const [terms, setTerms] = useState(null);
      const [keys, setKeys] = useState(null);
      const [removal, setRemoval] = useState("");
      const [saving, setSaving] = useState(false);
      const [importDraft, setImportDraft] = useState(null);
      if (!s.order) return null;
      const t = (cn, en) => zh ? cn : en;
      const actions = s.customActions || [];
      const all = [...defaults.actions, ...actions];
      const name = (id) => {
        if (id === "toolbar") return t("显示浮条", "Show toolbar");
        const a = all.find((a) => a.id === id);
        return a?.label || (zh ? a?.labelZh : a?.labelEn) || id;
      };
      const speed = {
        inherit: t("沿用当前设置", "Use configured effort"), fast: t("极速", "Fast"),
        model: t("模型默认", "Model default"), balanced: t("均衡", "Balanced"), deep: t("深入", "Deep")
      };
      const select = (value, choices, change, label) => h("select", {
        value, className: "dsel-select", "aria-label": label, onChange: e => change(e.target.value)
      }, Object.entries(choices).map(([v, text]) => h("option", { key: v, value: v }, text)));
      const button = (text, onClick, primary = false, disabled = false) => h("button", {
        type: "button", className: "dsel-btn dsel-btn-sm" + (primary ? " dsel-btn-primary" : ""),
        onClick, disabled: disabled || saving
      }, text);
      const field = (label, value, change, maxLength = 80, placeholder = "") =>
        h("label", { className: "dsel-field" }, label, h("input", {
          className: "dsel-input", value: value || "", maxLength, placeholder, onChange: e => change(e.target.value)
        }));
      const help = text => h("div", { className: "dsel-row-desc" }, text);
      const inline = (...children) => h("div", { className: "dsel-inline" }, ...children);
      const fold = (title, ...children) => h("details", { className: "dsel-fold" },
        h("summary", null, title), h("div", { className: "dsel-row-col" }, ...children));
      const save = async (patch, done) => {
        setSaving(true);
        try { if (await updateSetting(patch)) done(); } finally { setSaving(false); }
      };
      const confirmRemove = (id, patch) => removal === id
        ? inline(button(t("确认移除", "Confirm"), () => save(patch, () => setRemoval("")), true),
          button(t("取消", "Cancel"), () => setRemoval("")))
        : button(t("移除", "Remove"), () => setRemoval(id));
      const move = (i, step) => {
        const order = [...s.order];
        [order[i], order[i + step]] = [order[i + step], order[i]];
        updateSetting({ order });
      };
      const saveAction = () => {
        if (!action.label.trim() || !action.prompt.trim()) return flash(t("请填写名称和提示词", "Name and prompt required"), true);
        const customActions = actions.some(a => a.id === action.id) ?
          actions.map(a => a.id === action.id ? action : a) : [...actions, action];
        save({ customActions }, () => setAction(null));
      };
      const saveKeys = () => {
        const changed = {}, taken = new Set();
        for (const [id, raw] of Object.entries(keys || {})) {
          const input = raw.trim().toUpperCase().replace(/\s/g, "");
          if (!input) { changed[id] = ""; continue; }
          const parts = input.split("+");
          const key = parts.pop();
          const mods = ["CTRL", "ALT", "SHIFT"].filter(m => parts.includes(m));
          const chord = [...mods, key].join("+");
          if (!/^[A-Z0-9]$/.test(key) || mods.length !== parts.length ||
              !(mods.includes("CTRL") || mods.includes("ALT")) || taken.has(chord) ||
              /^CTRL\+[ACVXYZ]$/.test(chord)) {
            flash(name(id) + t(" 的快捷键无效、重复或占用了常用编辑键", " has an invalid, duplicate or reserved shortcut"), true);
            return;
          }
          changed[id] = chord;
          taken.add(chord);
        }
        save({ shortcuts: changed }, () => setKeys(null));
      };
      const saveRule = () => {
        const exe = rule.exe.trim().toLowerCase().replace(/\.exe$/, "") + ".exe";
        if (exe === ".exe" || /[\\/:*?"<>|]/.test(exe)) return flash(t("请输入有效进程名", "Enter a valid process name"), true);
        const appRules = [...s.appRules.filter(r => r.exe !== exe && r.exe !== rule.original), { ...rule, exe }];
        save({ appRules }, () => setRule(null));
      };
      const exportActions = () => {
        const content = {
          format: "dsh-select-actions-v1", customActions: actions, glossary: s.glossary, order: s.order,
          templates: Object.fromEntries(defaults.actions.map(({ id }) => {
            const { templateId, prompt, customTemplates, hiddenTemplates } = s.actions[id];
            return [id, { templateId, prompt, customTemplates, hiddenTemplates }];
          }))
        };
        const link = document.createElement("a");
        link.download = "dsh-select-actions.json";
        link.href = URL.createObjectURL(new Blob([JSON.stringify(content, null, 2)], { type: "application/json" }));
        link.click();
        setTimeout(() => URL.revokeObjectURL(link.href), 1000);
      };
      const readActions = async event => {
        const file = event.target.files?.[0];
        event.target.value = "";
        if (!file) return;
        setImportDraft(null);
        try {
          if (file.size > 3 * 1024 * 1024) throw new Error();
          const data = JSON.parse(await file.text());
          if (data.format !== "dsh-select-actions-v1" || !Array.isArray(data.customActions) ||
              typeof data.glossary !== "string" || !Array.isArray(data.order) || !data.templates ||
              data.customActions.length > 12 || data.glossary.length > 16000 ||
              data.customActions.some(a => !/^user_[a-z0-9_-]+$/i.test(a?.id) || typeof a.prompt !== "string" ||
                !a.prompt.trim() || typeof a.label !== "string" || !a.label.trim())) throw new Error();
          const actions = {};
          for (const { id } of defaults.actions) {
            const { templateId, prompt, customTemplates, hiddenTemplates } = data.templates[id];
            if (typeof prompt !== "string" || typeof templateId !== "string" ||
                !Array.isArray(customTemplates) || !Array.isArray(hiddenTemplates)) throw new Error();
            actions[id] = { templateId, prompt, customTemplates, hiddenTemplates };
          }
          setImportDraft({ actions, order: data.order, glossary: data.glossary,
            customActions: data.customActions.map(a => ({ ...a, enabled: false })) });
        } catch {
          flash(t("无法读取配置，请选择本插件导出的 JSON（不超过 3 MB）。", "Choose an exported JSON file under 3 MB."), true);
        }
      };
      const modes = zh ? defaults.modes : {
        faithful: "Faithful", polish: "Polish", standard: "Standard", structure: "Restructure", shorten: "Compress", review: "Review only"
      };
      const customEfforts = action ? getModelEfforts(catalog, action.provider, action.model) : [];
      const stats = runtime.metrics || {};
      const selectionRoutes = {
        focus: t("焦点控件", "Focused control"),
        document: t("网页或文档正文", "Parent document"),
        pointer: t("划词位置", "Pointer target"),
        clipboard: t("剪贴板回退", "Clipboard fallback"),
        unavailable: t("受保护或不可读取", "Protected or unavailable"),
        timeout: t("应用响应超时", "Application timed out"),
        busy: t("仍在读取上次选区", "Previous read pending"),
        empty: t("未读到选中文字", "No selected text"),
        short: t("选区太短或空白", "Too short or blank")
      };
      return h("div", { className: "dsel-group" },
        h("div", { className: "dsel-group-label" }, t("工作方式与扩展", "Workflows & extensions")),
        h("div", { className: "dsel-card" },
          h(SettingRow, {
            title: t("提示词优化模式", "Prompt editing mode"),
            desc: t("严格保真优先保留原始要求。结果窗可换模式、对照原文并核对数字和约束。", "Switch modes in the result window and compare constraints against the original."),
            control: select(s.optimization, modes || {}, optimization => updateSetting({ optimization }), t("优化模式", "Mode"))
          }),
          fold(t("功能与浮条排序", "Actions & toolbar order") + "  ·  " + all.length,
            help(t("三个内置功能保留原来的配置。新增功能由你命名，开启后才会出现在浮条上。", "Add only the actions you need. Enabled actions appear on the toolbar.")),
            s.order.map((id, i) => {
              const custom = actions.find(a => a.id === id);
              const enabled = custom ? custom.enabled : s.actions[id]?.enabled;
              return h("div", { className: "dsel-inline", key: id },
                h("strong", { style: { flex: 1 } }, (custom ? custom.icon + "  " : "") + name(id)),
                custom ? h(ToggleSwitch, { checked: enabled, onChange: value => updateSetting({
                  customActions: actions.map(a => a.id === id ? { ...a, enabled: value } : a) }) }) : null,
                custom ? button(t("编辑", "Edit"), () => setAction({ ...custom })) : null,
                custom ? confirmRemove(id, { customActions: actions.filter(a => a.id !== id) }) : null,
                button("↑", () => move(i, -1), false, i === 0),
                button("↓", () => move(i, 1), false, i + 1 === s.order.length));
            }),
            !action ? inline(button(t("＋ 新建 AI 功能", "+ Add AI action"), () =>
              setAction({ id: generateCustomTemplateId(), label: "", icon: "", prompt: "",
                provider: "", model: "", enabled: true, speed: "inherit", reasoningEffort: "" }), false, actions.length >= 12))
              : h("div", { className: "dsel-editor" },
                inline(field(t("名称", "Name"), action.label, label => setAction({ ...action, label }), 24),
                  field(t("图标字符", "Glyph"), action.icon, icon => setAction({ ...action, icon }), 4, "✦")),
                h("textarea", { className: "dsel-textarea", value: action.prompt, rows: 5, maxLength: 4000,
                  placeholder: t("说明如何处理选区，例如提炼为三条要点，保留全部数字。", "Describe how to process the selected text."),
                  onChange: e => setAction({ ...action, prompt: e.target.value }) }),
                help(t("选区单独作为用户消息发送。可用变量包括", "Selection is sent separately as user data. Variables include") +
                  " {{TEXT}}  {{TEXT_TYPE}}  {{SOURCE_LANG}}  {{TARGET_LANG}}  {{CONTEXT}}  {{GLOSSARY}}  {{APP_NAME}}"),
                inline(h(ModelSelectBox, { catalog, provider: action.provider, model: action.model, zh,
                  emptyLabel: t("跟随插件模型", "Follow default"), onChange: v => setAction({ ...action, ...v, reasoningEffort: "" }) }),
                  select(action.speed, speed, v => setAction({ ...action, speed: v }), t("响应策略", "Response policy")),
                  customEfforts.length && action.speed === "inherit" ? select(action.reasoningEffort, {
                    "": t("自动档位", "Auto"), ...Object.fromEntries(customEfforts.map(m => [m.id, m.name || m.id]))
                  }, v => setAction({ ...action, reasoningEffort: v }), t("思考强度", "Effort")) : null),
                inline(button(t("保存功能", "Save action"), saveAction, true), button(t("取消", "Cancel"), () => setAction(null))))),
          fold(t("按功能选择响应策略", "Response policy by action"),
            help(t("沿用当前设置会使用各功能的思考档位和全局极速开关。选择模型默认时不指定思考档位。", "Use the configured effort and Fast Mode, or let each model choose its own defaults.")),
            defaults.actions.map(a => h(SettingRow, { key: a.id, title: name(a.id),
              control: select(s.speeds[a.id], speed, v => updateSetting({ speeds: { ...s.speeds, [a.id]: v } }), name(a.id)) }))),
          fold(t("全局快捷键", "Global shortcuts") + "  ·  " + (s.hotkeysEnabled ? t("已开启", "On") : t("已关闭", "Off")),
            h(SettingRow, { title: t("注册系统快捷键", "Register system shortcuts"),
              desc: t("默认关闭。关闭后不占用任何全局组合键。", "Off by default. Disabled shortcuts reserve no system keys."),
              control: h(ToggleSwitch, { checked: s.hotkeysEnabled, onChange: hotkeysEnabled => updateSetting({ hotkeysEnabled }) }) }),
            help(t("Ctrl 或 Alt 加字母或数字，可加 Shift。清空某一项即可单独停用。", "Use Ctrl or Alt with a letter or digit. Shift is optional. Clear a field to disable it.")),
            h("div", { className: "dsel-grid" }, ["toolbar", ...s.order].map(id => h("div", { key: id },
              field(name(id), (keys || s.shortcuts)[id], v => setKeys({ ...(keys || s.shortcuts), [id]: v }), 28)))),
            keys ? inline(button(t("保存组合键", "Save keys"), saveKeys, true), button(t("取消", "Cancel"), () => setKeys(null))) : null,
            s.hotkeysEnabled && runtime.shortcutIssues?.length ? help(t("冲突，已跳过  ", "Unavailable  ") + runtime.shortcutIssues.join(" · ")) : null,
            button(t("刷新注册状态", "Refresh status"), refresh)),
          fold(t("应用规则", "Application rules") + "  ·  " + s.appRules.length,
            help(t("按进程名匹配。排除列表始终优先，关闭的全局功能不会被规则重新打开。", "Process names only. Excluded apps always take priority.")),
            s.appRules.map(r => h("div", { key: r.exe, className: "dsel-inline" }, h("strong", null, r.exe),
              button(t("编辑", "Edit"), () => setRule({ ...r, original: r.exe })),
              confirmRemove(r.exe, { appRules: s.appRules.filter(a => a.exe !== r.exe) }))),
            rule ? h("div", { className: "dsel-editor" },
              inline(field(t("进程名", "Process"), rule.exe, exe => setRule({ ...rule, exe }), 80, "Code.exe"),
                select(rule.trigger, { inherit: t("跟随全局", "Inherit"), auto: t("自动", "Auto"), ctrl: "Ctrl", alt: "Alt",
                  keys: t("仅快捷键", "Shortcuts only"), off: t("禁用", "Off") }, trigger => setRule({ ...rule, trigger }), t("触发方式", "Trigger"))),
              inline(select(rule.action, Object.fromEntries(defaults.actions.map(a => [a.id, name(a.id)])),
                  action => setRule({ ...rule, action, template: "" }), t("指定功能", "Action")),
                select(rule.template, { "": t("沿用该功能的模板", "Current template"),
                  ...Object.fromEntries(getEffectiveTemplatesForAction(defaults, rule.action, s.actions[rule.action]).all
                    .map(a => [a.id, a.label || (zh ? a.labelZh : a.labelEn) || a.id])) },
                  template => setRule({ ...rule, template }), t("此应用使用的模板", "App template"))),
              h(SettingRow, { title: t("禁用剪贴板回退", "Disable copy fallback"),
                control: h(ToggleSwitch, { checked: rule.noCopy, onChange: noCopy => setRule({ ...rule, noCopy }) }) }),
              h(SettingRow, { title: t("禁用替换和读取附近文本", "Disable replace and nearby text"),
                control: h(ToggleSwitch, { checked: rule.noReplace, onChange: noReplace => setRule({ ...rule, noReplace }) }) }),
              inline(button(t("保存规则", "Save rule"), saveRule, true), button(t("取消", "Cancel"), () => setRule(null))))
              : inline(button(t("＋ 添加应用", "+ Add app"), () => setRule({ exe: "", action: "translate", template: "", trigger: "inherit", noCopy: false, noReplace: false }), false, s.appRules.length >= 64))),
          fold(t("本地术语库", "Local glossary"),
            help(t("每行一个 原词=译词。仅将选区命中的术语用于翻译，其他功能按 {{GLOSSARY}} 引用。", "One term=translation per line. Only matches are sent for translation or when {{GLOSSARY}} is specified.")),
            h("textarea", { className: "dsel-textarea", value: terms ?? s.glossary, rows: 5, maxLength: 16000,
              placeholder: "baseline correction=基线校正\nwavenumber=波数", onChange: e => setTerms(e.target.value) }),
            terms !== null ? inline(button(t("保存术语", "Save glossary"), () => {
              if (terms.split(/\r?\n/).some(row => row.trim() && !/^[^=]{1,120}=.{1,160}$/.test(row.trim())))
                return flash(t("每行需填写 原词=译词", "Use term=translation on each line"), true);
              save({ glossary: terms }, () => setTerms(null));
            }, true), button(t("取消", "Cancel"), () => setTerms(null))) : null),
          fold(t("导入或导出模板、功能和术语", "Import or export templates, actions and terms"),
            help(t("文件包含自定义提示词和术语，请妥善保管。不会导出会话、快捷键或 DSH 凭据。", "Keep the exported prompts and terms private. Conversations, keyboard shortcuts and credentials are excluded.")),
            inline(button(t("导出 JSON", "Export JSON"), exportActions),
              h("label", { className: "dsel-btn dsel-btn-sm" }, t("选择导入文件", "Choose import file"),
                h("input", { type: "file", hidden: true, accept: ".json", onChange: readActions }))),
            importDraft ? h("div", { className: "dsel-editor" },
              help(t("将替换当前模板、术语和自定义功能。导入的自定义功能全部关闭。请先导出备份，检查提示词后再使用。", "Replaces templates, terms and custom actions. Imported custom actions start disabled. Back up your settings and review prompts before use.")),
              h("pre", { style: { whiteSpace: "pre-wrap", overflowWrap: "anywhere", maxHeight: 180, overflow: "auto" } },
                JSON.stringify(importDraft, null, 2)),
              inline(button(t("确认导入", "Import"), () => save(importDraft, () => setImportDraft(null)), true),
                button(t("取消", "Cancel"), () => setImportDraft(null)))) : null),
          fold(t("版本与性能诊断", "Version & diagnostics"),
            help(t("仅统计本次运行，未收集正文。", "Session-only counters. No text is recorded.")),
            h("div", { className: "dsel-grid" }, [
              [t("插件 / 助手", "Plugin / helper"), runtime.pluginVersion + " / " + (runtime.helperVersion || "—")],
              [t("最近一次选区读取", "Last selection read"), selectionRoutes[runtime.selectionRoute] || "—"],
              [t("最近首字", "Last first text"), stats.firstTextMs ? stats.firstTextMs + " ms" : "—"],
              [t("完成 / 请求", "Completed / requests"), stats.completed + " / " + stats.requests],
              [t("命中 / 预热", "Hits / warmups"), stats.hits + " / " + stats.warmed],
              [t("异常结束", "Failures"), stats.failures || 0]
            ].map(([label, value]) => h("div", { className: "dsel-stat", key: label }, help(label), h("strong", null, value)))),
            runtime.helperReady && runtime.pluginVersion !== runtime.helperVersion ?
              help(t("助手版本与插件不一致，请重启监听。", "Restart the helper to apply this version.")) : null,
            inline(button(t("刷新统计", "Refresh metrics"), refresh)))));
    }

    function DshSelectSettingsSection() {
      const [, setLocaleTick] = useState(0);
      const zh = isZhLocale();
      const [loading, setLoading] = useState(true);
      const [busy, setBusy] = useState(false);
      const [settings, setSettings] = useState(null);
      const [catalog, setCatalog] = useState(null);
      const [defaults, setDefaults] = useState(null);
      const [runtime, setRuntime] = useState(null);
      const [feedback, setFeedback] = useState(null);
      const [expandedAction, setExpandedAction] = useState(null);
      const [tplEditor, setTplEditor] = useState(null); // { actionId, mode: 'add'|'edit', targetId, name }
      const [tplDeleteConfirm, setTplDeleteConfirm] = useState(null); // { actionId, templateId }
      const [promptDrafts, setPromptDrafts] = useState({});
      const [excludedDraft, setExcludedDraft] = useState("");
      const flashTimerRef = useRef(null);
      const dirtyPromptsRef = useRef({});
      const dirtyExcludedRef = useRef(false);
      const mountedRef = useRef(true);
      const refreshSeqRef = useRef(0);
      const savedSettingsRef = useRef(null);
      const pendingPatchesRef = useRef([]);
      const saveQueueRef = useRef(Promise.resolve());
      const draftVersionsRef = useRef({});

      const showPendingSettings = useCallback(() => {
        let next = savedSettingsRef.current;
        for (const patch of pendingPatchesRef.current) {
          const actions = { ...next.actions };
          for (const [id, fields] of Object.entries(patch.actions || {})) {
            actions[id] = { ...actions[id], ...fields };
          }
          next = { ...next, ...patch, actions };
        }
        setSettings(next);
        return next;
      }, []);

      useEffect(() => {
        const onLocaleChange = () => setLocaleTick((t) => t + 1);
        localeListeners.add(onLocaleChange);
        return () => {
          localeListeners.delete(onLocaleChange);
        };
      }, []);

      const flash = useCallback((text, isError = false) => {
        setFeedback({ text, isError });
        if (flashTimerRef.current) {
          clearTimeout(flashTimerRef.current);
          flashTimerRef.current = null;
        }
        if (!isError) {
          flashTimerRef.current = setTimeout(() => {
            setFeedback(null);
            flashTimerRef.current = null;
          }, 3500);
        }
      }, []);

      const dismissFeedback = useCallback(() => {
        if (flashTimerRef.current) {
          clearTimeout(flashTimerRef.current);
          flashTimerRef.current = null;
        }
        setFeedback(null);
      }, []);

      useEffect(() => {
        mountedRef.current = true;
        return () => {
          mountedRef.current = false;
          if (flashTimerRef.current) clearTimeout(flashTimerRef.current);
        };
      }, []);

      const hydrateDrafts = useCallback((s, options = {}) => {
        if (!s) return;
        const { respectDirty = true, patchedActions = null, patchedExcluded = false } = options;
        if (s.actions) {
          const actionKeys = Object.keys(s.actions);
          for (const k of actionKeys) {
            if (patchedActions && patchedActions[k]) {
              dirtyPromptsRef.current[k] = false;
            }
          }
          setPromptDrafts((prev) => {
            const next = { ...prev };
            for (const k of actionKeys) {
              const forcePatched = Boolean(patchedActions && patchedActions[k]);
              if (forcePatched || !respectDirty || !dirtyPromptsRef.current[k]) {
                next[k] = s.actions[k].prompt || "";
              }
            }
            return next;
          });
        }
        if (patchedExcluded) {
          dirtyExcludedRef.current = false;
          setExcludedDraft(Array.isArray(s.excludedApps) ? s.excludedApps.join(", ") : "");
        } else if (!respectDirty || !dirtyExcludedRef.current) {
          setExcludedDraft(Array.isArray(s.excludedApps) ? s.excludedApps.join(", ") : "");
        }
      }, []);

      const refresh = useCallback(async () => {
        const seq = ++refreshSeqRef.current;
        try {
          await saveQueueRef.current;
          if (!mountedRef.current || seq !== refreshSeqRef.current) return;
          const data = await apiRequest("/state", "GET");
          if (!mountedRef.current || seq !== refreshSeqRef.current) return;
          savedSettingsRef.current = data.settings;
          setSettings(data.settings);
          setCatalog(data.catalog);
          setDefaults(data.defaults);
          setRuntime(data.runtime);
          hydrateDrafts(data.settings, { respectDirty: true });
        } catch (err) {
          if (!mountedRef.current || seq !== refreshSeqRef.current) return;
          flash(err.message, true);
        } finally {
          if (mountedRef.current && seq === refreshSeqRef.current) {
            setLoading(false);
          }
        }
      }, [flash, hydrateDrafts]);

      useEffect(() => {
        ensureStyles();
        refresh();
        const onFocus = () => refresh();
        window.addEventListener("focus", onFocus);
        return () => window.removeEventListener("focus", onFocus);
      }, [refresh]);

      const updateSetting = useCallback((patch, okMessage) => {
        if (!savedSettingsRef.current) return;
        ++refreshSeqRef.current;
        const editVersions = { ...draftVersionsRef.current };
        pendingPatchesRef.current.push(patch);
        showPendingSettings();

        const save = async () => {
          let data, failure;
          try {
            data = await apiRequest("/settings", "POST", patch);
            savedSettingsRef.current = data.settings;
          } catch (err) {
            failure = err;
          }
          pendingPatchesRef.current.shift();
          if (!mountedRef.current) return;
          const settings = showPendingSettings();
          if (failure) {
            hydrateDrafts(settings);
            flash(failure.message, true);
            return false;
          }
          if (data.runtime) setRuntime(data.runtime);
          const patchedActions = {};
          for (const [id, action] of Object.entries(patch.actions || {})) {
            if ((action.prompt !== undefined || action.templateId !== undefined) &&
                editVersions[id] === draftVersionsRef.current[id]) patchedActions[id] = true;
          }
          hydrateDrafts(settings, {
            patchedActions,
            patchedExcluded: patch.excludedApps !== undefined &&
              editVersions.excludedApps === draftVersionsRef.current.excludedApps &&
              !pendingPatchesRef.current.some((p) => p.excludedApps !== undefined)
          });
          flash(okMessage || (zh ? "已保存并实时生效" : "Saved and synced"));
          return true;
        };
        saveQueueRef.current = saveQueueRef.current.then(save, save);
        return saveQueueRef.current;
      }, [flash, hydrateDrafts, showPendingSettings, zh]);

      const refreshModels = useCallback(async () => {
        setBusy(true);
        try {
          const data = await apiRequest("/models", "GET");
          setCatalog(data.catalog);
          const count = (data.catalog?.groups || []).reduce(
            (acc, g) => acc + (g.models ? g.models.length : 0),
            0
          );
          flash(zh ? `已刷新，当前共 ${count} 个可用模型` : `Loaded ${count} available models`);
        } catch (err) {
          flash(err.message, true);
        } finally {
          setBusy(false);
        }
      }, [flash, zh]);

      const triggerPreview = useCallback(
        async (actionId) => {
          setBusy(true);
          try {
            const data = await apiRequest("/preview", "POST", { action: actionId || "translate" });
            flash(data.message, !data.delivered);
          } catch (err) {
            flash(err.message, true);
          } finally {
            setBusy(false);
          }
        },
        [flash]
      );

      const restartHelper = useCallback(
        async (rebuild = false) => {
          setBusy(true);
          try {
            const data = await apiRequest("/restart", "POST", { rebuild });
            setRuntime(data.runtime);
            flash(zh ? "划词服务已重启" : "Selection helper restarted");
          } catch (err) {
            flash(err.message, true);
            await refresh();
          } finally {
            setBusy(false);
          }
        },
        [flash, refresh, zh]
      );

      if (loading) {
        return h(
          "div",
          { className: "dsel-wrap" },
          h("p", { className: "dsel-subtitle" }, zh ? "加载中..." : "Loading...")
        );
      }

      if (!settings || !runtime) {
        return h(
          "div",
          { className: "dsel-wrap" },
          h(
            "div",
            {
              role: "alert",
              "aria-live": "polite",
              className: "dsel-notice dsel-notice-err"
            },
            h(
              "span",
              null,
              (feedback && feedback.text) || (zh ? "无法加载划词工具状态" : "Failed to load Selection Tool status")
            ),
            h(
              "button",
              {
                type: "button",
                className: "dsel-btn dsel-btn-sm",
                onClick: refresh
              },
              zh ? "重试" : "Retry"
            )
          )
        );
      }

      const isWin = Boolean(runtime.supported);
      const isRunning = Boolean(runtime.helperRunning);
      const isReady = isRunning && runtime.helperReady;
      const hasErr = Boolean(runtime.helperError);
      const dotClass = hasErr
        ? "dsel-dot-err"
        : isReady && settings.enabled
        ? "dsel-dot-on"
        : "dsel-dot-off";

      let statusTitle = zh ? "全局划词已暂停" : "Selection Tool Paused";
      if (!isWin) statusTitle = zh ? "当前平台暂不支持原生划词" : "Windows Only";
      else if (runtime.helperBuilding) statusTitle = zh ? "正在编译原生划词助手..." : "Building native helper...";
      else if (hasErr) statusTitle = zh ? "划词助手异常" : "Helper Error";
      else if (isReady && settings.enabled) statusTitle = zh ? "全局划词运行中" : "Global Selection Active";
      else if (isRunning) statusTitle = zh ? "正在启动划词助手…" : "Starting selection helper…";

      const defaultSel = catalog && catalog.defaultSelection;
      const followDshLabel = defaultSel
        ? zh
          ? `跟随 DSH 默认模型 (${defaultSel.model})`
          : `Follow DSH Default (${defaultSel.model})`
        : zh
        ? "跟随 DSH 默认模型"
        : "Follow DSH Default";

      const effectiveGlobalProvider = settings.provider || (defaultSel && defaultSel.provider) || "";
      const effectiveGlobalModel = settings.model || (defaultSel && defaultSel.model) || "";
      const globalModelMeta = findCatalogModel(catalog, effectiveGlobalProvider, effectiveGlobalModel);
      const globalModelLabel =
        (globalModelMeta && globalModelMeta.model && globalModelMeta.model.name) ||
        effectiveGlobalModel ||
        (zh ? "未选择模型" : "No model selected");
      const globalEfforts = getModelEfforts(catalog, effectiveGlobalProvider, effectiveGlobalModel);
      const effectiveGlobalEffort = resolveConcreteEffort(settings.reasoningEffort, globalEfforts);

      const actionDefs = (defaults && defaults.actions) || [
        { id: "translate", labelZh: "翻译", labelEn: "Translate" },
        { id: "explain", labelZh: "解释", labelEn: "Explain" },
        { id: "optimize", labelZh: "优化提示词", labelEn: "Optimize Prompt" }
      ];
      const enabledActionCount = actionDefs.filter(
        (d) => settings.actions[d.id] && settings.actions[d.id].enabled
      ).length;

      return h(
        "div",
        { className: "dsel-wrap" },
        h(
          "p",
          { className: "dsel-subtitle" },
          zh
            ? "极简轻量胶囊划词工具（翻译 / 解释 / 优化提示词），右侧「>」展开即可临时/永久切换模型、调节思考强度或直达本地设置窗口；无托盘与任务栏图标，外观自动跟随 DSH 主题。"
            : "Ultra-light capsule selection tool (Translate / Explain / Optimize) with quick '>' drawer & native local settings — trayless, taskbarless, and ephemeral."
        ),

        feedback
          ? h(
              "div",
              {
                role: feedback.isError ? "alert" : "status",
                "aria-live": "polite",
                className: `dsel-notice ${feedback.isError ? "dsel-notice-err" : ""}`
              },
              h("span", null, feedback.text),
              h(
                "button",
                {
                  type: "button",
                  className: "dsel-notice-close",
                  "aria-label": zh ? "关闭提示" : "Dismiss notification",
                  onClick: dismissFeedback
                },
                "×"
              )
            )
          : null,

        // Status Banner
        h(
          "div",
          { className: "dsel-banner" },
          h(
            "div",
            { className: "dsel-status-left" },
            h("span", { className: `dsel-dot ${dotClass}` }),
            h(
              "div",
              null,
              h("div", { className: "dsel-status-title" }, statusTitle),
              h(
                "div",
                { className: "dsel-status-sub" },
                hasErr
                  ? runtime.helperError
                  : isRunning
                  ? zh
                    ? `后台静默监听（无托盘 / 无任务栏图标 · PID ${runtime.helperPid || "-"}）`
                    : `Running silently (no tray / no taskbar · PID ${runtime.helperPid || "-"})`
                  : zh
                  ? "未运行后台监听进程"
                  : "Helper process not running"
              )
            )
          ),
          h(
            "div",
            { className: "dsel-actions" },
            isWin
              ? [
                  h(
                    "button",
                    {
                      key: "preview",
                      type: "button",
                      title: zh ? "使用当前模型处理一段示例文本" : "Run a sample through the selected model",
                      className: "dsel-btn dsel-btn-primary",
                      disabled: busy || !settings.enabled,
                      onClick: () => triggerPreview("translate")
                    },
                    zh ? "预览结果窗" : "Preview Popup"
                  ),
                  h(
                    "button",
                    {
                      key: "models",
                      type: "button",
                      className: "dsel-btn",
                      disabled: busy,
                      onClick: refreshModels
                    },
                    zh ? "刷新模型" : "Refresh Models"
                  ),
                  h(
                    "button",
                    {
                      key: "restart",
                      type: "button",
                      className: "dsel-btn",
                      disabled: busy || !settings.enabled,
                      onClick: () => restartHelper(false)
                    },
                    zh ? "重启监听" : "Restart"
                  )
                ]
              : null
          )
        ),

        // Group 1: General Trigger & Behavior
        h(
          "div",
          { className: "dsel-group" },
          h("div", { className: "dsel-group-label" }, zh ? "基础控制" : "General"),
          h(
            "div",
            { className: "dsel-card" },
            h(SettingRow, {
              title: zh ? "启用全局划词" : "Enable Global Selection",
              desc: zh
                ? "在任意应用中拖拽或双击选中文本时弹出操作条；关闭后会立即停止后台监听进程。"
                : "Show selection toolbar on drag or double-click anywhere. Disabling stops the background helper.",
              control: h(ToggleSwitch, {
                checked: settings.enabled,
                disabled: !isWin,
                onChange: (v) => updateSetting({ enabled: v })
              })
            }),
            h(SettingRow, {
              title: zh ? "划词触发方式" : "Trigger Mode",
              desc: zh
                ? "若担心日常选字误触，可改为按住修饰键划词后再弹出工具条。"
                : "Choose whether the toolbar pops up automatically or only while holding a modifier key.",
              control: h(
                "select",
                {
                  className: "dsel-select",
                  value: settings.triggerMode,
                  disabled: !settings.enabled,
                  onChange: (e) => updateSetting({ triggerMode: e.target.value })
                },
                h("option", { value: "auto" }, zh ? "划词自动弹出（默认）" : "Automatic on selection"),
                h("option", { value: "ctrl" }, zh ? "按住 Ctrl 划词时弹出" : "Hold Ctrl while selecting"),
                h("option", { value: "alt" }, zh ? "按住 Alt 划词时弹出" : "Hold Alt while selecting")
              )
            }),
            h(SettingRow, {
              title: zh ? "最大划词字数" : "Selection Length Limit",
              desc: zh ? "超过上限时处理选区开头，结果窗会标明已截取。" : "Longer selections use the beginning of the text. The popup shows when the input was shortened.",
              control: h("select", {
                className: "dsel-select",
                value: String(settings.maxChars),
                onChange: (e) => updateSetting({ maxChars: Number(e.target.value) })
              }, [...new Set([2000, 4000, 8000, 16000, settings.maxChars])].sort((a, b) => a - b)
                .map((n) => h("option", { key: n, value: String(n) }, String(n))))
            }),
            h(SettingRow, {
              title: zh ? "结果窗口字号" : "Result Window Font Size",
              desc: zh ? "调整结果浮窗内的正文阅读字号。" : "Adjust body text size inside the popup window.",
              control: h(
                "select",
                {
                  className: "dsel-select",
                  value: String(settings.fontSize),
                  onChange: (e) => updateSetting({ fontSize: Number(e.target.value) })
                },
                h("option", { value: "12" }, zh ? "紧凑 (12px)" : "Compact (12px)"),
                h("option", { value: "13" }, zh ? "标准 (13px)" : "Standard (13px)"),
                h("option", { value: "14" }, zh ? "舒适 (14px)" : "Comfortable (14px)"),
                h("option", { value: "15" }, zh ? "较大 (15px)" : "Large (15px)")
              )
            }),
            h(SettingRow, {
              title: zh ? "允许使用剪贴板读取选区" : "Allow Clipboard Fallback",
              desc: zh
                ? "优先使用 Windows 辅助功能读取选区。回退时会向原应用发送 Ctrl+C，并尝试还原先前文本。剪贴板含图片、文件等格式时跳过回退。"
                : "Read via UI Automation first. Fallback uses Ctrl+C in the source app and restores supported text formats. Images, files and unsupported formats skip fallback.",
              control: h(ToggleSwitch, {
                checked: settings.clipboardFallback,
                disabled: !settings.enabled,
                onChange: (v) => updateSetting({ clipboardFallback: v })
              })
            }),
            h(SettingRow, {
              title: zh ? "极速精简响应" : "Fast Response Mode",
              desc: zh
                ? "划词弹出时预热路由、采用低 Token 提示词抑制过度思考，并在关闭思考时设置合理输出上限以加快首字速度。"
                : "Pre-warm route on hover, minimize overthinking, and cap output tokens on non-reasoning runs for lower TTFT.",
              control: h(ToggleSwitch, {
                checked: settings.fastMode !== false,
                onChange: (v) => updateSetting({ fastMode: v })
              })
            })
          )
        ),

        // Group 2: Model Configuration (All DSH Available Models)
        h(
          "div",
          { className: "dsel-group" },
          h("div", { className: "dsel-group-label" }, zh ? "模型与翻译" : "Model & Translation"),
          catalog?.failures?.length ? h("div", { className: "dsel-status-sub", role: "status" },
            zh ? catalog.failures.map((f) => f.name || f.id).join("、") + " 的模型列表加载失败"
              : "Could not load models from " + catalog.failures.map((f) => f.name || f.id).join(", ")
          ) : null,
          h(
            "div",
            { className: "dsel-card" },
            h(SettingRow, {
              title: zh ? "默认模型" : "Default Model",
              desc: zh
                ? "支持选用 DSH 内所有已注册的可用模型（含官方 DeepSeek、自定义模型及插件接入模型）。"
                : "Choose any model available across all registered providers in DSH.",
              control: h(ModelSelectBox, {
                catalog,
                provider: settings.provider,
                model: settings.model,
                emptyLabel: followDshLabel,
                zh,
                onChange: ({ provider, model }) => {
                  const effP = provider || (defaultSel && defaultSel.provider) || "";
                  const effM = model || (defaultSel && defaultSel.model) || "";
                  const nextEff = pickFastestEffort(getModelEfforts(catalog, effP, effM));
                  updateSetting({ provider, model, reasoningEffort: nextEff });
                }
              })
            }),
            effectiveGlobalModel
              ? h(SettingRow, {
                  title: zh ? "思考强度" : "Reasoning Effort",
                  desc:
                    globalEfforts.length === 0
                      ? zh
                        ? "当前模型无思考档位选项，将直接快速输出。"
                        : "This model outputs directly without configurable reasoning effort."
                      : globalEfforts.length === 1
                      ? zh
                        ? "当前模型仅开放单一固定思考档位，无法手动切换；如需更快响应，可换选支持「关闭」或「低」档位的模型。"
                        : "This model only supports one fixed reasoning tier. Switch to a model with 'off' or 'low' for faster output."
                      : zh
                      ? "拖动或点击胶囊轨道调节思考档位；已严格移除「默认」选项，所有档位均为明确生效值。"
                      : "Drag or click stops along the capsule track. All tiers are concrete values.",
                  control: h(ReasoningEffortSlider, {
                    efforts: globalEfforts,
                    value: effectiveGlobalEffort,
                    modelLabel: globalModelLabel,
                    zh,
                    onChange: (nextEffort) => updateSetting({ reasoningEffort: nextEffort })
                  })
                })
              : null,
            h(SettingRow, {
              title: zh ? "翻译目标语言" : "Translation Target",
              desc: zh
                ? "控制「翻译」功能的默认目标语言规则（支持在下方提示词中使用 {{TARGET_RULE}} 占位符）。"
                : "Default target language rule for the Translate action.",
              control: h(
                "select",
                {
                  className: "dsel-select",
                  value: settings.translateTarget,
                  onChange: (e) => updateSetting({ translateTarget: e.target.value })
                },
                ((defaults && defaults.translateTargets) || []).map((t) =>
                  h("option", { key: t.id, value: t.id }, zh ? t.labelZh : t.labelEn)
                )
              )
            })
          )
        ),

        // Group 3: Actions (Translate / Explain / Optimize Prompt)
        h(
          "div",
          { className: "dsel-group" },
          h("div", { className: "dsel-group-label" }, zh ? "划词功能（弹窗工具条）" : "Selection Actions"),
          h(
            "div",
            { className: "dsel-card" },
            actionDefs.map((def) => {
              const cfg = settings.actions[def.id] || { enabled: true, provider: "", model: "", prompt: "" };
              const isOpen = expandedAction === def.id;
              const overrideMeta = findCatalogModel(catalog, cfg.provider, cfg.model);
              const overrideEfforts = filterEfforts(
                overrideMeta && overrideMeta.model.reasoning && overrideMeta.model.reasoning.efforts
              );
              const effectiveOverrideEffort = resolveConcreteEffort(cfg.reasoningEffort, overrideEfforts);
              const overrideModelLabel =
                (overrideMeta && overrideMeta.model && overrideMeta.model.name) || cfg.model || "";
              const modelBadge =
                cfg.provider && cfg.model
                  ? overrideModelLabel
                  : zh
                  ? "使用默认模型"
                  : "Default model";

              const tplGroup = getEffectiveTemplatesForAction(defaults, def.id, cfg);
              const templates = tplGroup.all;
              const builtinTemplates = tplGroup.builtins;
              const customTemplates = tplGroup.custom;
              const rawCustomList = Array.isArray(cfg.customTemplates) ? cfg.customTemplates : [];
              const rawHiddenList = Array.isArray(cfg.hiddenTemplates) ? cfg.hiddenTemplates : [];
              const activeDraft =
                promptDrafts[def.id] !== undefined ? promptDrafts[def.id] : cfg.prompt || "";
              const normDraft = normalizePromptLineEndings(activeDraft);
              const matchedByPrompt =
                templates.find((t) => normalizePromptLineEndings(t.prompt) === normDraft) || null;
              const matchedById =
                (cfg.templateId && templates.find((t) => t.id === cfg.templateId)) || null;
              const matchedTemplate =
                matchedById && normalizePromptLineEndings(matchedById.prompt) === normDraft
                  ? matchedById
                  : matchedByPrompt;
              const isCustomPrompt = !matchedTemplate;
              const isPromptDirty = Boolean(dirtyPromptsRef.current[def.id]);
              const generalTemplate =
                getTemplatesForAction(defaults, def.id).find((t) => t.id === "general") ||
                templates[0] ||
                null;
              const isEditingThisTpl = Boolean(tplEditor && tplEditor.actionId === def.id);
              const isConfirmingDel = Boolean(
                matchedTemplate &&
                  tplDeleteConfirm &&
                  tplDeleteConfirm.actionId === def.id &&
                  tplDeleteConfirm.templateId === matchedTemplate.id
              );
              const canDeleteActive = Boolean(matchedTemplate && templates.length > 1);
              const templateBadgeText = matchedTemplate
                ? zh
                  ? matchedTemplate.labelZh
                  : matchedTemplate.labelEn
                : zh
                ? "已自定义"
                : "Custom";

              const commitTemplateEditor = () => {
                if (!tplEditor || tplEditor.actionId !== def.id) return;
                const cleanName = String(tplEditor.name || "").replace(/[\r\n\0]+/g, "").trim().slice(0, 40);
                const cleanPrompt = normalizePromptLineEndings(activeDraft).slice(0, 4000).trim();
                if (!cleanName) {
                  flash(zh ? "请输入模板名称" : "Please enter a template name", true);
                  return;
                }
                if (!cleanPrompt) {
                  flash(zh ? "系统提示词不能为空" : "Prompt content cannot be empty", true);
                  return;
                }
                if (tplEditor.mode !== "edit" && rawCustomList.length >= 32) {
                  flash(
                    zh ? "最多可保存 32 个自定义/修改模板" : "Up to 32 custom or modified templates allowed",
                    true
                  );
                  return;
                }
                const targetId =
                  tplEditor.mode === "edit" && tplEditor.targetId
                    ? tplEditor.targetId
                    : generateCustomTemplateId();
                const nextCustom = rawCustomList.filter((item) => item && item.id !== targetId);
                nextCustom.push({ id: targetId, label: cleanName, prompt: cleanPrompt });
                const nextHidden = rawHiddenList.filter((hid) => hid !== targetId);
                setTplEditor(null);
                setTplDeleteConfirm(null);
                setPromptDrafts((prev) => ({ ...prev, [def.id]: cleanPrompt }));
                dirtyPromptsRef.current[def.id] = false;
                updateSetting(
                  {
                    actions: {
                      [def.id]: {
                        customTemplates: nextCustom,
                        hiddenTemplates: nextHidden,
                        templateId: targetId,
                        prompt: cleanPrompt
                      }
                    }
                  },
                  tplEditor.mode === "edit"
                    ? zh
                      ? `已更新模板「${cleanName}」`
                      : `Updated template "${cleanName}"`
                    : zh
                    ? `已新增模板「${cleanName}」`
                    : `Added template "${cleanName}"`
                );
              };

              const handleDeleteActiveTemplate = () => {
                if (!matchedTemplate || templates.length <= 1) return;
                if (!isConfirmingDel) {
                  setTplDeleteConfirm({ actionId: def.id, templateId: matchedTemplate.id });
                  return;
                }
                const delId = matchedTemplate.id;
                const delName = zh ? matchedTemplate.labelZh : matchedTemplate.labelEn;
                const nextCustom = rawCustomList.filter((item) => item && item.id !== delId);
                const nextHidden = matchedTemplate.isBuiltin
                  ? Array.from(new Set([...rawHiddenList, delId]))
                  : rawHiddenList;
                const remaining = getEffectiveTemplatesForAction(defaults, def.id, {
                  customTemplates: nextCustom,
                  hiddenTemplates: nextHidden
                }).all;
                const fallback = remaining.find((t) => t.id === "general") || remaining[0];
                const nextPrompt = fallback ? fallback.prompt : (generalTemplate ? generalTemplate.prompt : "");
                const nextTplId = fallback ? fallback.id : "general";
                setTplDeleteConfirm(null);
                setTplEditor(null);
                setPromptDrafts((prev) => ({ ...prev, [def.id]: nextPrompt }));
                dirtyPromptsRef.current[def.id] = false;
                updateSetting(
                  {
                    actions: {
                      [def.id]: {
                        customTemplates: nextCustom,
                        hiddenTemplates: nextHidden,
                        templateId: nextTplId,
                        prompt: nextPrompt
                      }
                    }
                  },
                  zh ? `已删除模板「${delName}」` : `Deleted template "${delName}"`
                );
              };

              const handleRestoreBuiltins = () => {
                const builtinIdSet = new Set(getTemplatesForAction(defaults, def.id).map((b) => b.id));
                const keptCustom = rawCustomList.filter((item) => item && !builtinIdSet.has(item.id));
                const defPrompt =
                  (generalTemplate && generalTemplate.prompt) ||
                  (defaults && defaults.prompts && defaults.prompts[def.id]) ||
                  "";
                setTplDeleteConfirm(null);
                setTplEditor(null);
                setPromptDrafts((prev) => ({ ...prev, [def.id]: defPrompt }));
                dirtyPromptsRef.current[def.id] = false;
                updateSetting(
                  {
                    actions: {
                      [def.id]: {
                        customTemplates: keptCustom,
                        hiddenTemplates: [],
                        templateId: "general",
                        prompt: defPrompt
                      }
                    }
                  },
                  zh ? "已恢复全部内置模板" : "Restored all built-in templates"
                );
              };

              return h(
                "div",
                {
                  key: def.id,
                  className: `dsel-row-col${isOpen ? " dsel-row-col-open" : ""}`
                },
                h(
                  "div",
                  { className: "dsel-row-head" },
                  h(
                    "div",
                    { className: "dsel-row-info" },
                    h(
                      "div",
                      { className: "dsel-row-title" },
                      h("span", null, zh ? def.labelZh : def.labelEn),
                      h("span", { className: "dsel-pill" }, modelBadge),
                      h(
                        "span",
                        { className: `dsel-pill${isCustomPrompt ? " dsel-pill-custom" : ""}` },
                        templateBadgeText
                      )
                    )
                  ),
                  h(
                    "div",
                    { className: "dsel-ctrl-row" },
                    h(
                      "button",
                      {
                        type: "button",
                        className: "dsel-btn dsel-btn-sm",
                        onClick: () => {
                          setTplEditor(null);
                          setTplDeleteConfirm(null);
                          setExpandedAction(isOpen ? null : def.id);
                        }
                      },
                      isOpen ? (zh ? "收起" : "Hide") : (zh ? "自定义" : "Configure")
                    ),
                    h(ToggleSwitch, {
                      checked: cfg.enabled,
                      disabled: cfg.enabled && enabledActionCount <= 1,
                      onChange: (v) =>
                        updateSetting({
                          actions: { [def.id]: { enabled: v } }
                        })
                    })
                  )
                ),
                isOpen
                  ? h(
                      "div",
                      { className: "dsel-action-detail" },
                      h(
                        "div",
                        { className: "dsel-field-line" },
                        h("span", { className: "dsel-field-label" }, zh ? "单独指定模型" : "Override Model"),
                        h(ModelSelectBox, {
                          catalog,
                          provider: cfg.provider,
                          model: cfg.model,
                          emptyLabel: zh ? "使用上方全局默认模型" : "Use global default model",
                          zh,
                          onChange: ({ provider, model }) => {
                            const nextEff =
                              provider && model
                                ? pickFastestEffort(getModelEfforts(catalog, provider, model))
                                : "";
                            updateSetting({
                              actions: { [def.id]: { provider, model, reasoningEffort: nextEff } }
                            });
                          }
                        })
                      ),
                      cfg.provider && cfg.model
                        ? h(
                            "div",
                            { className: "dsel-field-line" },
                            h("span", { className: "dsel-field-label" }, zh ? "思考强度" : "Reasoning Effort"),
                            h(ReasoningEffortSlider, {
                              efforts: overrideEfforts,
                              value: effectiveOverrideEffort,
                              modelLabel: overrideModelLabel,
                              zh,
                              onChange: (nextEffort) =>
                                updateSetting({
                                  actions: { [def.id]: { reasoningEffort: nextEffort } }
                                })
                            })
                          )
                        : null,
                      templates.length > 0
                        ? h(
                            "div",
                            { className: "dsel-tpl-section" },
                            h(
                              "div",
                              { className: "dsel-field-line" },
                              h(
                                "span",
                                { className: "dsel-field-label" },
                                h("span", null, zh ? "场景模板" : "Scenario Template"),
                                isCustomPrompt
                                  ? h(
                                      "span",
                                      { className: "dsel-pill dsel-pill-custom" },
                                      zh ? "未命名自定义" : "Unsaved Custom"
                                    )
                                  : matchedTemplate && matchedTemplate.isModified
                                  ? h(
                                      "span",
                                      { className: "dsel-pill" },
                                      zh ? "已修改" : "Modified"
                                    )
                                  : matchedTemplate && matchedTemplate.isCustom
                                  ? h(
                                      "span",
                                      { className: "dsel-pill" },
                                      zh ? "自定义" : "Custom"
                                    )
                                  : null
                              ),
                              h(
                                "div",
                                { className: "dsel-tpl-controls" },
                                h(
                                  "select",
                                  {
                                    className: "dsel-select dsel-tpl-select",
                                    "aria-label": zh ? "场景模板" : "Scenario Template",
                                    value: matchedTemplate ? matchedTemplate.id : "custom",
                                    onChange: (e) => {
                                      const nextId = e.target.value;
                                      setTplDeleteConfirm(null);
                                      setTplEditor(null);
                                      if (nextId === "custom") return;
                                      const picked = templates.find((t) => t.id === nextId);
                                      if (!picked) return;
                                      setPromptDrafts((prev) => ({ ...prev, [def.id]: picked.prompt }));
                                      dirtyPromptsRef.current[def.id] = false;
                                      updateSetting(
                                        {
                                          actions: {
                                            [def.id]: { templateId: picked.id, prompt: picked.prompt }
                                          }
                                        },
                                        zh
                                          ? `已切换至「${picked.labelZh}」模板`
                                          : `Applied "${picked.labelEn}" template`
                                      );
                                    }
                                  },
                                  isCustomPrompt
                                    ? h(
                                        "option",
                                        { value: "custom" },
                                        zh ? "自定义提示词（未保存为模板）" : "Custom Prompt (unsaved)"
                                      )
                                    : null,
                                  builtinTemplates.length > 0
                                    ? h(
                                        "optgroup",
                                        { label: zh ? "内置模板" : "Built-in Templates" },
                                        builtinTemplates.map((tpl) =>
                                          h(
                                            "option",
                                            { key: tpl.id, value: tpl.id },
                                            (zh ? tpl.labelZh : tpl.labelEn) +
                                              (tpl.isModified ? (zh ? " · 已修改" : " · Modified") : "")
                                          )
                                        )
                                      )
                                    : null,
                                  customTemplates.length > 0
                                    ? h(
                                        "optgroup",
                                        { label: zh ? "自定义模板" : "Custom Templates" },
                                        customTemplates.map((tpl) =>
                                          h(
                                            "option",
                                            { key: tpl.id, value: tpl.id },
                                            tpl.labelZh
                                          )
                                        )
                                      )
                                    : null
                                ),
                                h(
                                  "button",
                                  {
                                    type: "button",
                                    className: "dsel-btn dsel-btn-sm",
                                    onClick: () => {
                                      setTplDeleteConfirm(null);
                                      setTplEditor({
                                        actionId: def.id,
                                        mode: "add",
                                        targetId: "",
                                        name: ""
                                      });
                                    }
                                  },
                                  zh ? "新增" : "Add"
                                ),
                                matchedTemplate
                                  ? h(
                                      "button",
                                      {
                                        type: "button",
                                        className: "dsel-btn dsel-btn-sm",
                                        onClick: () => {
                                          setTplDeleteConfirm(null);
                                          setTplEditor({
                                            actionId: def.id,
                                            mode: "edit",
                                            targetId: matchedTemplate.id,
                                            name: zh ? matchedTemplate.labelZh : matchedTemplate.labelEn
                                          });
                                        }
                                      },
                                      zh ? "修改" : "Edit"
                                    )
                                  : null,
                                matchedTemplate
                                  ? h(
                                      "button",
                                      {
                                        type: "button",
                                        className: `dsel-btn dsel-btn-sm${
                                          isConfirmingDel ? " dsel-btn-danger" : ""
                                        }`,
                                        disabled: !canDeleteActive,
                                        title: !canDeleteActive
                                          ? zh
                                            ? "至少保留一个模板"
                                            : "Keep at least one template"
                                          : undefined,
                                        onClick: handleDeleteActiveTemplate
                                      },
                                      isConfirmingDel
                                        ? zh
                                          ? "确认删除"
                                          : "Confirm"
                                        : zh
                                        ? "删除"
                                        : "Delete"
                                    )
                                  : null,
                                tplGroup.hasBuiltinChanges
                                  ? h(
                                      "button",
                                      {
                                        type: "button",
                                        className: "dsel-btn dsel-btn-sm",
                                        onClick: handleRestoreBuiltins
                                      },
                                      zh ? "恢复内置" : "Restore"
                                    )
                                  : null
                              )
                            ),
                            isEditingThisTpl
                              ? h(
                                  "div",
                                  { className: "dsel-tpl-editor" },
                                  h(
                                    "span",
                                    { className: "dsel-tpl-editor-tag" },
                                    tplEditor.mode === "edit"
                                      ? zh
                                        ? "修改模板"
                                        : "Edit"
                                      : zh
                                      ? "新建模板"
                                      : "New"
                                  ),
                                  h("input", {
                                    type: "text",
                                    className: "dsel-input",
                                    style: { height: "28px" },
                                    maxLength: 40,
                                    placeholder: zh
                                      ? "输入模板名称（配合下方提示词一起保存）"
                                      : "Template name (saves with prompt below)",
                                    value: tplEditor.name,
                                    onChange: (e) => {
                                      const val = e.target.value;
                                      setTplEditor((prev) => (prev ? { ...prev, name: val } : null));
                                    },
                                    onKeyDown: (e) => {
                                      if (e.key === "Enter") {
                                        e.preventDefault();
                                        commitTemplateEditor();
                                      } else if (e.key === "Escape") {
                                        e.preventDefault();
                                        setTplEditor(null);
                                      }
                                    }
                                  }),
                                  h(
                                    "button",
                                    {
                                      type: "button",
                                      className: "dsel-btn dsel-btn-sm",
                                      onClick: () => setTplEditor(null)
                                    },
                                    zh ? "取消" : "Cancel"
                                  ),
                                  h(
                                    "button",
                                    {
                                      type: "button",
                                      className: "dsel-btn dsel-btn-primary dsel-btn-sm",
                                      onClick: commitTemplateEditor
                                    },
                                    zh ? "保存模板" : "Save"
                                  )
                                )
                              : null,
                            h(
                              "div",
                              { className: "dsel-tpl-desc" },
                              matchedTemplate
                                ? zh
                                  ? matchedTemplate.descZh
                                  : matchedTemplate.descEn
                                : zh
                                ? "当前正在使用未命名自定义提示词；点击「新增」可将其保存为可复用模板。"
                                : "Using an unnamed custom prompt. Click Add to save it as a reusable template."
                            )
                          )
                        : null,
                      h(
                        "div",
                        { className: "dsel-field-line" },
                        h("span", { className: "dsel-field-label" }, zh ? "系统提示词" : "System Prompt"),
                        h(
                          "div",
                          { className: "dsel-ctrl-row" },
                          h(
                            "button",
                            {
                              type: "button",
                              className: "dsel-btn dsel-btn-sm",
                              onClick: () => {
                                setTplEditor(null);
                                setTplDeleteConfirm(null);
                                if (matchedTemplate && matchedTemplate.isBuiltin && matchedTemplate.isModified) {
                                  const factoryTpl = getTemplatesForAction(defaults, def.id).find(
                                    (t) => t.id === matchedTemplate.id
                                  );
                                  if (factoryTpl) {
                                    const nextCustom = rawCustomList.filter(
                                      (item) => item && item.id !== factoryTpl.id
                                    );
                                    setPromptDrafts((prev) => ({ ...prev, [def.id]: factoryTpl.prompt }));
                                    dirtyPromptsRef.current[def.id] = false;
                                    updateSetting(
                                      {
                                        actions: {
                                          [def.id]: {
                                            customTemplates: nextCustom,
                                            hiddenTemplates: rawHiddenList,
                                            templateId: factoryTpl.id,
                                            prompt: factoryTpl.prompt
                                          }
                                        }
                                      },
                                      zh
                                        ? `已恢复内置「${factoryTpl.labelZh}」`
                                        : `Restored built-in "${factoryTpl.labelEn}"`
                                    );
                                    return;
                                  }
                                }
                                const defPrompt =
                                  (generalTemplate && generalTemplate.prompt) ||
                                  (defaults && defaults.prompts && defaults.prompts[def.id]) ||
                                  "";
                                const hadGeneralHidden = rawHiddenList.includes("general");
                                const hadGeneralOverride = rawCustomList.some(
                                  (item) => item && item.id === "general"
                                );
                                const nextPatch = { templateId: "general", prompt: defPrompt };
                                if (hadGeneralHidden || hadGeneralOverride) {
                                  nextPatch.customTemplates = rawCustomList.filter(
                                    (item) => item && item.id !== "general"
                                  );
                                  nextPatch.hiddenTemplates = rawHiddenList.filter(
                                    (hid) => hid !== "general"
                                  );
                                }
                                setPromptDrafts((prev) => ({ ...prev, [def.id]: defPrompt }));
                                dirtyPromptsRef.current[def.id] = false;
                                updateSetting(
                                  { actions: { [def.id]: nextPatch } },
                                  zh ? "已恢复通用默认模板" : "Restored general default template"
                                );
                              }
                            },
                            zh ? "恢复默认" : "Reset"
                          ),
                          h(
                            "button",
                            {
                              type: "button",
                              className: `dsel-btn dsel-btn-primary dsel-btn-sm${
                                isPromptDirty ? " dsel-btn-dirty" : ""
                              }`,
                              onClick: () => {
                                const trimmed = normalizePromptLineEndings(activeDraft);
                                const patch = trimmed
                                  ? {
                                      prompt: activeDraft,
                                      ...(matchedTemplate ? { templateId: matchedTemplate.id } : {})
                                    }
                                  : { prompt: activeDraft };
                                updateSetting({
                                  actions: { [def.id]: patch }
                                });
                              }
                            },
                            isPromptDirty ? h("span", { className: "dsel-dirty-dot" }) : null,
                            zh ? "保存提示词" : "Save Prompt"
                          )
                        )
                      ),
                      h("textarea", {
                        className: "dsel-textarea",
                        value: activeDraft,
                        onChange: (e) => {
                          const val = e.target.value;
                          draftVersionsRef.current[def.id] = (draftVersionsRef.current[def.id] || 0) + 1;
                          dirtyPromptsRef.current[def.id] =
                            val.replace(/\r\n?/g, "\n") !==
                            String(cfg.prompt || "").replace(/\r\n?/g, "\n");
                          setPromptDrafts((prev) => ({ ...prev, [def.id]: val }));
                        }
                      })
                    )
                  : null
              );
            })
          )
        ),

        h(WorkflowPreferences, { settings, catalog, defaults, runtime, zh, updateSetting, refresh, flash }),
        // Group 4: Excluded Apps
        h(
          "div",
          { className: "dsel-group" },
          h("div", { className: "dsel-group-label" }, zh ? "排除应用" : "Excluded Applications"),
          h(
            "div",
            { className: "dsel-card" },
            h(
              "div",
              { className: "dsel-row-col" },
              h(
                "div",
                { className: "dsel-row-info" },
                h("div", { className: "dsel-row-title" }, zh ? "黑名单进程名" : "Excluded Process Names"),
                h(
                  "div",
                  { className: "dsel-row-desc" },
                  zh
                    ? "在这些应用中划词时不会弹出工具条（以逗号分隔，如 mstsc.exe, vmware.exe）。"
                    : "Comma-separated process names where global selection will stay silent."
                )
              ),
              h(
                "div",
                { style: { display: "flex", gap: "8px", alignItems: "center" } },
                h("input", {
                  type: "text",
                  className: "dsel-input",
                  value: excludedDraft,
                  placeholder: "mstsc.exe, vmware.exe",
                  onChange: (e) => {
                    const val = e.target.value;
                    draftVersionsRef.current.excludedApps = (draftVersionsRef.current.excludedApps || 0) + 1;
                    const syncedExcluded = Array.isArray(settings.excludedApps)
                      ? settings.excludedApps.join(", ")
                      : "";
                    dirtyExcludedRef.current = val.trim() !== syncedExcluded.trim();
                    setExcludedDraft(val);
                  }
                }),
                h(
                  "button",
                  {
                    type: "button",
                    className: `dsel-btn${dirtyExcludedRef.current ? " dsel-btn-dirty" : ""}`,
                    onClick: () => updateSetting({ excludedApps: excludedDraft })
                  },
                  dirtyExcludedRef.current ? h("span", { className: "dsel-dirty-dot" }) : null,
                  zh ? "保存" : "Save"
                )
              )
            )
          )
        ),

        // Ephemeral Privacy Notice
        h(
          "div",
          { className: "dsel-privacy-note" },
          zh
            ? "选区及主动补充的语境会提交给所选模型。追问默认仅在当前窗口内保留，只有确认保存到 DSH 才会创建会话。关闭窗口会取消生成。模型服务、DSH 扩展及剪贴板管理器有各自的数据处理设置。"
            : "Selected text and context you add go to the selected model. Follow-ups stay in this window until you explicitly save to DSH. Closing cancels generation. Providers, extensions and clipboard managers may have separate retention settings."
        )
      );
    }

    const inject = ["slots"];

    function apply(ctx) {
      let hasAuthoritativeTheme = false;
      let hasAuthoritativeLocale = false;

      if (typeof ctx.inject === "function") {
        ctx.inject(["theme"], (tctx) => {
          hasAuthoritativeTheme = true;
          try {
            if (typeof tctx.theme?.getTheme === "function") {
              syncFromThemeSnapshot(tctx.theme.getTheme());
            }
          } catch {}
        });

        ctx.inject(["locale"], (lctx) => {
          try {
            if (typeof lctx.locale?.getLocale === "function") {
              const snap = lctx.locale.getLocale();
              if (extractLocaleCode(snap)) {
                hasAuthoritativeLocale = true;
                setAuthoritativeLocale(snap);
              }
            }
          } catch {}
        });
      }
      if (typeof ctx.on === "function") {
        ctx.on("theme/change", (snapshot) => {
          hasAuthoritativeTheme = true;
          syncFromThemeSnapshot(snapshot);
        });
        ctx.on("locale/change", (snapshot) => {
          hasAuthoritativeLocale = true;
          setAuthoritativeLocale(snapshot);
        });
      }
      if (typeof document !== "undefined" && typeof MutationObserver === "function") {
        const observers = [];
        if (document.body) {
          if (!hasAuthoritativeTheme) syncDshThemeToHost();
          const bodyObs = new MutationObserver(() => {
            if (!hasAuthoritativeTheme) syncDshThemeToHost();
          });
          bodyObs.observe(document.body, {
            attributes: true,
            attributeFilter: ["data-ds-dark-theme"]
          });
          observers.push(bodyObs);
        }
        if (document.documentElement) {
          const docObs = new MutationObserver(() => {
            if (!hasAuthoritativeTheme) syncDshThemeToHost();
            if (!hasAuthoritativeLocale) notifyLocaleListeners();
          });
          docObs.observe(document.documentElement, {
            attributes: true,
            attributeFilter: ["data-ds-theme-source", "lang"]
          });
          observers.push(docObs);
        }
        if (observers.length > 0 && typeof ctx.effect === "function") {
          ctx.effect(() => () => {
            for (const o of observers) o.disconnect();
          });
        }
      }

      const label = () => (isZhLocale() ? "划词工具" : "Selection Tool");

      ctx.slots.inject("settings.section.icon", () =>
        ctx.slots.register(
          {
            name: "settings.section.icon",
            id: "dsh-select",
            order: 86,
            label
          },
          (props) => h(NavIcon, { size: props && props.size })
        )
      );

      ctx.slots.inject("settings.section", () =>
        ctx.slots.register(
          {
            name: "settings.section",
            id: "dsh-select",
            order: 86,
            label
          },
          DshSelectSettingsSection
        )
      );
    }

    exports.apply = apply;
    exports.inject = inject;
    return module.exports;
  }
});
