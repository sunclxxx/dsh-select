using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace DshSelect
{
    // Capture identity and offsets only. No synthetic paste, foreground switching,
    // clipboard writes, or reading the whole document to recover a lost selection.
    internal sealed class SelectionOrigin
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct GuiInfo
        {
            public int size, flags;
            public IntPtr active, focus, capture, menuOwner, moveSize, caret;
            public NativeMethods.RECT caretRect;
        }
        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint id, ref GuiInfo info);
        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint mode);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetStyle(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
        private static extern IntPtr ReplaceSelection(IntPtr window, uint message, IntPtr undo, string replacement,
            uint flags, uint timeout, out IntPtr result);

        private IntPtr _root, _edit;
        private uint _pid;
        private long _range;
        private bool _used;

        private static long Query(IntPtr edit, uint msg)
        {
            IntPtr result;
            if (NativeMethods.SendMessageTimeout(edit, msg, IntPtr.Zero, IntPtr.Zero, 2, 90, out result) == IntPtr.Zero) return -1;
            return result.ToInt64();
        }

        public static SelectionOrigin Capture(IntPtr root)
        {
            uint pid;
            uint thread = NativeMethods.GetWindowThreadProcessId(root, out pid);
            var info = new GuiInfo { size = Marshal.SizeOf(typeof(GuiInfo)) };
            if (thread == 0 || !GetGUIThreadInfo(thread, ref info)) return null;
            return ForEditor(root, info.focus);
        }

        internal static SelectionOrigin ForEditor(IntPtr root, IntPtr edit)
        {
            if (edit == IntPtr.Zero) return null;
            string cls = NativeMethods.GetWindowClassName(edit);
            if (!cls.Equals("Edit", StringComparison.OrdinalIgnoreCase) &&
                !cls.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)) return null;
            uint pid;
            NativeMethods.GetWindowThreadProcessId(root, out pid);
            long range = Query(edit, 0x00B0); // EM_GETSEL returns -1 for unrepresentable offsets
            if (range < 0 || (range & 0xffff) >= ((range >> 16) & 0xffff)) return null;
            var target = new SelectionOrigin { _root = root, _edit = edit, _pid = pid, _range = range };
            return target.Unchanged() ? target : null;
        }

        private bool Unchanged()
        {
            uint pid;
            if (_used || !IsWindowEnabled(_edit) || GetAncestor(_edit, 2) != _root ||
                NativeMethods.GetWindowThreadProcessId(_edit, out pid) == 0 || pid == 0 || pid != _pid) return false;
            // ES_PASSWORD, ES_READONLY, ES_NUMBER, ES_UPPERCASE, ES_LOWERCASE
            return (GetStyle(_edit, -16) & 0x2838) == 0 && Query(_edit, 0x00D2) == 0 && Query(_edit, 0x00B0) == _range;
        }

        internal static string Normalize(string input)
        {
            return (input ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private string ReadVerified(string source, bool context)
        {
            if (!Unchanged()) return null;
            var element = AutomationElement.FromHandle(_edit);
            object password = element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true);
            if (!(password is bool) || (bool)password) return null;
            var pattern = element.GetCurrentPattern(TextPattern.Pattern) as TextPattern;
            var ranges = pattern == null ? null : pattern.GetSelection();
            if (ranges == null || ranges.Length != 1) return null;
            if (Normalize(ranges[0].GetText(source.Length * 2 + 2)) != Normalize(source)) return null;
            if (!context) return source;
            var line = ranges[0].Clone();
            line.ExpandToEnclosingUnit(TextUnit.Line);
            return line.GetText(2000);
        }

        public async Task<string> VerifyAsync(string source, bool context)
        {
            var task = Task.Run(() => { try { return ReadVerified(source, context); } catch { return null; } });
            if (await Task.WhenAny(task, Task.Delay(800)) != task) return null;
            return await task;
        }

        // Call immediately after VerifyAsync on the UI thread. Recheck the target
        // again after all modal dialogs and asynchronous work are complete.
        internal bool ReplaceVerified(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Contains("\0") || !Unchanged()) return false;
            var output = Normalize(text).Replace("\n", "\r\n");
            if (output.Contains("\n") && (GetStyle(_edit, -16) & 4) == 0) return false;
            long count = Query(_edit, 0x000E), limit = Query(_edit, 0x00D5);
            long resultLength = count - (((_range >> 16) & 0xffff) - (_range & 0xffff)) + output.Length;
            if (count < 0 || limit <= 0 || resultLength > limit || !Unchanged()) return false;
            _used = true;
            IntPtr result;
            return ReplaceSelection(_edit, 0x00C2, new IntPtr(1), output, 2, 300, out result) != IntPtr.Zero &&
                Query(_edit, 0x000E) == resultLength;
        }
    }
}
