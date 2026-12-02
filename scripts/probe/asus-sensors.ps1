Add-Type @'
using System; using System.Runtime.InteropServices;
public static class AtkS {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
  static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  public static int Get(uint dev) {
    IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
    byte[] buf = new byte[12]; BitConverter.GetBytes(0x53545344u).CopyTo(buf,0); BitConverter.GetBytes(4u).CopyTo(buf,4); BitConverter.GetBytes(dev).CopyTo(buf,8);
    byte[] o = new byte[16]; uint r; DeviceIoControl(h, 0x0022240C, buf, 12, o, 16, out r, IntPtr.Zero); CloseHandle(h);
    return BitConverter.ToInt32(o,0);
  }
}
'@
foreach ($d in @(@('CPU fan',0x00110013),@('GPU fan',0x00110014),@('CPU temp',0x00120094),@('GPU temp',0x00120097),@('Charge limit',0x00120057),@('Mode',0x00120075))) {
  $v = [AtkS]::Get($d[1]); "{0,-13} 0x{1:X8} -> 0x{2:X8} ({2})" -f $d[0], $d[1], $v
}
'--- energy meter:'; (Get-Counter -ListSet 'Energy Meter' -ErrorAction SilentlyContinue).PathsWithInstances | Select-Object -First 3
(Get-Counter '\Energy Meter(*)\Power' -ErrorAction SilentlyContinue).CounterSamples | Where-Object { $_.InstanceName -match 'apu|socket|cpu power|gpu power' } | ForEach-Object { "{0} = {1:N1} W" -f $_.InstanceName, ($_.CookedValue/1000) }
'--- gpu:'; ((Get-Counter '\GPU Engine(*engtype_3D)\Utilization Percentage' -ErrorAction SilentlyContinue).CounterSamples | Measure-Object CookedValue -Sum).Sum
