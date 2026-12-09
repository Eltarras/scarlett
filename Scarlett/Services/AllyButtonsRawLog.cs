using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    // ── Raw report log (developer) ──────────────────────────────────
    // Off unless LocalState\dev-button-log exists at startup. While on, every HID report the ASUS listener gets is
    // logged (first 8 bytes of each report), and every other channel the controller could use for a press is listened
    // to as well, so one test run shows where a press, a hold or a back paddle arrives:
    //   · the controller's other HID collections (vendor ones, consumer control, MI_00), but not its mouse or gamepad;
    //   · the controller chip's own keyboard interface (MI_03), keys from ASUS keyboards only. The listener registers
    //     keyboards on an Ally anyway (the chip types the holds) and drops every other keyboard's keys unread; this
    //     only adds a log line per key on top;
    //   · ASUS's ACPI hotkey events (WMI AsusAtkWmiEvent), the channel G-Helper gets its hotkeys from.
    // Only the buttons' own collection (MI_02 COL01) ever reaches the gesture recognizer.
    public static partial class AllyButtons
    {
        private static bool _rawLog;

        /// <summary>The developer raw button log is on (LocalState\dev-button-log existed at start).</summary>
        internal static bool DeveloperLog => _rawLog;
        private static ushort _rawButtonPage, _rawButtonUsage;
        private static readonly IntPtr RawLogTimer = new(2);
        private static readonly Dictionary<IntPtr, RawSource> _rawSources = new();
        private static ManagementEventWatcher? _acpiWatcher;

        private sealed class RawSource
        {
            public string Tag = "";
            public bool Buttons; // reports go on to the gesture recognizer
            public bool Ignored; // another vendor's device: nothing it sends is logged
            public byte[]? Last;
            public long LastTick;
            public int Repeats; // identical reports suppressed since the last logged one
        }

        private static void StartRawLog(IntPtr hwnd, ushort buttonPage, ushort buttonUsage)
        {
            _rawButtonPage = buttonPage;
            _rawButtonUsage = buttonUsage;
            uint count = 0;
            uint entry = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
            GetRawInputDeviceList(null, ref count, entry);
            var list = new RAWINPUTDEVICELIST[count];
            GetRawInputDeviceList(list, ref count, entry);
            var pairs = new HashSet<(ushort, ushort)>();
            var found = new List<string>();
            bool keyboard = false;
            foreach (var d in list)
            {
                string name = DeviceName(d.hDevice);
                if (!name.ToUpperInvariant().Contains("VID_0B05")) continue;
                if (d.dwType == 1 /* RIM_TYPEKEYBOARD */)
                {
                    var key = new RawSource { Tag = "key " + RawTag(name) };
                    _rawSources[d.hDevice] = key;
                    found.Add($"{key.Tag} 0x0001/0x0006");
                    keyboard = true;
                    continue;
                }
                if (d.dwType != 2 /* RIM_TYPEHID */) continue;
                if (!DeviceUsage(d.hDevice, out var page, out var use) || Skipped(page, use)) continue;
                var source = new RawSource { Tag = RawTag(name), Buttons = page == buttonPage && use == buttonUsage };
                _rawSources[d.hDevice] = source;
                found.Add($"{source.Tag} 0x{page:X4}/0x{use:X4}");
                if (!source.Buttons) pairs.Add((page, use));
            }
            // Keyboards are registered by the listener itself (Run), never here: one registration, ASUS keys only.
            // The buttons' own collection is already registered; registering a further usage adds to it.
            foreach (var (page, use) in pairs)
            {
                var rid = new RAWINPUTDEVICE { usUsagePage = page, usUsage = use, dwFlags = 0x00000100 /* RIDEV_INPUTSINK */, hwndTarget = hwnd };
                if (!RegisterRawInputDevices(new[] { rid }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
                    DebugLogger.Log($"[AllyButtons] raw: register 0x{page:X4}/0x{use:X4} failed: {Marshal.GetLastWin32Error()}");
            }
            DebugLogger.Log($"[AllyButtons] raw report log on (dev-button-log): {found.Count} collections: {string.Join(", ", found)}"
                + (keyboard ? "" : "; no ASUS keyboard listed yet"));
            // Ends runs of identical reports that nothing follows, so their count still reaches the log.
            SetTimer(hwnd, RawLogTimer, 200, IntPtr.Zero);
            // WMI can take a while to connect: off this thread, so the buttons are listened to meanwhile.
            ThreadPool.QueueUserWorkItem(_ => StartAcpiWatcher());
        }

        /// <summary>
        /// Collections the HID loop leaves alone: the controller's mouse and pointer (they would only add noise), its
        /// joystick and gamepad (they stream sticks, and <see cref="BackgroundGamepad"/> registers those usages in this
        /// process, which one window per usage means this would take over), and keyboard and keypad (they arrive as
        /// keyboards, logged by key).
        /// </summary>
        private static bool Skipped(ushort page, ushort use) => page == 0x01 && use is 0x01 or 0x02 or 0x04 or 0x05 or 0x06 or 0x07;

        private static void StopRawLog() => StopAcpiWatcher();

        /// <summary>Logs one WM_INPUT's reports. Returns whether they come from the buttons' collection.</summary>
        private static bool LogRaw(IntPtr device, IntPtr buf, int header, uint size)
        {
            if (!_rawSources.TryGetValue(device, out var src))
            {
                // A device that came back with a new handle (after sleep, say), or another vendor's device with the same usage.
                // Another vendor's vendor-defined reports are logged as before; its standard ones (a keyboard's media keys) are not.
                string name = DeviceName(device);
                DeviceUsage(device, out var page, out var use);
                bool asus = name.ToUpperInvariant().Contains("VID_0B05");
                _rawSources[device] = src = new RawSource { Tag = RawTag(name), Buttons = page == _rawButtonPage && use == _rawButtonUsage, Ignored = !asus && page < 0xFF00 };
                DebugLogger.Log(src.Ignored
                    ? $"[AllyButtons] raw: other device 0x{page:X4}/0x{use:X4} ignored"
                    : $"[AllyButtons] raw: new device {src.Tag} 0x{page:X4}/0x{use:X4}: {name}");
            }
            if (src.Ignored || size < header + 8) return src.Buttons;
            int reportSize = Marshal.ReadInt32(buf, header), count = Marshal.ReadInt32(buf, header + 4);
            long total = (long)reportSize * count;
            if (reportSize <= 0 || count <= 0 || header + 8 + total > size)
            {
                DebugLogger.Log($"[AllyButtons] raw {src.Tag} size={reportSize} count={count}: does not fit in {size} bytes");
                return src.Buttons;
            }
            var data = new byte[total];
            Marshal.Copy(buf + header + 8, data, 0, (int)total);
            if (Repeated(src, data)) return src.Buttons;
            var parts = new string[count];
            for (int i = 0; i < count; i++) parts[i] = BitConverter.ToString(data, i * reportSize, Math.Min(8, reportSize));
            DebugLogger.Log($"[AllyButtons] raw {src.Tag} size={reportSize} count={count}: {string.Join(" | ", parts)}");
            return src.Buttons;
        }

        // ── System keys (developer) ─────────────────────────────────────
        // Windows turns some buttons into keys of its own before any app sees a report: a controller's Xbox button is
        // typed as key 0x07, and a shortcut such as Win + G is typed too. With the raw log on, those keys are logged as
        // they pass (and passed on untouched), so a press that reaches none of ASUS's collections still shows up.
        // Typing keys are never logged: only keys no keyboard types text with, and keys pressed while Win is held.
        private delegate IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam);
        private static KeyboardHook? _systemKeyHook; // kept alive for as long as Windows calls it
        private static IntPtr _systemKeyHookHandle;

        /// <summary>On the listener's thread, which pumps messages: a low-level keyboard hook is called on its thread.</summary>
        private static void StartSystemKeyLog()
        {
            _systemKeyHook = OnSystemKey;
            _systemKeyHookHandle = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, _systemKeyHook, GetModuleHandle(null), 0);
            DebugLogger.Log(_systemKeyHookHandle != IntPtr.Zero
                ? "[AllyButtons] raw report log: system keys are logged too (never typing keys)"
                : $"[AllyButtons] raw report log: system keys can't be watched: {Marshal.GetLastWin32Error()}");
        }

        private static IntPtr OnSystemKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                // KBDLLHOOKSTRUCT: DWORD vkCode, scanCode, flags, time.
                int vk = Marshal.ReadInt32(lParam), scan = Marshal.ReadInt32(lParam, 4), flags = Marshal.ReadInt32(lParam, 8);
                bool win = (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
                if (IsSystemKey(vk) || win)
                    DebugLogger.Log($"[AllyButtons] system key 0x{vk:X2} {((flags & 0x80) != 0 ? "up" : "down")} (scan 0x{scan:X2}, "
                        + $"{((flags & 0x10) != 0 ? "typed by software" : "from a keyboard")}{(win ? ", Win held" : "")})");
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        /// <summary>
        /// Keys no text is typed with: 0x07 (the Xbox button), Win and Menu, F13 to F24, the browser, media and launch
        /// keys, the gamepad keys, and the vendor range above 0xE8.
        /// </summary>
        internal static bool IsSystemKey(int vk) =>
            vk == 0x07 || vk is >= 0x5B and <= 0x5D || vk is >= 0x7C and <= 0x87 || vk is >= 0xA6 and <= 0xB7
            || vk is >= 0xC3 and <= 0xDA || vk is >= 0xE9 and <= 0xFE;

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, KeyboardHook hook, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        /// <summary>
        /// Logs a key from the controller chip's keyboard interface (it types the keys of back-button mappings, and
        /// the holds). Only called for ASUS keyboards (AllyButtons.ControllerKey): keys from any other keyboard are
        /// dropped before they are read, so the log never records what the player types.
        /// </summary>
        private static void LogRawKey(IntPtr device, IntPtr buf, int header, uint size)
        {
            if (!_rawSources.TryGetValue(device, out var src))
            {
                string name = DeviceName(device);
                _rawSources[device] = src = new RawSource { Tag = "key " + RawTag(name) };
                DebugLogger.Log($"[AllyButtons] raw: new keyboard {src.Tag}: {name}");
            }
            // RAWKEYBOARD: USHORT MakeCode, Flags, Reserved, VKey; UINT Message; ULONG ExtraInformation (16 bytes).
            if (src.Ignored || size < header + 16) return;
            var data = new byte[16];
            Marshal.Copy(buf + header, data, 0, 16);
            // Auto-repeat while a key is held repeats the down exactly; a down and an up always differ (Flags bit 0).
            if (Repeated(src, data)) return;
            ushort make = BitConverter.ToUInt16(data, 0), flags = BitConverter.ToUInt16(data, 2), vk = BitConverter.ToUInt16(data, 6);
            DebugLogger.Log($"[AllyButtons] raw {src.Tag}: vk=0x{vk:X2} make=0x{make:X2} flags=0x{flags:X2} {((flags & 1) != 0 /* RI_KEY_BREAK */ ? "up" : "down")}");
        }

        /// <summary>
        /// Some collections stream; a repeat within 100 ms is counted, not logged. Slower repeats (a held button) are
        /// logged. Otherwise ends the run of repeats before it, so its count lands ahead of the new line.
        /// </summary>
        private static bool Repeated(RawSource src, byte[] data)
        {
            long now = Environment.TickCount64;
            bool same = src.Last != null && now - src.LastTick < 100 && data.AsSpan().SequenceEqual(src.Last);
            src.LastTick = now;
            if (same) { src.Repeats++; return true; }
            FlushRepeats(src);
            src.Last = data;
            return false;
        }

        private static void FlushRepeats(RawSource src)
        {
            if (src.Repeats == 0) return;
            DebugLogger.Log($"[AllyButtons] raw {src.Tag} (+{src.Repeats} identical)");
            src.Repeats = 0;
        }

        private static void FlushStaleRepeats()
        {
            long now = Environment.TickCount64;
            foreach (var src in _rawSources.Values)
                if (src.Repeats > 0 && now - src.LastTick >= 100) FlushRepeats(src);
        }

        // ── ASUS ACPI hotkeys (WMI) ──

        /// <summary>
        /// Listens to AsusAtkWmiEvent (root\wmi), the event ASUS's ATK ACPI driver raises for hotkeys. Runs on a pool
        /// thread; events arrive on pool threads too. A failure (class missing, access denied) is one log line.
        /// </summary>
        private static void StartAcpiWatcher()
        {
            ManagementEventWatcher? watcher = null;
            try
            {
                watcher = new ManagementEventWatcher(new ManagementScope(@"root\wmi"), new WqlEventQuery("SELECT * FROM AsusAtkWmiEvent"));
                watcher.EventArrived += (_, e) =>
                {
                    try
                    {
                        object? id = e.NewEvent?["EventID"];
                        DebugLogger.Log(id == null ? "[AllyButtons] raw acpi event (no EventID)" : $"[AllyButtons] raw acpi event {id} (0x{Convert.ToUInt32(id):X2})");
                    }
                    catch (Exception ex) { DebugLogger.Log($"[AllyButtons] raw acpi event unreadable: {ex.Message}"); }
                };
                watcher.Stopped += (_, e) => DebugLogger.Log($"[AllyButtons] raw acpi watcher stopped: {e.Status}");
                watcher.Start();
                if (Interlocked.CompareExchange(ref _acpiWatcher, watcher, null) != null) { watcher.Dispose(); return; }
                AppDomain.CurrentDomain.ProcessExit += (_, _) => StopAcpiWatcher();
                DebugLogger.Log("[AllyButtons] raw acpi watcher on (root\\wmi AsusAtkWmiEvent)");
            }
            catch (Exception ex)
            {
                try { watcher?.Dispose(); } catch { }
                DebugLogger.Log($"[AllyButtons] raw acpi watcher failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void StopAcpiWatcher()
        {
            var watcher = Interlocked.Exchange(ref _acpiWatcher, null);
            if (watcher == null) return;
            try { watcher.Stop(); } catch { }
            try { watcher.Dispose(); } catch { }
        }

        // ── Device helpers ──

        /// <summary>A short name for a device from its path: "mi_02&amp;col01", or "mi_05" when it has one collection.</summary>
        private static string RawTag(string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(name, @"MI_[0-9A-F]{2}(&COL[0-9A-F]{2})?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) return m.Value.ToLowerInvariant();
            var vid = System.Text.RegularExpressions.Regex.Match(name, @"VID_[0-9A-F]{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return vid.Success ? vid.Value.ToLowerInvariant() : "unknown";
        }

        private static bool DeviceUsage(IntPtr device, out ushort usagePage, out ushort usage)
        {
            usagePage = usage = 0;
            uint size = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
            var ptr = Marshal.AllocHGlobal((int)size);
            try
            {
                Marshal.StructureToPtr(new RID_DEVICE_INFO { cbSize = size }, ptr, false);
                uint got = GetRawInputDeviceInfo(device, 0x2000000b /* RIDI_DEVICEINFO */, ptr, ref size);
                if (got == 0 || got == uint.MaxValue) return false;
                var info = Marshal.PtrToStructure<RID_DEVICE_INFO>(ptr);
                if (info.dwType != 2 /* RIM_TYPEHID */) return false;
                usagePage = info.hid.usUsagePage;
                usage = info.hid.usUsage;
                return true;
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
    }
}
