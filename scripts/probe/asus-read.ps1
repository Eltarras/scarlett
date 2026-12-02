# Probe: read ASUS ACPI values through \\.\ATKACPI (same calls Armoury Crate / G-Helper use).
$src = @'
using System; using System.Runtime.InteropServices;
public static class Atk {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
  static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
  public static string Read(uint dev) {
    IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
    if (h == new IntPtr(-1)) return "open failed " + Marshal.GetLastWin32Error();
    byte[] args = BitConverter.GetBytes(dev);
    byte[] buf = new byte[8 + args.Length];
    BitConverter.GetBytes(0x53545344u).CopyTo(buf, 0); BitConverter.GetBytes((uint)args.Length).CopyTo(buf, 4); args.CopyTo(buf, 8);
    byte[] o = new byte[16]; uint r;
    bool ok = DeviceIoControl(h, 0x0022240C, buf, (uint)buf.Length, o, 16, out r, IntPtr.Zero);
    return ok ? ("0x" + BitConverter.ToInt32(o, 0).ToString("X8")) : ("ioctl failed " + Marshal.GetLastWin32Error());
  }
}
'@
Add-Type $src
$elev = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
"elevated=$elev"
foreach ($p in @(@("PerfMode75",0x00120075),@("PerfMode57",0x00120057),@("PerfMode98",0x00120098))) {
  "{0,-16} {1}" -f $p[0], [Atk]::Read([uint32]$p[1])
}
