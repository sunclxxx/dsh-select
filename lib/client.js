window.__ModuleLoader__.load({
  id: "dsh-select",
  factory: (require) => {
    var module = { exports: {} };
    var exports = module.exports;
    Object.defineProperty(exports, Symbol.toStringTag, { value: "Module" });

    const React = require("react");
    const h = React.createElement;
    const { useState, useEffect, useCallback, useRef } = React;

    const STYLE_ID = "dsh-select-settings-style";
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
  color-scheme: light;
  --dsel-surface: #ffffff;
  --dsel-surface-subtle: #f7f7f7;
  --dsel-border: #e1e1e1;
  --dsel-border-soft: #ededed;
  --dsel-text: #181818;
  --dsel-muted: #656565;
  --dsel-switch-off: #949494;
  --dsel-accent: #1b1b1b;
  --dsel-accent-soft: #f1f1f1;
  --dsel-accent-border: #bcbcbc;
  --dsel-btn-primary-fg: #ffffff;
  --dsel-btn-primary-hover: #383838;
  --dsel-slider-track: #e9e9e9;
  --dsel-slider-fill: #0285ff;
  --dsel-slider-dot-filled: #4da9ff;
  --dsel-slider-dot-empty: #b5b6b7;
  --dsel-slider-label: #004f99;
  --dsel-slider-model: #6a6b6d;
  --dsel-input-bg: var(--dsel-surface);
  --dsel-switch-on: var(--dsel-accent);
  --dsel-thumb-on: var(--dsel-btn-primary-fg);
  --dsel-btn-primary-bg: var(--dsel-accent);
  --dsel-accent-text: var(--dsel-text);
  --dsel-hover: var(--dsel-accent-soft);
  --dsel-danger: var(--dsel-text);
  --dsel-success: var(--dsel-text);
  --dsel-custom-bg: var(--dsel-surface-subtle);
  --dsel-custom-fg: var(--dsel-text);
  --dsel-custom-border: var(--dsel-accent-border);
  display: flex;
  flex-direction: column;
  container: dsel / inline-size;
  color: var(--dsel-text);
  font: 13px/1.55 system-ui, "Microsoft YaHei UI", sans-serif;
  overflow-wrap: anywhere;
  gap: 14px;
  min-width: 0;
  width: 100%;
  max-width: 660px;
  padding-bottom: 18px;
}
body[data-ds-dark-theme]:not([data-ds-dark-theme="false"]):not([data-ds-dark-theme="0"]) .dsel-wrap {
  color-scheme: dark;
  --dsel-surface: #1d1d1d;
  --dsel-surface-subtle: #262626;
  --dsel-border: #3e3e3e;
  --dsel-border-soft: #323232;
  --dsel-text: #f5f5f5;
  --dsel-muted: #aeaeae;
  --dsel-switch-off: #747474;
  --dsel-accent: #f2f2f2;
  --dsel-accent-soft: #323232;
  --dsel-accent-border: #626262;
  --dsel-btn-primary-fg: #171717;
  --dsel-btn-primary-hover: #d8d8d8;
  --dsel-slider-track: #424244;
  --dsel-slider-dot-empty: #89898c;
  --dsel-slider-label: #7ec2ff;
  --dsel-slider-model: #aeaeae;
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
.dsel-wrap, .dsel-wrap * { box-sizing: border-box; }
.dsel-heading { display: flex; align-items: center; gap: 12px; }
.dsel-logo, .dsel-symbol {
  display: inline-grid;
  place-items: center;
  flex: none;
  background: var(--dsel-accent-soft);
  color: var(--dsel-accent-text);
}
.dsel-logo { width: 34px; height: 34px; border-radius: 10px; }
.dsel-symbol { width: 26px; height: 26px; border-radius: 7px; }
.dsel-heading h2 { margin: 0 0 2px; color: var(--dsel-text); line-height: 1.4; font-size: 16px; font-weight: 650; }
.dsel-tabs {
  display: flex;
  gap: 4px;
  border-bottom: 1px solid var(--dsel-border);
}
.dsel-tab {
  flex: 1;
  min-width: 0;
  min-height: 34px;
  padding: 5px 3px;
  background: none;
  color: var(--dsel-muted);
  border: 0;
  border-bottom: 2px solid transparent;
  font: inherit;
  cursor: pointer;
}
.dsel-tab[aria-selected="true"] { border-bottom-color: var(--dsel-accent); font-weight: 600; color: var(--dsel-accent-text); }
.dsel-tab:hover { background: var(--dsel-accent-soft); border-radius: 8px 8px 0 0; }
.dsel-tab:focus-visible { outline: 2px solid var(--dsel-accent); outline-offset: -2px; }
.dsel-page { display: grid; gap: 14px; grid-template-columns: minmax(0, 1fr); }
.dsel-page[hidden] { display: none; }
.dsel-subtitle {
  margin: 0;
  font-size: 12px;
  line-height: 20px;
  color: var(--dsel-muted);
}
.dsel-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 12px;
  padding: 10px 13px;
  border: 1px solid var(--dsel-border);
  border-radius: 10px;
  background: var(--dsel-surface);
}
.dsel-status-left {
  display: flex;
  align-items: center;
  gap: 10px;
  flex: 1 1 166px;
  min-width: 0;
}
.dsel-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  flex: none;
  transition: background-color 0.2s ease, box-shadow 0.2s ease;
}
.dsel-dot-on { background: var(--dsel-accent); box-shadow: 0 0 0 3px var(--dsel-accent-soft); }
.dsel-dot-off { border: 1.5px solid var(--dsel-muted); }
.dsel-dot-err { width: 14px; height: 14px; color: var(--dsel-btn-primary-fg); background: var(--dsel-accent); text-align: center; font: 700 11px/14px sans-serif; }
.dsel-dot-err::before { content: "!"; }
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
.dsel-preview-info { display: none; }
.dsel-banner:has(.dsel-preview:is(:hover, :focus-visible)) .dsel-managed { display: none; }
.dsel-banner:has(.dsel-preview:is(:hover, :focus-visible)) .dsel-preview-info { display: inline; }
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
  min-height: 30px;
  padding: 4px 10px;
  border-radius: 8px;
  border: 1px solid var(--dsel-border);
  background: var(--dsel-input-bg);
  color: var(--dsel-text);
  font: inherit;
  font-size: 13px;
  font-weight: 500;
  line-height: 1.4;
  cursor: pointer;
  transition: background 0.15s ease, border-color 0.15s ease, transform 0.12s ease, opacity 0.15s ease;
}
.dsel-btn:hover:not(:disabled) {
  background: var(--dsel-hover);
  border-color: var(--dsel-accent-border);
}
.dsel-btn:active:not(:disabled) {
  transform: scale(0.98);
}
.dsel-fold > summary:focus-visible,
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
  min-height: 27px;
  padding: 3px 9px;
  font-size: 12px;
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
.dsel-fold > summary {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 10px 13px;
  list-style: none;
  cursor: pointer;
  font-weight: 500;
}
.dsel-fold > summary:focus-visible { outline-offset: -3px; }
.dsel-fold > summary::after {
  content: "";
  width: 7px;
  height: 7px;
  flex: none;
  margin: 0 4px;
  border-right: 1.5px solid var(--dsel-muted);
  border-bottom: 1.5px solid var(--dsel-muted);
  transform: rotate(45deg);
}
.dsel-fold[open] > summary::after { transform: rotate(225deg); }
.dsel-fold[open] > summary, .dsel-fold > summary:hover { background: var(--dsel-surface-subtle); }
.dsel-editor { display: grid; gap: 12px; padding: 12px; background: var(--dsel-surface-subtle); border-radius: 9px; }
.dsel-inline { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.dsel-inline .dsel-field { flex: 1 1 140px; }
.dsel-grid { display: grid; gap: 10px; grid-template-columns: repeat(auto-fit, minmax(min(170px, 100%), 1fr)); }
.dsel-fold .dsel-field { display: grid; gap: 6px; min-width: 0; font-size: 12px; color: var(--dsel-muted); }
.dsel-fold .dsel-input, .dsel-fold .dsel-select { width: 100%; max-width: 100%; min-width: 0; }
.dsel-fold .dsel-select { flex: 1 1 135px; }
.dsel-fold > .dsel-row-col > .dsel-row { padding-inline: 0; }
.dsel-fold > .dsel-row-col > .dsel-row > .dsel-row-info { flex: 1 1 96px; }
.dsel-fold > .dsel-row-col > .dsel-row > .dsel-select { flex: 0 1 170px; }
.dsel-editor .dsel-row { padding: 4px 0 12px; }
.dsel-editor .dsel-row > .dsel-select { flex: 0 1 230px; }
.dsel-editor .dsel-effort-slider { flex-shrink: 0; }
.dsel-stats { grid-template-columns: repeat(3, minmax(0, 1fr)); }
.dsel-stat { display: grid; align-content: start; gap: 5px; padding: 10px; background: var(--dsel-surface-subtle); border-radius: 8px; }
.dsel-latency {
  display: grid;
  gap: 10px;
  padding: 12px 14px;
  border: 1px solid var(--dsel-border);
  border-radius: 10px;
  font-variant-numeric: tabular-nums;
}
.dsel-latency-line { display: flex; justify-content: space-between; align-items: baseline; gap: 4px 12px; flex-wrap: wrap; }
.dsel-latency-line strong { font-weight: 600; overflow-wrap: anywhere; }
.dsel-latency-stages { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; padding-top: 10px; border-top: 1px solid var(--dsel-border-soft); }
.dsel-latency-stages > div { display: grid; align-content: space-between; gap: 3px; }
.dsel-latency-stages strong { font-size: 13px; font-weight: 500; white-space: nowrap; }
.dsel-group {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.dsel-group-label {
  padding: 0 2px;
  font-size: 13px;
  font-weight: 600;
  color: var(--dsel-text);
}
.dsel-card {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--dsel-border);
  border-radius: 10px;
  background: var(--dsel-surface);
  overflow: hidden;
}
.dsel-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 10px 13px;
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
  padding: 10px 13px;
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
  display: inline-block;
  line-height: 19px;
  padding: 0 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 400;
  color: var(--dsel-muted);
  background: var(--dsel-surface-subtle);
  border: 1px solid var(--dsel-border-soft);
  max-width: min(100%, 185px);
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
.dsel-row-head .dsel-row-title { line-height: 1.5; gap: 6px; }
.dsel-ctrl-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
}
.dsel-select, .dsel-input, .dsel-textarea {
  height: 31px;
  min-width: 0;
  padding: 0 10px;
  border: 1px solid var(--dsel-border);
  border-radius: 8px;
  background: var(--dsel-input-bg);
  color: var(--dsel-text);
  font: inherit;
  font-size: 13px;
}
.dsel-select {
  width: 190px;
  max-width: 100%;
  white-space: nowrap;
  overflow-wrap: normal;
  text-overflow: ellipsis;
  line-height: 20px;
  cursor: pointer;
}
.dsel-model { width: 270px; max-width: 100%; }
.dsel-select { accent-color: var(--dsel-accent); }
@supports (appearance: base-select) {
  .dsel-select, .dsel-select::picker(select) { appearance: base-select; }
  /* Keep the selected text in a single line, with space reserved for the arrow. */
  .dsel-select {
    display: block;
    position: relative;
    align-content: center;
    padding-inline-end: 30px;
    overflow: hidden;
  }
  .dsel-select::picker-icon {
    position: absolute;
    inset-block: 0;
    inset-inline-end: 0;
    padding-inline: 16px 10px;
    align-content: center;
    background: linear-gradient(to right, transparent, var(--dsel-input-bg) 36%);
    font-size: 11px;
    color: var(--dsel-muted);
  }
  .dsel-select::picker(select) {
    margin-block: 4px;
    padding: 4px;
    border: 1px solid var(--dsel-border);
    border-radius: 10px;
    background: var(--dsel-surface);
    color: var(--dsel-text);
    font: inherit;
    box-shadow: 0 4px 14px #00000015;
  }
  .dsel-select option {
    padding: 5px 9px;
    border-radius: 6px;
    font: inherit;
    white-space: normal;
    overflow-wrap: anywhere;
  }
  .dsel-select option:is(:hover, :focus-visible) { background: var(--dsel-hover); color: var(--dsel-text); }
  .dsel-select option:checked { font-weight: 600; }
}
.dsel-input { flex: 1; }
.dsel-textarea {
  width: 100%;
  min-height: 108px;
  height: auto;
  padding: 10px 12px;
  line-height: 1.7;
  resize: vertical;
}
.dsel-action-detail > .dsel-textarea { min-height: 146px; }
.dsel-select:focus, .dsel-input:focus, .dsel-textarea:focus { border-color: var(--dsel-accent); }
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
  flex: 1 1 170px;
}
.dsel-btn-danger {
  border-color: var(--dsel-accent-border);
  color: var(--dsel-danger);
}
.dsel-btn-danger:hover:not(:disabled) {
  background: var(--dsel-btn-primary-bg);
  color: var(--dsel-btn-primary-fg);
  border-color: var(--dsel-accent);
}
.dsel-tpl-editor {
  display: flex;
  flex-wrap: wrap;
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
  font-size: 12px;
  line-height: 17px;
  color: var(--dsel-muted);
}
.dsel-effort-slider {
  width: 230px;
  min-width: 0;
  max-width: 100%;
  user-select: none;
}
.dsel-effort-header {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  padding-top: 4px;
  height: 44px;
}
.dsel-effort-tier {
  max-width: calc(100% - 52px);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--dsel-slider-label);
  font: 700 14px/20px "Segoe UI", "Microsoft YaHei UI", sans-serif;
}
.dsel-effort-tier-muted { color: var(--dsel-muted); }
.dsel-effort-picker {
  position: relative;
  display: flex;
  align-items: center;
  max-width: 100%;
  height: 21px;
  padding: 0 10px;
  color: var(--dsel-slider-model);
  font: 12px/20px "Segoe UI", "Microsoft YaHei UI", sans-serif;
  border-radius: 6px;
}
.dsel-effort-picker:hover, .dsel-effort-picker:focus-within {
  background: var(--dsel-hover);
  color: var(--dsel-text);
}
.dsel-effort-picker:has(:focus-visible) { outline: 2px solid var(--dsel-accent); }
.dsel-effort-picker > span { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.dsel-effort-picker::after {
  content: "";
  position: absolute;
  right: 0;
  pointer-events: none;
  width: 4px;
  height: 4px;
  opacity: .65;
  border-top: 1px solid;
  border-right: 1px solid;
  transform: rotate(45deg);
}
/* Keep the real model select in the tab order and use the centered caption for its face. */
.dsel-effort-picker .dsel-select {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  opacity: 0;
}
.dsel-effort-empty { display: grid; gap: 5px; font-size: 12px; color: var(--dsel-muted); }
.dsel-effort-track-wrap {
  position: relative;
  width: 100%;
  height: 30px;
  margin-top: 8px;
  cursor: pointer;
  touch-action: none;
  border-radius: 999px;
  outline: none;
}
.dsel-effort-track-wrap:focus-visible { outline: 2px solid var(--dsel-slider-label); outline-offset: 1px; }
.dsel-effort-track-locked { cursor: not-allowed; }
.dsel-effort-track {
  position: absolute;
  inset: 3px 0;
  overflow: hidden;
  border-radius: 999px;
  background: var(--dsel-slider-track);
  box-shadow: inset 0 0 0 1px #00000008;
}
.dsel-effort-fill {
  position: absolute;
  inset: 0 auto 0 0;
  background: var(--dsel-slider-fill);
  transition: width .18s cubic-bezier(.2,.85,.35,1);
}
.dsel-effort-fill-locked { background: var(--dsel-slider-dot-empty); }
.dsel-effort-dot {
  position: absolute;
  top: 50%;
  width: 4px;
  height: 4px;
  border-radius: 50%;
  transform: translate(-50%, -50%);
  transition: transform .12s ease;
}
.dsel-effort-dot-filled { background: var(--dsel-slider-dot-filled); }
.dsel-effort-dot-empty { background: var(--dsel-slider-dot-empty); }
.dsel-effort-dot-hover { transform: translate(-50%, -50%) scale(1.25); }
.dsel-effort-thumb {
  position: absolute;
  top: 50%;
  width: 26px;
  height: 26px;
  transform: translate(-50%, -50%);
  border-radius: 50%;
  background: #fff;
  pointer-events: none;
  box-shadow: 0 0 0 1px #0000000f, 0 1px 3px #00000021;
  transition: left .18s cubic-bezier(.2,.85,.35,1), transform .12s ease;
}
.dsel-effort-dragging .dsel-effort-fill { transition: none; }
.dsel-effort-dragging .dsel-effort-thumb {
  transform: translate(-50%, -50%) scale(1.075);
  transition: transform .12s ease;
}
.dsel-switch {
  position: relative;
  flex: none;
  width: 32px;
  height: 18px;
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
  width: 14px;
  height: 14px;
  border-radius: 50%;
  background: #fff;
  transition: transform 0.16s ease, background 0.16s ease;
}
.dsel-switch[data-checked="true"] .dsel-switch-thumb {
  transform: translateX(14px);
  background: var(--dsel-thumb-on);
}
.dsel-heading:has(.dsel-feedback) {
  position: sticky;
  top: 0;
  z-index: 3;
  background: var(--dsel-surface);
}
.dsel-heading-body { flex: 1; min-width: 0; }
.dsel-feedback, .dsel-notice {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  line-height: 20px;
}
.dsel-feedback[role="status"] { color: var(--dsel-success); }
.dsel-feedback[role="alert"] { font-weight: 500; }
.dsel-notice {
  justify-content: space-between;
  padding: 9px 12px;
  border: 1px solid var(--dsel-accent-border);
  border-radius: 8px;
  background: var(--dsel-surface-subtle);
}
.dsel-notice-close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 22px;
  margin-block: -1px;
  border: none;
  border-radius: 4px;
  padding: 0;
  background: transparent;
  color: inherit;
  font: inherit;
  font-size: 13px;
  line-height: 1;
  cursor: pointer;
  opacity: 0.7;
  flex: none;
}
.dsel-notice-close:hover {
  opacity: 1;
  background: var(--dsel-hover);
}
.dsel-privacy-note {
  padding: 9px 12px;
  border-radius: 10px;
  background: var(--dsel-accent-soft);
  border: 1px solid var(--dsel-accent-soft);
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
  .dsel-effort-tier,
  .dsel-action-detail,
  .dsel-tpl-editor,
  .dsel-row-col {
    transition: none !important;
    animation: none !important;
  }
}
@container dsel (max-width: 510px) {
  .dsel-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .dsel-banner { align-items: flex-start; }
  .dsel-row { gap: 9px; flex-wrap: wrap; }
  .dsel-row > .dsel-select, .dsel-row > .dsel-effort-slider,
  .dsel-field-line > .dsel-select, .dsel-field-line > .dsel-effort-slider { width: 100%; }
  .dsel-editor .dsel-row > .dsel-select, .dsel-editor .dsel-row-info,
  .dsel-row > .dsel-input { flex-basis: 100%; }
  .dsel-row-head { align-items: flex-start; }
  .dsel-row-head .dsel-pill { max-width: 100%; }
  .dsel-row-head .dsel-row-title { flex-direction: column; align-items: flex-start; }
  .dsel-row-head .dsel-ctrl-row { margin-left: auto; }
  .dsel-tpl-controls .dsel-tpl-select { flex-basis: 100%; }
  .dsel-tpl-editor .dsel-input { flex-basis: 65%; }
  .dsel-ctrl-row { flex-wrap: wrap; max-width: 100%; }
  .dsel-actions { width: 100%; }
  .dsel-actions .dsel-btn { flex: 1 1 auto; padding-inline: 8px; }
  .dsel-symbol { display: none; }
}
@container dsel (max-width: 360px) {
  .dsel-row, .dsel-row-col, .dsel-banner { padding: 12px; }
  .dsel-action-detail { padding: 10px; }
  .dsel-actions { gap: 5px; }
  .dsel-btn { font-size: 12px; }
  .dsel-inline > strong { min-width: 100%; }
}
@container dsel (max-width: 305px) {
  .dsel-fold > .dsel-row-col > .dsel-row > .dsel-select { flex-basis: 100%; }
  .dsel-stats, .dsel-latency-stages { grid-template-columns: 1fr; }
  .dsel-latency-stages > div { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px; }
}
@media (forced-colors: active) {
  .dsel-switch { border: 1px solid ButtonText; }
  .dsel-switch-thumb, .dsel-effort-thumb { background: ButtonText; }
  .dsel-effort-track { outline: 1px solid ButtonText; }
  .dsel-effort-fill { background: Highlight; }
  .dsel-effort-dot { background: CanvasText; }
  .dsel-effort-dot-filled { background: HighlightText; }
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

    const placeholderEfforts = new Set(["auto", "automatic", "自动", "default", "默认", "model default", "跟随模型默认"]);
    function isDefaultEffortEntry(entry) {
      const id = String(typeof entry === "string" ? entry : entry?.id || "").trim().toLowerCase();
      const name = String(entry?.name || "").trim().toLowerCase();
      return !id || placeholderEfforts.has(id) || placeholderEfforts.has(name);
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
        if (id === "max") return "Max";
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
      // Full sine period per notch keeps movement continuous across the midpoint.
      const pulledPos = pos - 0.06 * Math.sin(pos * 2 * Math.PI);
      return Math.max(0, Math.min(1, pulledPos / (count - 1)));
    }

    function ReasoningEffortSlider({ efforts, value, modelLabel, modelPicker, disabled, zh, onChange }) {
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
        return h("div", { className: "dsel-effort-slider dsel-effort-empty" }, modelPicker,
          modelLabel ? (zh ? "不支持调节 · 当前模型直接输出" : "Not adjustable · Direct output") : null);
      }

      const isSingleLocked = count === 1;
      const isLocked = isSingleLocked || Boolean(disabled);
      const concreteId = resolveConcreteEffort(value, cleanEfforts);
      const committedIdx = Math.max(0, cleanEfforts.findIndex((e) => e.id === concreteId));
      const activeIdx = !isLocked && isDragging && dragIdx !== null ? dragIdx : committedIdx;
      const activeEffort = cleanEfforts[activeIdx] || cleanEfforts[0];
      const visualFrac = isSingleLocked
        ? (["off", "none", "disabled"].includes(activeEffort.id.toLowerCase()) ? 0 : 1)
        : !isLocked && isDragging && dragFrac !== null
        ? dragFrac
        : activeIdx / (count - 1);
      const showLeftFill = visualFrac > 0;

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
        if (isLocked || e.button !== 0 || e.isPrimary === false) return;
        e.preventDefault();
        if (trackRef.current && typeof trackRef.current.focus === "function") {
          trackRef.current.focus({ preventScroll: true });
        }
        if (cleanupDragRef.current) {
          cleanupDragRef.current();
          cleanupDragRef.current = null;
        }
        const downX = e.clientX;
        const pointerId = e.pointerId;
        const initialIdx = calcIdxFromClientX(downX);
        let hasDragged = false;
        draggingRef.current = false;
        dragIdxRef.current = initialIdx;

        const onMove = (ev) => {
          if (ev.pointerId !== pointerId) return;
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
        const endDrag = (ev, commit) => {
          if (ev && ev.pointerId !== pointerId) return;
          cleanupDragRef.current?.();
          cleanupDragRef.current = null;
          const finalIdx = hasDragged ? dragIdxRef.current : initialIdx;
          draggingRef.current = false;
          dragIdxRef.current = null;
          setIsDragging(false);
          setDragIdx(null);
          setDragFrac(null);
          setHoverIdx(null);
          if (commit && finalIdx !== null && finalIdx !== committedIdx && cleanEfforts[finalIdx] && onChange) {
            onChange(cleanEfforts[finalIdx].id);
          }
        };
        const finishDrag = (ev) => endDrag(ev, true);
        const cancelDrag = (ev) => endDrag(ev, false);
        const loseFocus = () => endDrag(null, false);
        cleanupDragRef.current = () => {
          window.removeEventListener("pointermove", onMove);
          window.removeEventListener("pointerup", finishDrag);
          window.removeEventListener("pointercancel", cancelDrag);
          window.removeEventListener("blur", loseFocus);
        };
        window.addEventListener("pointermove", onMove);
        window.addEventListener("pointerup", finishDrag);
        window.addEventListener("pointercancel", cancelDrag);
        window.addEventListener("blur", loseFocus);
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
        setHoverIdx(null);
        if (nextIdx !== committedIdx && cleanEfforts[nextIdx] && onChange) {
          onChange(cleanEfforts[nextIdx].id);
        }
      };

      const activeLabel = formatEffortShortLabel(activeEffort, zh);
      const stopLeft = fraction => `calc(13px + (100% - 26px) * ${fraction})`;
      const thumbLeft = stopLeft(visualFrac);
      const preview = !isLocked && !isDragging && hoverIdx !== null && hoverIdx !== activeIdx
        ? cleanEfforts[hoverIdx] : null;

      return h(
        "div",
        {
          className: `dsel-effort-slider${!isLocked && isDragging ? " dsel-effort-dragging" : ""}`
        },
        h(
          "div",
          { className: "dsel-effort-header" },
          h("span", { className: `dsel-effort-tier${isSingleLocked ? " dsel-effort-tier-muted" : ""}` },
            isSingleLocked ? (zh ? `固定 · ${activeLabel}` : `Fixed · ${activeLabel}`) : activeLabel,
            preview ? h("span", { "aria-hidden": true }, " → " + formatEffortShortLabel(preview, zh)) : null),
          h("div", { className: "dsel-effort-picker" },
            h("span", { "aria-hidden": true }, modelLabel), modelPicker)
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
          h(
            "div",
            { className: "dsel-effort-track" },
            showLeftFill
              ? h("div", {
                  className: `dsel-effort-fill${isLocked ? " dsel-effort-fill-locked" : ""}`,
                  style: { width: isSingleLocked ? "100%" : thumbLeft }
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
                      left: stopLeft(dotFrac),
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

    function ToggleSwitch({ checked, disabled, onChange, label }) {
      return h(
        "button",
        {
          type: "button",
          role: "switch",
          "aria-label": label,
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

    function ModelSelectBox({ catalog, provider, model, emptyLabel, onChange, disabled, zh, effort }) {
      const value = encodeRouteKey(provider, model);
      const groups = (catalog && catalog.groups) || [];
      const hasCurrent = !value || Boolean(findCatalogModel(catalog, provider, model));
      const labels = new Map();
      for (const group of groups) {
        for (const item of group.models || []) {
          const key = item.name || item.id;
          labels.set(key, (labels.get(key) || 0) + 1);
        }
      }

      const picker = h(
        "select",
        {
          className: "dsel-select dsel-model",
          "aria-label": zh ? "选择模型" : "Choose model",
          "aria-description": value ? `${provider} / ${model}` : undefined,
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
              const duplicate = m.name && m.name !== m.id && labels.get(m.name) > 1;
              const baseLabel = duplicate ? `${m.name} (${m.id})` : (m.name || m.id);
              const hint = canOff
                ? ""
                : effs.length === 1 && ["high", "xhigh", "max"].includes(effs[0].id.toLowerCase())
                ? zh
                  ? " · 仅高思考"
                  : " · Only High"
                : "";
              return h(
                "option",
                { key: `${group.id}:${m.id}`, value: encodeRouteKey(group.id, m.id), "aria-description": baseLabel.includes(m.id) ? undefined : m.id },
                baseLabel + hint
              );
            })
          )
        )
      );
      return effort ? h(ReasoningEffortSlider, { ...effort, key: value || effort.modelLabel, disabled, zh, modelPicker: picker }) : picker;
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

    function ActionIcon({ id }) {
      const paths = {
        translate: "M2 5h10M7 2v3m3 0c0 4-4 8-8 9m2-6q2 4 5 5m1 4 4-9 4 9m-6-3h4",
        explain: "M7 14l-1-2a6 6 0 1 1 8 0l-1 2H7Zm1 3h4M7 8q0-2 2-3",
        optimize: "M8 3Q9 9 15 10Q9 11 8 17Q7 11 1 10Q7 9 8 3ZM16 2v4m-2-2h4m-2 11v2m-1-1h2"
      };
      return h("span", { className: "dsel-symbol", "aria-hidden": true },
        h("svg", { width: 18, height: 18, viewBox: "0 0 20 20", fill: "none", stroke: "currentColor",
          strokeWidth: 1.6, strokeLinecap: "round", strokeLinejoin: "round" }, h("path", { d: paths[id] })));
    }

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

    const speedNames = (t) => ({
      inherit: t("沿用当前设置", "Use configured effort"), fast: t("极速", "Fast"),
      model: t("模型默认", "Model default"), balanced: t("均衡", "Balanced"), deep: t("深入", "Deep")
    });

    // Editing advanced preferences is explicit. Drafts survive a rejected write.
    function WorkflowPreferences({ settings: s, catalog, defaults, runtime, zh, updateSetting, refresh, flash, actionsOnly }) {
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
      const speed = speedNames(t);
      const select = (value, choices, change, label) => h("select", {
        value, className: "dsel-select", "aria-label": label, onChange: e => change(e.target.value)
      }, Object.entries(choices).map(([v, text]) => h("option", { key: v, value: v }, text)));
      const button = (text, onClick, emphasis = false, disabled = false, label) => h("button", {
        type: "button", "aria-label": label,
        className: "dsel-btn dsel-btn-sm" + (emphasis === "danger" ? " dsel-btn-danger" : emphasis ? " dsel-btn-primary" : ""),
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
        ? inline(button(t("确认移除", "Confirm"), () => save(patch, () => setRemoval("")), "danger"),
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
      const timing = stats.timing;
      const lastAction = timing?.action === "custom" ? t("自定义功能", "Custom action") : timing?.action && name(timing.action);
      const ms = value => Number.isFinite(value) ? value + " ms" : "—";
      const offButThinking = timing?.sawReasoning && /^(off|none|disabled)$/i.test(timing.effort);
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
      if (actionsOnly) return h("div", { className: "dsel-group" },
        h("div", { className: "dsel-group-label" }, t("优化与自定义", "Prompt editing & customization")),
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
                custom ? h(ToggleSwitch, { label: name(id), checked: enabled, onChange: value => updateSetting({
                  customActions: actions.map(a => a.id === id ? { ...a, enabled: value } : a) }) }) : null,
                custom ? button(t("编辑", "Edit"), () => setAction({ ...custom })) : null,
                custom ? confirmRemove(id, { customActions: actions.filter(a => a.id !== id) }) : null,
                button("↑", () => move(i, -1), false, i === 0, t("上移", "Move up ") + name(id)),
                button("↓", () => move(i, 1), false, i + 1 === s.order.length, t("下移", "Move down ") + name(id)));
            }),
            !action ? inline(button(t("＋ 新建 AI 功能", "+ Add AI action"), () =>
              setAction({ id: generateCustomTemplateId(), label: "", icon: "", prompt: "",
                provider: "", model: "", enabled: true, speed: "inherit", reasoningEffort: "" }), false, actions.length >= 12))
              : h("div", { className: "dsel-editor" },
                inline(field(t("名称", "Name"), action.label, label => setAction({ ...action, label }), 24),
                  field(t("图标字符", "Glyph"), action.icon, icon => setAction({ ...action, icon }), 4, "✦")),
                h("textarea", { className: "dsel-textarea", "aria-label": t("功能提示词", "Action prompt"), value: action.prompt, rows: 5, maxLength: 4000,
                  placeholder: t("说明如何处理选区，例如提炼为三条要点，保留全部数字。", "Describe how to process the selected text."),
                  onChange: e => setAction({ ...action, prompt: e.target.value }) }),
                help(t("选区单独作为用户消息发送。可用变量包括", "Selection is sent separately as user data. Variables include") +
                  " {{TEXT}}  {{TEXT_TYPE}}  {{SOURCE_LANG}}  {{TARGET_LANG}}  {{CONTEXT}}  {{GLOSSARY}}  {{APP_NAME}}"),
                h(SettingRow, {
                  title: t("单独指定模型", "Override model"),
                  desc: action.speed !== "inherit"
                    ? t("选择「沿用当前设置」可手动调节档位。", "Select “Use configured effort” to set the level manually.")
                    : t("选择「跟随插件模型」沿用默认档位。", "Follow the plugin default to use its model and effort."),
                  control: h(ModelSelectBox, {
                    catalog, provider: action.provider, model: action.model, zh,
                    emptyLabel: t("跟随插件模型", "Follow default"),
                    effort: action.provider && action.model && action.speed === "inherit" ? {
                      efforts: customEfforts,
                      value: resolveConcreteEffort(action.reasoningEffort, customEfforts),
                      modelLabel: findCatalogModel(catalog, action.provider, action.model)?.model.name || action.model,
                      onChange: reasoningEffort => setAction({ ...action, reasoningEffort })
                    } : null,
                    onChange: ({ provider, model }) => setAction({ ...action, provider, model,
                      reasoningEffort: pickFastestEffort(getModelEfforts(catalog, provider, model)) })
                  })
                }),
                h(SettingRow, { title: t("响应策略", "Response policy"),
                  control: select(action.speed, speed, v => setAction({ ...action, speed: v }), t("响应策略", "Response policy")) }),
                inline(button(t("保存功能", "Save action"), saveAction, true), button(t("取消", "Cancel"), () => setAction(null))))),
          fold(t("按功能选择响应策略", "Response policy by action"),
            help(t("极速优先关闭思考，无法关闭时选最快档。浮条上的临时选择优先。", "Fast selects Off or the fastest available level. A one-time toolbar choice takes priority.")),
            defaults.actions.map(a => h(SettingRow, { key: a.id, title: name(a.id),
              control: select(s.speeds[a.id], speed, v => updateSetting({ speeds: { ...s.speeds, [a.id]: v } }), name(a.id)) })))));
      return h("div", { className: "dsel-group" },
        h("div", { className: "dsel-group-label" }, t("规则与工具", "Rules & tools")),
        h("div", { className: "dsel-card" },
          fold(t("全局快捷键", "Global shortcuts") + "  ·  " + (s.hotkeysEnabled ? t("已开启", "On") : t("已关闭", "Off")),
            h(SettingRow, { title: t("注册系统快捷键", "Register system shortcuts"),
              desc: t("默认关闭。关闭后不占用任何全局组合键。", "Off by default. Disabled shortcuts reserve no system keys."),
              control: h(ToggleSwitch, { label: t("注册系统快捷键", "Register system shortcuts"), checked: s.hotkeysEnabled, onChange: hotkeysEnabled => updateSetting({ hotkeysEnabled }) }) }),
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
                control: h(ToggleSwitch, { label: t("禁用剪贴板回退", "Disable copy fallback"), checked: rule.noCopy, onChange: noCopy => setRule({ ...rule, noCopy }) }) }),
              h(SettingRow, { title: t("禁用替换和读取附近文本", "Disable replace and nearby text"),
                control: h(ToggleSwitch, { label: t("禁用替换和读取附近文本", "Disable replace and nearby text"), checked: rule.noReplace, onChange: noReplace => setRule({ ...rule, noReplace }) }) }),
              inline(button(t("保存规则", "Save rule"), saveRule, true), button(t("取消", "Cancel"), () => setRule(null))))
              : inline(button(t("＋ 添加应用", "+ Add app"), () => setRule({ exe: "", action: "translate", template: "", trigger: "inherit", noCopy: false, noReplace: false }), false, s.appRules.length >= 64))),
          fold(t("本地术语库", "Local glossary"),
            help(t("每行一个 原词=译词。仅将选区命中的术语用于翻译，其他功能按 {{GLOSSARY}} 引用。", "One term=translation per line. Only matches are sent for translation or when {{GLOSSARY}} is specified.")),
            h("textarea", { className: "dsel-textarea", "aria-label": t("本地术语库", "Glossary"), value: terms ?? s.glossary, rows: 5, maxLength: 16000,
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
            stats.rateLimits ? help(t("本次运行收到 " + stats.rateLimits + " 次服务限流（429）。",
              "Rate limit responses (429) this session · " + stats.rateLimits)) : null,
            timing ? h("div", { className: "dsel-latency" },
              h("div", { className: "dsel-latency-line" },
                h("strong", null, (lastAction ? lastAction + "  ·  " : "") + t("点击到首字显示", "Click to first text")),
                h("strong", null, ms(timing.renderedMs))),
              h("div", { className: "dsel-latency-line" },
                help(t("DSH 收到首字", "First text in DSH") + "  ·  " + ms(stats.firstTextMs)),
                timing.effort ? help(t("请求档位", "Requested effort") + "  ·  " + formatEffortShortLabel({ id: timing.effort }, zh)) : null),
              h("div", { className: "dsel-latency-stages" }, [
                [t("请求准备", "Preparation"), timing.prepareMs],
                [t("等待响应", "First response"), timing.responseMs],
                [t("思考至正文", "Reasoning to text"), timing.sawReasoning ? timing.reasoningMs : null]
              ].map(([label, value]) => h("div", { key: label }, help(label), h("strong", null, ms(value))))),
              offButThinking ? help(t("已请求关闭思考，服务仍返回了思考内容。请检查 DSH 中该模型的兼容设置。",
                "Reasoning was returned despite requesting Off. Check model compatibility in DSH.")) : null) : null,
            h("div", { className: "dsel-grid dsel-stats" }, [
              [t("插件 / 助手", "Plugin / helper"), runtime.pluginVersion + " / " + (runtime.helperVersion || "—")],
              [t("助手进程 ID", "Helper PID"), runtime.helperPid || "—"],
              [t("最近一次选区读取", "Last selection read"), selectionRoutes[runtime.selectionRoute] || "—"],
              ...(!timing ? [[t("最近首字", "Last first text"), stats.completed || stats.firstTextMs ? ms(stats.firstTextMs) : "—"]] : []),
              [t("完成 / 请求", "Completed / requests"), (stats.completed || 0) + " / " + (stats.requests || 0)],
              [t("命中 / 预热", "Hits / warmups"), (stats.hits || 0) + " / " + (stats.warmed || 0)],
              [t("异常结束", "Failures"), stats.failures || 0]
            ].map(([label, value]) => h("div", { className: "dsel-stat", key: label }, help(label), h("strong", null, value)))),
            runtime.helperReady && runtime.pluginVersion !== runtime.helperVersion ?
              help(t("助手与插件版本不一致。请先重启监听，若仍不一致，请在方便时重启 DSH 服务。", "Restart the helper. If the versions still differ, restart the DSH service when convenient.")) : null,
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
      const [page, setPage] = useState(0);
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
              className: "dsel-notice"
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
        : isReady
        ? "dsel-dot-on"
        : "dsel-dot-off";

      let statusTitle = zh ? "划词助手未运行" : "Selection helper offline";
      if (!isWin) statusTitle = zh ? "当前平台暂不支持原生划词" : "Windows Only";
      else if (runtime.helperBuilding) statusTitle = zh ? "正在编译原生划词助手..." : "Building native helper...";
      else if (hasErr) statusTitle = zh ? "划词助手异常" : "Helper Error";
      else if (isReady) statusTitle = zh ? "全局划词运行中" : "Global Selection Active";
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
      // Keep each page mounted so switching tabs cannot discard an unsaved draft.
      const tabs = zh ? ["基础设置", "AI 功能", "规则与排除"] : ["General", "AI actions", "Rules & exclusions"];
      const refreshRuntime = async () => {
        const seq = refreshSeqRef.current;
        try {
          const data = await apiRequest("/runtime", "GET");
          if (mountedRef.current && seq === refreshSeqRef.current) setRuntime(data.runtime);
        } catch {
          // An older running host may not have a standalone runtime endpoint.
          if (mountedRef.current && seq === refreshSeqRef.current) await refresh();
        }
      };
      const prefs = { settings, catalog, defaults, runtime, zh, updateSetting, refresh: refreshRuntime, flash };
      const panel = (index, ...children) => h("section", {
        role: "tabpanel", className: "dsel-page", hidden: index !== page,
        id: "dsel-panel-" + index, "aria-labelledby": "dsel-tab-" + index
      }, ...children);
      const enabledActionCount = actionDefs.filter(
        (d) => settings.actions[d.id] && settings.actions[d.id].enabled
      ).length;
      const policyLabels = speedNames((cn, en) => zh ? cn : en);

      return h(
        "div",
        { className: "dsel-wrap" },
        h("header", { className: "dsel-heading" },
          h("span", { className: "dsel-logo", "aria-hidden": true }, h(NavIcon, { size: 20 })),
          h("div", { className: "dsel-heading-body" },
            h("h2", null, zh ? "划词工具" : "Selection Tool"),
            feedback
              ? h("div", { className: "dsel-feedback", role: feedback.isError ? "alert" : "status" },
                  !feedback.isError ? h("span", { "aria-hidden": true }, "✓") : null,
                  h("span", null, feedback.text),
                  h("button", {
                    type: "button", className: "dsel-notice-close",
                    "aria-label": zh ? "关闭提示" : "Dismiss notification", onClick: dismissFeedback
                  }, "×"))
              : h("p", { className: "dsel-subtitle" }, zh ? "选中文字后，点击浮条右侧箭头可切换模型。"
                  : "Select text, then use the toolbar arrow to change models."))),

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
                  : !isWin
                  ? zh ? "仅支持 Windows 桌面环境" : "Requires a Windows desktop"
                  : isReady
                  ? [h("span", { key: "managed", className: "dsel-managed" }, zh ? "随 DSH 插件启停" : "Managed by DSH"),
                     h("span", { key: "preview", className: "dsel-preview-info" }, zh ? "预览会调用模型" : "Uses the model")]
                  : isRunning || runtime.helperBuilding
                  ? zh ? "正在准备监听选区" : "Preparing to listen for selections"
                  : zh ? "可点击「重启监听」重试" : "Use Restart to try again"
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
                      "aria-description": zh ? "使用当前模型处理示例文本" : "Run a sample through the selected model",
                      className: "dsel-btn dsel-btn-primary dsel-preview",
                      disabled: busy,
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
                      disabled: busy,
                      onClick: () => restartHelper(false)
                    },
                    zh ? "重启监听" : "Restart"
                  )
                ]
              : null
          )
        ),

        h("div", { className: "dsel-tabs", role: "tablist", "aria-label": zh ? "划词设置" : "Selection settings" },
          tabs.map((text, i) => h("button", {
            type: "button", role: "tab", key: i, className: "dsel-tab", id: "dsel-tab-" + i,
            "aria-controls": "dsel-panel-" + i, "aria-selected": String(i === page), tabIndex: i === page ? 0 : -1,
            onClick: () => setPage(i),
            onKeyDown: e => {
              const next = { ArrowRight: (i + 1) % tabs.length, ArrowLeft: (i + tabs.length - 1) % tabs.length,
                Home: 0, End: tabs.length - 1 }[e.key];
              if (!Number.isInteger(next)) return;
              e.preventDefault();
              setPage(next);
              e.currentTarget.parentElement.children[next].focus();
            }
          }, text))),
        // General settings
        panel(0,
        h(
          "div",
          { className: "dsel-group" },
          h("div", { className: "dsel-group-label" }, zh ? "划词与阅读" : "Selection & reading"),
          h(
            "div",
            { className: "dsel-card" },
            h(SettingRow, {
              title: zh ? "划词触发方式" : "Trigger Mode",
              desc: zh
                ? "拖选或双击选词，可搭配 Ctrl 或 Alt。"
                : "Choose whether the toolbar pops up automatically or only while holding a modifier key.",
              control: h(
                "select",
                {
                  className: "dsel-select",
                  "aria-label": zh ? "划词触发方式" : "Trigger mode", value: settings.triggerMode,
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
                "aria-label": zh ? "最大划词字数" : "Selection limit", value: String(settings.maxChars),
                onChange: (e) => updateSetting({ maxChars: Number(e.target.value) })
              }, [...new Set([2000, 4000, 8000, 16000, settings.maxChars])].sort((a, b) => a - b)
                .map((n) => h("option", { key: n, value: String(n) }, String(n))))
            }),
            h(SettingRow, {
              title: zh ? "结果字号" : "Result Window Font Size",
              desc: zh ? "调整结果浮窗内的正文阅读字号。" : "Adjust body text size inside the popup window.",
              control: h(
                "select",
                {
                  className: "dsel-select",
                  "aria-label": zh ? "结果字号" : "Result font size", value: String(settings.fontSize),
                  onChange: (e) => updateSetting({ fontSize: Number(e.target.value) })
                },
                h("option", { value: "12" }, zh ? "紧凑 (12px)" : "Compact (12px)"),
                h("option", { value: "13" }, zh ? "标准 (13px)" : "Standard (13px)"),
                h("option", { value: "14" }, zh ? "舒适 (14px)" : "Comfortable (14px)"),
                h("option", { value: "15" }, zh ? "较大 (15px)" : "Large (15px)")
              )
            }),
            h(SettingRow, {
              title: zh ? "使用剪贴板兼容取词" : "Allow Clipboard Fallback",
              desc: zh
                ? "辅助功能取词失败时发送 Ctrl+C，随后尝试还原剪贴板。含图片或文件时跳过。"
                : "Read via UI Automation first. Fallback uses Ctrl+C in the source app and restores supported text formats. Images, files and unsupported formats skip fallback.",
              control: h(ToggleSwitch, {
                label: zh ? "使用剪贴板兼容取词" : "Allow clipboard fallback",
                checked: settings.clipboardFallback,
                onChange: (v) => updateSetting({ clipboardFallback: v })
              })
            }),
            h(SettingRow, {
              title: zh ? "精简回答" : "Fast Response Mode",
              desc: zh
                ? "提前准备模型，关闭思考时适当限制输出长度。各功能的响应策略可在 AI 功能中设置。"
                : "Prepare the model in advance and limit output when reasoning is off. Set a response policy for each action in AI actions.",
              control: h(ToggleSwitch, {
                label: zh ? "精简回答" : "Fast response",
                checked: settings.fastMode !== false,
                onChange: (v) => updateSetting({ fastMode: v })
              })
            })
          )
        ),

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
              title: zh ? "默认模型与思考强度" : "Model & reasoning effort",
              desc: globalEfforts.length > 0
                ? globalEfforts.length === 1
                  ? zh ? "该模型仅支持一个固定档位。" : "This model has one fixed level."
                  : zh ? "点击名称切换模型，拖动或用方向键调节强度。" : "Click the model name to switch. Drag or use arrow keys to adjust effort."
                : zh ? "可跟随 DSH 默认设置，或单独选择模型。" : "Choose a model or follow the DSH default.",
              control: h(ModelSelectBox, {
                catalog,
                provider: settings.provider,
                model: settings.model,
                emptyLabel: followDshLabel,
                zh,
                effort: effectiveGlobalModel ? {
                  efforts: globalEfforts,
                  value: effectiveGlobalEffort,
                  modelLabel: globalModelLabel,
                  onChange: (reasoningEffort) => updateSetting({ reasoningEffort })
                } : null,
                onChange: ({ provider, model }) => {
                  const effP = provider || (defaultSel && defaultSel.provider) || "";
                  const effM = model || (defaultSel && defaultSel.model) || "";
                  const nextEff = pickFastestEffort(getModelEfforts(catalog, effP, effM));
                  updateSetting({ provider, model, reasoningEffort: nextEff });
                }
              })
            }),
            h(SettingRow, {
              title: zh ? "翻译目标语言" : "Translation Target",
              desc: settings.translateTarget === "auto"
                ? zh ? "中文译为英文，其他语言译为简体中文。" : "Chinese to English, all other languages to Simplified Chinese."
                : zh ? "始终翻译为所选语言。" : "Always translate into the selected language.",
              control: h(
                "select",
                {
                  className: "dsel-select",
                  "aria-label": zh ? "翻译目标语言" : "Translation target", value: settings.translateTarget,
                  onChange: (e) => updateSetting({ translateTarget: e.target.value })
                },
                ((defaults && defaults.translateTargets) || []).map((t) =>
                  h("option", { key: t.id, value: t.id }, zh ? t.labelZh : t.labelEn)
                )
              )
            })
          )
        ),

        ),
        // Actions and prompt configuration
        panel(1,
        h(
          "div",
          { className: "dsel-group" },
          h("div", { className: "dsel-group-label" }, zh ? "浮条功能" : "Toolbar actions"),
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
              const policy = settings.speeds?.[def.id] || "inherit";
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
                  h(ActionIcon, { id: def.id }),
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
                        "aria-expanded": String(isOpen),
                        "aria-label": zh ? `${isOpen ? "收起" : "自定义"}${def.labelZh}` : `${isOpen ? "Collapse" : "Configure"} ${def.labelEn}`,
                        onClick: () => {
                          setTplEditor(null);
                          setTplDeleteConfirm(null);
                          setExpandedAction(isOpen ? null : def.id);
                        }
                      },
                      isOpen ? (zh ? "收起" : "Hide") : (zh ? "自定义" : "Configure")
                    ),
                    h(ToggleSwitch, {
                      label: zh ? def.labelZh : def.labelEn,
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
                          emptyLabel: zh ? "使用全局默认模型" : "Use global default model",
                          zh,
                          effort: cfg.provider && cfg.model && policy === "inherit" ? {
                            efforts: overrideEfforts,
                            value: effectiveOverrideEffort,
                            modelLabel: overrideModelLabel,
                            onChange: (reasoningEffort) =>
                              updateSetting({ actions: { [def.id]: { reasoningEffort } } })
                          } : null,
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
                      policy !== "inherit" ? h("div", { className: "dsel-row-desc" },
                        zh ? "当前为「" + policyLabels[policy] + "」。如需手动选档，在下方将响应策略改为「沿用当前设置」。"
                          : "Response policy is " + policyLabels[policy] + ". Choose Use configured effort below for manual levels.") : null,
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
                            matchedTemplate && !canDeleteActive
                              ? h("div", { className: "dsel-tpl-desc" }, zh ? "至少保留一个模板" : "Keep at least one template")
                              : null,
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
                                    "aria-label": zh ? "模板名称" : "Template name", value: tplEditor.name,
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
                        "aria-label": zh ? `${def.labelZh}系统提示词` : `${def.labelEn} system prompt`,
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

        h(WorkflowPreferences, { ...prefs, key: "actions", actionsOnly: true })),
        panel(2,
        h(WorkflowPreferences, { ...prefs, key: "rules" }),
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
                h("div", { className: "dsel-row-title" }, zh ? "排除的进程名" : "Excluded Process Names"),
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
                  "aria-label": zh ? "排除的进程名" : "Excluded apps", value: excludedDraft,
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

        ),

        // Ephemeral Privacy Notice
        h(
          "div",
          { className: "dsel-privacy-note" },
          zh
            ? "选区及主动补充的语境会提交给所选模型。问答默认仅在当前窗口内保留。确认「保存到对话」后，才会在所选 DSH 工作区创建对话。关闭窗口会取消生成。模型服务、DSH 扩展及剪贴板管理器有各自的数据处理设置。"
            : "Selected text and context you add go to the selected model. Q&A stays in this window until you confirm “Save to conversation” in a DSH workspace. Closing cancels generation. Providers, extensions and clipboard managers may have separate retention settings."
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
