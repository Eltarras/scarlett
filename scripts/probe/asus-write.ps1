$src = @'
using System; using System.Runtime.InteropServices;
public static class AtkW {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
  static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
  public static string Set(uint dev, int val) {
    IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
    byte[] args = new byte[8]; BitConverter.GetBytes(dev).CopyTo(args,0); BitConverter.GetBytes(val).CopyTo(args,4);
    byte[] buf = new byte[16]; BitConverter.GetBytes(0x53564544u).CopyTo(buf,0); BitConverter.GetBytes(8u).CopyTo(buf,4); args.CopyTo(buf,8);
    byte[] o = new byte[16]; uint r;
    bool ok = DeviceIoControl(h, 0x0022240C, buf, 16, o, 16, out r, IntPtr.Zero);
    return ok ? ("result " + BitConverter.ToInt32(o,0)) : ("ioctl failed " + Marshal.GetLastWin32Error());
  }
}
'@
Add-Type $src
"SPL 13 W -> " + [AtkW]::Set(0x001200A3, 13)
