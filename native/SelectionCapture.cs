using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace DshSelect
{
    internal static class ClipboardHelper
    {
        private static readonly object ClipLock = new object();
        private static readonly uint CfCanIncludeInHistory = NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        private static readonly uint CfCanUploadToCloud = NativeMethods.RegisterClipboardFormat("CanUploadToCloudClipboard");
        private static readonly uint CfExcludeMonitor = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        private static readonly uint CfHtml = NativeMethods.RegisterClipboardFormat("HTML Format");
        private static readonly uint CfRtf = NativeMethods.RegisterClipboardFormat("Rich Text Format");

        internal sealed class ClipSlot
        {
            public uint Format;
            public IntPtr Data;
        }

        private static bool SetDwordFormat(uint format, int value)
        {
            if (format == 0) return false;
            IntPtr hMem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr(4));
            if (hMem == IntPtr.Zero) return false;
            IntPtr ptr = NativeMethods.GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hMem);
                return false;
            }
            Marshal.WriteInt32(ptr, value);
            NativeMethods.GlobalUnlock(hMem);
            if (NativeMethods.SetClipboardData(format, hMem) == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hMem);
                return false;
            }
            return true;
        }

        private static bool MarkEphemeralClipboard()
        {
            bool excluded = SetDwordFormat(CfExcludeMonitor, 0);
            bool local = SetDwordFormat(CfCanIncludeInHistory, 0);
            bool cloud = SetDwordFormat(CfCanUploadToCloud, 0);
            return excluded || (local && cloud);
        }

        private static bool OpenClipboardWithRetry(IntPtr owner)
        {
            if (owner == IntPtr.Zero) return false;
            for (int i = 0; i < 10; i++)
            {
                if (NativeMethods.OpenClipboard(owner)) return true;
                Thread.Sleep(10);
            }
            return false;
        }

        public static bool SetEphemeralText(IntPtr owner, string text)
        {
            if (text == null) text = "";
            lock (ClipLock)
            {
                if (!OpenClipboardWithRetry(owner)) return false;
                try
                {
                    byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                    IntPtr hMem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr((uint)bytes.Length));
                    if (hMem == IntPtr.Zero) return false;
                    IntPtr ptr = NativeMethods.GlobalLock(hMem);
                    if (ptr == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        return false;
                    }
                    Marshal.Copy(bytes, 0, ptr, bytes.Length);
                    NativeMethods.GlobalUnlock(hMem);
                    if (!NativeMethods.EmptyClipboard() || !MarkEphemeralClipboard() ||
                        NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hMem) == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        return false;
                    }
                    return true;
                }
                finally
                {
                    NativeMethods.CloseClipboard();
                }
            }
        }

        internal static bool CanRestoreFormat(uint format)
        {
            // Text formats are self-contained HGLOBAL blocks. Files, GDI handles and
            // application-private formats may depend on their original owner.
            return format == NativeMethods.CF_UNICODETEXT || format == NativeMethods.CF_TEXT ||
                format == NativeMethods.CF_OEMTEXT || format == NativeMethods.CF_LOCALE ||
                format == CfHtml || format == CfRtf || format == CfCanIncludeInHistory ||
                format == CfCanUploadToCloud || format == CfExcludeMonitor;
        }

        internal static bool TrySnapshot(IntPtr owner, List<ClipSlot> slots, out uint sequence)
        {
            sequence = 0;
            if (!OpenClipboardWithRetry(owner)) return false;
            try
            {
                uint format = 0;
                ulong total = 0;
                while ((format = NativeMethods.EnumClipboardFormats(format)) != 0)
                {
                    if (!CanRestoreFormat(format)) return false;
                    IntPtr data = NativeMethods.GetClipboardData(format);
                    ulong bytes = NativeMethods.GlobalSize(data).ToUInt64();
                    if (bytes == 0 || bytes > 12 * 1024 * 1024 - total) return false;
                    total += bytes;
                    IntPtr copy = NativeMethods.OleDuplicateData(data, (ushort)format, 0);
                    if (copy == IntPtr.Zero) return false;
                    slots.Add(new ClipSlot { Format = format, Data = copy });
                }
                if (Marshal.GetLastWin32Error() != 0) return false;
                sequence = NativeMethods.GetClipboardSequenceNumber();
                return sequence != 0;
            }
            finally { NativeMethods.CloseClipboard(); }
        }

        private static string ReadCopiedText(int maxChars)
        {
            if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP) ||
                !NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT)) return "";
            IntPtr data = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
            int count = (int)Math.Min((ulong)maxChars, NativeMethods.GlobalSize(data).ToUInt64() / 2);
            if (count == 0) return "";
            IntPtr ptr = NativeMethods.GlobalLock(data);
            if (ptr == IntPtr.Zero) return "";
            try
            {
                string value = Marshal.PtrToStringUni(ptr, count);
                int end = value.IndexOf('\0');
                return end < 0 ? value : value.Substring(0, end);
            }
            finally { NativeMethods.GlobalUnlock(data); }
        }

        internal static bool IsExpectedCopy(uint sourcePid, uint writerPid, uint expectedSequence, uint currentSequence)
        {
            return sourcePid != 0 && sourcePid == writerPid && expectedSequence != 0 && expectedSequence == currentSequence;
        }

        internal static string ReadAndRestore(IntPtr owner, uint sourcePid, uint sequence, int maxChars, List<ClipSlot> slots, Func<bool> stillCurrent)
        {
            if (!OpenClipboardWithRetry(owner)) return "";
            try
            {
                // Keep the clipboard locked across the ownership check, read and restore.
                uint writerPid;
                NativeMethods.GetWindowThreadProcessId(NativeMethods.GetClipboardOwner(), out writerPid);
                if (!stillCurrent() || !IsExpectedCopy(sourcePid, writerPid, sequence, NativeMethods.GetClipboardSequenceNumber())) return "";
                string text = ReadCopiedText(maxChars);
                if (!NativeMethods.EmptyClipboard()) return "";
                bool restored = true;
                foreach (var slot in slots)
                {
                    if (NativeMethods.SetClipboardData(slot.Format, slot.Data) != IntPtr.Zero)
                        slot.Data = IntPtr.Zero; // Windows owns this allocation now.
                    else
                        restored = false;
                }
                return restored ? text : "";
            }
            finally { NativeMethods.CloseClipboard(); }
        }

        private static NativeMethods.INPUT MakeKeyInput(ushort vk, bool keyUp)
        {
            var inp = new NativeMethods.INPUT();
            inp.type = NativeMethods.INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0u;
            return inp;
        }

        private static bool OtherModifierHeld()
        {
            return NativeMethods.IsKeyDown(NativeMethods.VK_MENU) || NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);
        }

        public static string CaptureSelectionViaCopy(IntPtr owner, uint sourcePid, int maxChars, Func<bool> stillCurrent)
        {
            lock (ClipLock)
            {
                // Let Alt/Shift selection gestures finish without synthesizing releases
                // of physical keys or turning Ctrl+C into an application shortcut.
                for (int i = 0; i < 30 && OtherModifierHeld() && stillCurrent(); i++) Thread.Sleep(10);
                if (!stillCurrent() || OtherModifierHeld()) return "";
                var slots = new List<ClipSlot>();
                try
                {
                    uint before;
                    if (!TrySnapshot(owner, slots, out before)) return "";
                    bool ctrlHeld = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                    var inputs = new List<NativeMethods.INPUT>();
                    if (!ctrlHeld) inputs.Add(MakeKeyInput((ushort)NativeMethods.VK_CONTROL, false));
                    inputs.Add(MakeKeyInput(NativeMethods.VK_C, false));
                    inputs.Add(MakeKeyInput(NativeMethods.VK_C, true));
                    if (!ctrlHeld) inputs.Add(MakeKeyInput((ushort)NativeMethods.VK_CONTROL, true));

                    if (!stillCurrent() || OtherModifierHeld() || before != NativeMethods.GetClipboardSequenceNumber()) return "";
                    uint sent = NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                    if (sent != inputs.Count) return "";
                    for (int i = 0; i < 24; i++)
                    {
                        Thread.Sleep(i == 0 ? 4 : 8);
                        uint sequence = NativeMethods.GetClipboardSequenceNumber();
                        if (sequence != before)
                            return ReadAndRestore(owner, sourcePid, sequence, maxChars, slots, stillCurrent);
                    }
                    return "";
                }
                finally
                {
                    foreach (var slot in slots)
                        if (slot.Data != IntPtr.Zero) NativeMethods.GlobalFree(slot.Data);
                }
            }
        }
    }

    internal static class SelectionCapturer
    {
        private static readonly HashSet<string> TerminalProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WindowsTerminal.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
            "conhost.exe", "mintty.exe", "wezterm-gui.exe", "alacritty.exe", "kitty.exe", "ConEmu64.exe", "ConEmu.exe"
        };

        private static readonly HashSet<string> IgnoredWindowClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
            "Progman", "WorkerW", "TaskListThumbnailWnd"
        };

        private static readonly HashSet<string> TerminalClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CASCADIA_HOSTING_WINDOW_CLASS", "ConsoleWindowClass", "VirtualConsoleClass", "mintty"
        };

        public static bool IsIgnoredWindow(IntPtr hwnd, HelperConfig config, out bool isTerminal, out bool isExplorer)
        {
            isTerminal = false;
            isExplorer = false;
            if (hwnd == IntPtr.Zero) return true;

            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (IgnoredWindowClasses.Contains(cls)) return true;
            if (TerminalClasses.Contains(cls)) isTerminal = true;
            if (string.Equals(cls, "CabinetWClass", StringComparison.OrdinalIgnoreCase)) isExplorer = true;

            string proc = NativeMethods.GetProcessNameForWindow(hwnd);
            if (string.IsNullOrEmpty(proc)) return true;
            if (TerminalProcesses.Contains(proc)) isTerminal = true;
            return config.ExcludedApps.Contains(proc);
        }

        public static bool IsNonClientDragStart(IntPtr hwnd, NativeMethods.POINT pt)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                IntPtr lParam = new IntPtr(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
                IntPtr hitResult;
                IntPtr ok = NativeMethods.SendMessageTimeout(
                    hwnd,
                    NativeMethods.WM_NCHITTEST,
                    IntPtr.Zero,
                    lParam,
                    NativeMethods.SMTO_ABORTIFHUNG,
                    35,
                    out hitResult
                );
                if (ok == IntPtr.Zero) return false;
                int ht = hitResult.ToInt32();
                if (ht == NativeMethods.HTCAPTION ||
                    ht == NativeMethods.HTHSCROLL ||
                    ht == NativeMethods.HTVSCROLL ||
                    ht == NativeMethods.HTMINBUTTON ||
                    ht == NativeMethods.HTMAXBUTTON ||
                    ht == NativeMethods.HTCLOSE ||
                    (ht >= NativeMethods.HTLEFT && ht <= NativeMethods.HTBOTTOMRIGHT))
                {
                    return true;
                }
            }
            catch { }
            return false;
        }

        internal sealed class UiaResult
        {
            public bool CanCopy;
            public bool IsEditableControl;
            public string SelectedText;
        }

        internal static UiaResult ReadElement(AutomationElement focused, int maxChars)
        {
            if (focused == null) return null;

            object password = focused.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true);
            if (password is bool && (bool)password) return null;
            var ct = focused.Current.ControlType;
            var res = new UiaResult {
                CanCopy = password is bool,
                IsEditableControl = ct == ControlType.Edit || ct == ControlType.Document
            };

            object patternObj;
            if (focused.TryGetCurrentPattern(TextPattern.Pattern, out patternObj))
            {
                var tp = patternObj as TextPattern;
                if (tp != null)
                {
                    var ranges = tp.GetSelection();
                    if (ranges != null && ranges.Length > 0)
                    {
                        var sb = new StringBuilder();
                        foreach (var r in ranges)
                        {
                            if (r == null) continue;
                            int remaining = maxChars - sb.Length - (sb.Length == 0 ? 0 : 1);
                            if (remaining <= 0) break;
                            string part = r.GetText(remaining);
                            if (!string.IsNullOrEmpty(part))
                            {
                                if (sb.Length > 0) sb.Append('\n');
                                sb.Append(part);
                                if (sb.Length >= maxChars) break;
                            }
                        }
                        res.SelectedText = sb.ToString();
                        // An empty caret in a text editor can make Ctrl+C copy the entire line.
                        if (sb.Length == 0 && ranges.Length == 1 && ranges[0] != null &&
                            ranges[0].CompareEndpoints(TextPatternRangeEndpoint.Start, ranges[0], TextPatternRangeEndpoint.End) == 0)
                            res.CanCopy = false;
                    }
                }
            }
            return res;
        }

        private static readonly HashSet<uint> UiaReaders = new HashSet<uint>();

        private static UiaResult TryReadViaUiAutomation(int maxChars, uint sourcePid, Func<bool> stillCurrent)
        {
            // One stalled application still leaves a reader available for another.
            lock (UiaReaders)
            {
                if (UiaReaders.Count >= 2 || !UiaReaders.Add(sourcePid)) return null;
            }
            UiaResult result = null;
            var done = new ManualResetEventSlim(false);
            int refCount = 2;
            var t = new Thread(() =>
            {
                try
                {
                    if (!stillCurrent()) return;
                    var focused = AutomationElement.FocusedElement;
                    var res = ReadElement(focused, maxChars);
                    if (stillCurrent()) result = res;
                }
                catch { }
                finally
                {
                    lock (UiaReaders) UiaReaders.Remove(sourcePid);
                    done.Set();
                    if (Interlocked.Decrement(ref refCount) == 0)
                    {
                        try { done.Dispose(); } catch { }
                    }
                }
            });
            try
            {
                t.IsBackground = true;
                t.SetApartmentState(ApartmentState.MTA);
                t.Start();
            }
            catch
            {
                lock (UiaReaders) UiaReaders.Remove(sourcePid);
                done.Dispose();
                return null;
            }
            try
            {
                return done.Wait(220) ? result : null;
            }
            finally
            {
                if (Interlocked.Decrement(ref refCount) == 0)
                {
                    try { done.Dispose(); } catch { }
                }
            }
        }

        public static string Capture(HelperConfig config, bool isTerminal, bool isExplorer, IntPtr owner, uint sourcePid, Func<bool> stillCurrent, out bool truncated, bool noCopy = false)
        {
            truncated = false;
            var uia = TryReadViaUiAutomation(config.MaxChars + 1, sourcePid, stillCurrent);
            if (uia == null || !stillCurrent()) return "";

            if (!string.IsNullOrEmpty(uia.SelectedText))
            {
                return NormalizeCaptured(uia.SelectedText, config, out truncated);
            }

            if (isTerminal) return "";
            if (isExplorer && !uia.IsEditableControl) return "";
            if (noCopy || !config.ClipboardFallback || !uia.CanCopy) return "";

            string clipText = ClipboardHelper.CaptureSelectionViaCopy(owner, sourcePid, config.MaxChars + 1, stillCurrent);
            return NormalizeCaptured(clipText, config, out truncated);
        }

        internal static string NormalizeCaptured(string raw, HelperConfig config, out bool truncated)
        {
            truncated = raw != null && raw.Length > config.MaxChars;
            if (string.IsNullOrEmpty(raw)) return "";
            if (truncated)
            {
                int end = config.MaxChars;
                if (char.IsHighSurrogate(raw[end - 1])) end--;
                raw = raw.Substring(0, end);
            }
            string normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
            return normalized.Trim().Length < config.MinChars ? "" : normalized;
        }
    }
}
