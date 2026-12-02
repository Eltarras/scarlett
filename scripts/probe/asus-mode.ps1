param([int]$Mode)
$src = @'
using System; using System.Runtime.InteropServices;
public static class AtkM {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
  static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
  public static int Set(uint dev, int val) {
    IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
    byte[] buf = new byte[16]; BitConverter.GetBytes(0x53564544u).CopyTo(buf,0); BitConverter.GetBytes(8u).CopyTo(buf,4);
    BitConverter.GetBytes(dev).CopyTo(buf,8); BitConverter.GetBytes(val).CopyTo(buf,12);
    byte[] o = new byte[16]; uint r;
    DeviceIoControl(h, 0x0022240C, buf, 16, o, 16, out r, IntPtr.Zero);
    return BitConverter.ToInt32(o,0);
  }
}
'@
Add-Type $src
"before: " + ((Get-ItemProperty "HKLM:\SOFTWARE\ASUS\Armoury Crate Service\ThrottlePlugin\ROG ATKStatus") | ForEach-Object { "OnAC=$($_.ThrottleModeOnAC) OnDC=$($_.ThrottleModeOnDC)" }) + " plan=" + ((powercfg /getactivescheme) -replace '.*\((.*)\).*','$1')
"set 0x00120075 = $Mode -> " + [AtkM]::Set(0x00120075, $Mode)
Start-Sleep 3
"after:  " + ((Get-ItemProperty "HKLM:\SOFTWARE\ASUS\Armoury Crate Service\ThrottlePlugin\ROG ATKStatus") | ForEach-Object { "OnAC=$($_.ThrottleModeOnAC) OnDC=$($_.ThrottleModeOnDC)" }) + " plan=" + ((powercfg /getactivescheme) -replace '.*\((.*)\).*','$1')
