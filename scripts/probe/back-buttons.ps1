# Logs what the Ally's back buttons send for 60 seconds: keyboard keys (low-level hook) and XInput button changes.
# Run in the desktop session: scripts/ally.sh i "$(cat scripts/probe/back-buttons.ps1)"
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public static class Probe {
    delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, Hook fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint i, out XS s);
    [StructLayout(LayoutKind.Sequential)] struct XS { public uint P; public ushort B; public byte LT, RT; public short a, b, c, d; }
    static Hook keep; static ushort last; static System.Text.StringBuilder log = new System.Text.StringBuilder();
    static void Out(string line) { log.AppendLine(line); }
    public static string Run(int seconds) {
        keep = (code, w, l) => {
            if (code >= 0) {
                int vk = Marshal.ReadInt32(l), sc = Marshal.ReadInt32(l, 4), fl = Marshal.ReadInt32(l, 8);
                Out(string.Format("{0:HH:mm:ss.fff} KEY {1} vk=0x{2:X2} ({3}) scan=0x{4:X2} flags=0x{5:X2}", DateTime.Now, (int)w == 0x100 || (int)w == 0x104 ? "down" : "up  ", vk, (Keys)vk, sc, fl));
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        };
        SetWindowsHookEx(13, keep, GetModuleHandle(null), 0);
        var t = new Timer { Interval = 15 };
        var sw = Stopwatch.StartNew();
        t.Tick += (s, e) => {
            XS x; ushort b = 0;
            for (uint i = 0; i < 4; i++) if (XInputGetState(i, out x) == 0) b |= x.B;
            if (b != last) { Out(string.Format("{0:HH:mm:ss.fff} XINPUT buttons=0x{1:X4}", DateTime.Now, b)); last = b; }
            if (sw.Elapsed.TotalSeconds > seconds) Application.Exit();
        };
        t.Start();
        Out("listening " + seconds + " s");
        Application.Run();
        Out("done");
        return log.ToString();
    }
}
"@
[Probe]::Run(60)
