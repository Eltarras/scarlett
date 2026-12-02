# Finds the ROG Ally controller's configuration HID collection (0B05:1B4C) and sends the harmless
# "check ready" command (0x5A 0xD1 0x0A 0x01 0x00). Prints each collection's caps and the reply.
# Optional: -Write "pair,firstRemapType,firstRemapCode,firstMacroType,firstMacroCode,secondRemapType,..."
param([string]$Write = "")
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class AllyMcu {
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out Caps c);
    [StructLayout(LayoutKind.Sequential)] public struct Caps { public ushort Usage, UsagePage, InLen, OutLen, FeatLen; [MarshalAs(UnmanagedType.ByValArray, SizeConst=17)] public ushort[] r; public ushort a,b,c,d,e,f,g,h,i,j; }
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr p, int f);
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref DID did);
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref DID did, IntPtr buf, int size, out int req, IntPtr d);
    [StructLayout(LayoutKind.Sequential)] struct DID { public int cb; public Guid g; public int f; public IntPtr r; }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);

    public static string[] Paths() {
        Guid g; HidD_GetHidGuid(out g);
        var set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12);
        var list = new System.Collections.Generic.List<string>();
        for (int i = 0; ; i++) {
            var did = new DID { cb = Marshal.SizeOf(typeof(DID)) };
            if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did)) break;
            int req; SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
            var buf = Marshal.AllocHGlobal(req);
            Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
            if (SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out req, IntPtr.Zero)) {
                var p = Marshal.PtrToStringUni(buf + 4);
                if (p.ToLower().Contains("vid_0b05&pid_1b4c")) list.Add(p);
            }
            Marshal.FreeHGlobal(buf);
        }
        return list.ToArray();
    }
    public static SafeFileHandle Open(string p) { return CreateFile(p, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }
    public static Caps GetCaps(SafeFileHandle h) { IntPtr pd; Caps c = new Caps(); if (HidD_GetPreparsedData(h, out pd)) { HidP_GetCaps(pd, out c); HidD_FreePreparsedData(pd); } return c; }
    public static string Send(SafeFileHandle h, byte[] pkt, int len) {
        var b = new byte[len]; Array.Copy(pkt, b, pkt.Length);
        if (!HidD_SetFeature(h, b, len)) return "set failed " + Marshal.GetLastWin32Error();
        return "ok";
    }
    public static string Get(SafeFileHandle h, byte id, int len) {
        var b = new byte[len]; b[0] = id;
        if (!HidD_GetFeature(h, b, len)) return "get failed " + Marshal.GetLastWin32Error();
        return BitConverter.ToString(b, 0, Math.Min(len, 16));
    }
}
"@
foreach ($p in [AllyMcu]::Paths()) {
    $h = [AllyMcu]::Open($p)
    if ($h.IsInvalid) { "{0}`n  (could not open)" -f $p; continue }
    $c = [AllyMcu]::GetCaps($h)
    "{0}`n  page=0x{1:X4} usage=0x{2:X2} in={3} out={4} feature={5}" -f $p, $c.UsagePage, $c.Usage, $c.InLen, $c.OutLen, $c.FeatLen
    if ($c.FeatLen -eq 64 -and $c.UsagePage -ge 0xFF00) {
        $ready = [byte[]](0x5A, 0xD1, 0x0A, 0x01, 0x00)
        "  ready check -> " + [AllyMcu]::Send($h, $ready, 64) + " / reply: " + [AllyMcu]::Get($h, 0x5A, 64)
        if ($Write) {
            $v = $Write.Split(',') | ForEach-Object { [byte]$_ }
            $pkt = New-Object byte[] 64
            $pkt[0]=0x5A; $pkt[1]=0xD1; $pkt[2]=0x02; $pkt[3]=$v[0]; $pkt[4]=0x2C
            # four 11-byte entries: type at +0; PAD value at +1, KB at +2, MEDIA at +3, MOUSE at +4
            for ($e = 0; $e -lt 4; $e++) {
                $t = $v[1 + $e*2]; $code = $v[2 + $e*2]; $o = 5 + $e*11
                $pkt[$o] = $t
                if ($t -eq 1) { $pkt[$o+1] = $code } elseif ($t -eq 2) { $pkt[$o+2] = $code } elseif ($t -eq 5) { $pkt[$o+3] = $code } elseif ($t -eq 3) { $pkt[$o+4] = $code }
            }
            "  write mapping -> " + [AllyMcu]::Send($h, $pkt, 64)
        }
    }
    $h.Close()
}
