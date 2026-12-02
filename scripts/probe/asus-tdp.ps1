param([int]$Watts)
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class AtkT {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
  static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  static int Call(uint method, uint dev, int val, bool write) {
    IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
    byte[] buf = new byte[16]; BitConverter.GetBytes(method).CopyTo(buf,0); BitConverter.GetBytes(write ? 8u : 4u).CopyTo(buf,4);
    BitConverter.GetBytes(dev).CopyTo(buf,8); BitConverter.GetBytes(val).CopyTo(buf,12);
    byte[] o = new byte[16]; uint r;
    DeviceIoControl(h, 0x0022240C, buf, write ? 16u : 12u, o, 16, out r, IntPtr.Zero); CloseHandle(h);
    return BitConverter.ToInt32(o,0);
  }
  public static int Get(uint dev) { return Call(0x53545344u, dev, 0, false); }
  public static int Set(uint dev, int v) { return Call(0x53564544u, dev, v, true); }
}
'@
function Show($l) { "{0}: SPL={1:X} sPPT={2:X} fPPT={3:X}" -f $l, [AtkT]::Get(0x1200A3), [AtkT]::Get(0x1200A0), [AtkT]::Get(0x1200C1) }
Show "before"
"set -> " + [AtkT]::Set(0x1200A3, $Watts) + " " + [AtkT]::Set(0x1200A0, $Watts) + " " + [AtkT]::Set(0x1200C1, $Watts)
Start-Sleep 2; Show "after 2s"
Start-Sleep 8; Show "after 10s"
