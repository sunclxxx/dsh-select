using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DshSelect
{
    internal sealed class AppRule
    {
        public string Trigger = "inherit";
        public bool NoCopy;
        public bool NoReplace;
    }

    internal sealed partial class HelperConfig
    {
        public string Optimization = "faithful";
        public Dictionary<string, string> Modes = new Dictionary<string, string>();
        public bool HotkeysEnabled;
        public Dictionary<string, string> Shortcuts = new Dictionary<string, string>();
        public Dictionary<string, AppRule> Rules = new Dictionary<string, AppRule>(StringComparer.OrdinalIgnoreCase);

        internal static string Field(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) && value is string ? (string)value : "";
        }

        internal static bool Flag(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        private void ReadWorkflowSettings(Dictionary<string, object> dict)
        {
            object value;
            if (dict.ContainsKey("optimization")) Optimization = Field(dict, "optimization");
            if (dict.ContainsKey("hotkeysEnabled")) HotkeysEnabled = Flag(dict, "hotkeysEnabled");
            foreach (var key in new[] { "shortcuts", "modes" })
            {
                if (!dict.TryGetValue(key, out value) || !(value is Dictionary<string, object>)) continue;
                var entries = key == "shortcuts" ? Shortcuts : Modes;
                entries.Clear();
                foreach (var item in (Dictionary<string, object>)value)
                    if (item.Value is string) entries[item.Key] = (string)item.Value;
            }
            if (!dict.TryGetValue("appRules", out value)) return;
            Rules.Clear();
            foreach (var raw in ToObjectArray(value) ?? new object[0])
            {
                var rule = raw as Dictionary<string, object>;
                string exe = Field(rule, "exe");
                if (exe.Length > 0) Rules[exe] = new AppRule {
                    Trigger = Field(rule, "trigger"), NoCopy = Flag(rule, "noCopy"), NoReplace = Flag(rule, "noReplace")
                };
            }
        }

        public string ActionLabel(string id)
        {
            foreach (var a in Actions) if (a.Id == id) return a.Label;
            return id;
        }
    }

    // Windows handles conflicts; the low-level keyboard hook never implements shortcuts.
    internal sealed class ShortcutBindings : IMessageFilter, IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
        private readonly Dictionary<int, string> _bindings = new Dictionary<int, string>();
        private readonly IntPtr _owner;
        private readonly Action<string> _run;

        public ShortcutBindings(IntPtr owner, Action<string> run)
        {
            _owner = owner;
            _run = run;
        }

        public List<string> Apply(HelperConfig config)
        {
            Dispose();
            var failures = new List<string>();
            if (!config.Enabled || !config.HotkeysEnabled) return failures;
            int id = 2100;
            foreach (var pair in config.Shortcuts)
            {
                if (pair.Key != "toolbar" && !config.Actions.Exists(a => a.Id == pair.Key)) continue;
                string chord = pair.Value;
                if (string.IsNullOrEmpty(chord)) continue;
                string[] parts = chord.Split('+');
                uint mods = 0x4000; // MOD_NOREPEAT
                if (Array.IndexOf(parts, "Alt") >= 0) mods |= 1;
                if (Array.IndexOf(parts, "Ctrl") >= 0) mods |= 2;
                if (Array.IndexOf(parts, "Shift") >= 0) mods |= 4;
                string key = parts[parts.Length - 1];
                if ((mods & 3) == 0 || key.Length != 1 || !RegisterHotKey(_owner, ++id, mods, key[0]))
                    failures.Add(chord);
                else _bindings.Add(id, pair.Key);
            }
            if (_bindings.Count > 0) Application.AddMessageFilter(this);
            return failures;
        }

        public bool PreFilterMessage(ref Message msg)
        {
            string action;
            if (msg.Msg != 0x0312 || msg.HWnd != _owner || !_bindings.TryGetValue(msg.WParam.ToInt32(), out action)) return false;
            _run(action);
            return true;
        }

        public void Dispose()
        {
            if (_bindings.Count > 0) Application.RemoveMessageFilter(this);
            foreach (var id in _bindings.Keys) UnregisterHotKey(_owner, id);
            _bindings.Clear();
        }
    }
}
