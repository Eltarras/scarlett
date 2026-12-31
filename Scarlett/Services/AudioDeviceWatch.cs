using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Says when a sound device comes, goes or becomes the default (a headset connecting, a dock, Windows' own settings)
    /// until it is disposed. Windows is asked for this, and told to stop, off the calling thread.
    /// </summary>
    internal sealed class AudioDeviceWatch : IDisposable
    {
        private readonly object _gate = new();
        private readonly Client _client;
        private IMMDeviceEnumerator? _enumerator;
        private bool _disposed;

        /// <param name="changed">Called on one of Windows' own threads, often several times for one change: it must return at once.</param>
        public AudioDeviceWatch(Action changed)
        {
            _client = new Client(changed);
            _ = Task.Run(Start);
        }

        private void Start()
        {
            lock (_gate)
            {
                if (_disposed) return;
                try
                {
                    var enumerator = (IMMDeviceEnumerator)new AudioOutput.MMDeviceEnumerator();
                    Marshal.ThrowExceptionForHR(enumerator.RegisterEndpointNotificationCallback(_client));
                    _enumerator = enumerator;
                }
                catch (Exception ex) { DebugLogger.Log($"[Audio] changes of device can't be followed: {ex.Message}"); }
            }
        }

        public void Dispose()
        {
            _client.Stop();
            _ = Task.Run(() =>
            {
                lock (_gate)
                {
                    _disposed = true;
                    if (_enumerator is not { } enumerator) return;
                    _enumerator = null;
                    enumerator.UnregisterEndpointNotificationCallback(_client);
                    Marshal.ReleaseComObject(enumerator);
                }
            });
        }

        [ComVisible(true)]
        private sealed class Client : IMMNotificationClient
        {
            private volatile Action? _changed;
            public Client(Action changed) => _changed = changed;
            public void Stop() => _changed = null;

            public int OnDeviceStateChanged(string deviceId, uint state) => Tell();
            public int OnDeviceAdded(string deviceId) => Tell();
            public int OnDeviceRemoved(string deviceId) => Tell();
            public int OnDefaultDeviceChanged(int flow, int role, string? deviceId) => Tell();
            public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;

            private int Tell()
            {
                _changed?.Invoke();
                return 0;
            }
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints();
            void GetDefaultAudioEndpoint();
            void GetDevice();
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? deviceId);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
        }

        [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    }
}
