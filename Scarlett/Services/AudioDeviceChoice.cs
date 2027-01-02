using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>What a sound device is to its user, for its icon.</summary>
    internal enum AudioDeviceKind { Speakers, Headphones, Screen }

    /// <summary>One output or input as Windows names it.</summary>
    internal sealed record AudioDevice(string Id, string Name, AudioDeviceKind Kind = AudioDeviceKind.Speakers)
    {
        /// <summary>The kind for Windows' form factor of an endpoint (EndpointFormFactor in mmdeviceapi.h).</summary>
        public static AudioDeviceKind KindOf(uint formFactor) => formFactor switch
        {
            3 or 5 or 6 => AudioDeviceKind.Headphones, // Headphones, Headset, Handset
            9 => AudioDeviceKind.Screen,               // DigitalAudioDisplayDevice: a TV or monitor over HDMI or DisplayPort
            _ => AudioDeviceKind.Speakers,
        };
    }

    /// <summary>
    /// The outputs, or the inputs, and the one in use: what Quick access' list and the living room's Quick settings rows
    /// show and switch. Windows is asked and told off the UI thread, one thing at a time. A device chosen shows as the one
    /// in use at once, so the next press steps on from it; of several chosen quickly only the last still waiting goes out,
    /// and always last, so the sound can't end up on one passed on the way. After a switch, and whenever
    /// <see cref="Refresh"/> is called, what Windows says takes over. Free of XAML and Windows, so it is tested.
    /// </summary>
    internal sealed class AudioDeviceChoice
    {
        private readonly object _gate = new();
        private readonly Func<(IReadOnlyList<AudioDevice> Devices, string? Current)> _read;
        private readonly Action<string> _select;
        private readonly Action<Action> _run;
        private IReadOnlyList<AudioDevice> _devices = Array.Empty<AudioDevice>();
        private string? _current;   // as Windows last said
        private string? _wanted;    // chosen here, until Windows has been asked again after the switch
        private string? _toSend;    // chosen, and not given to Windows yet
        private bool _readAsked, _running, _known;

        /// <param name="read">The devices that can be used now and the default one's ID.</param>
        /// <param name="select">Makes a device the default; returns once it is, throws when it can't be.</param>
        /// <param name="run">Runs the work off the calling thread; null for the thread pool (the tests run it themselves).</param>
        public AudioDeviceChoice(Func<(IReadOnlyList<AudioDevice> Devices, string? Current)> read, Action<string> select, Action<Action>? run = null)
        {
            _read = read;
            _select = select;
            _run = run ?? (work => _ = Task.Run(work));
        }

        /// <summary>The devices or the one in use may have changed. Raised on whichever thread found out.</summary>
        public event Action? Changed;

        /// <summary>Windows refused the device chosen last. Not on the UI thread.</summary>
        public event Action<Exception>? Failed;

        /// <summary>Windows has been asked at least once: an empty list means there is no device.</summary>
        public bool Known { get { lock (_gate) return _known; } }

        public IReadOnlyList<AudioDevice> Devices { get { lock (_gate) return _devices; } }

        /// <summary>The device in use, or the one being switched to; null when there is none.</summary>
        public AudioDevice? Current
        {
            get
            {
                lock (_gate)
                {
                    string? id = _wanted ?? _current;
                    return _devices.FirstOrDefault(d => d.Id == id);
                }
            }
        }

        /// <summary>Use this device. Nothing happens when it is in use already, or has gone.</summary>
        public void Choose(string id)
        {
            bool start;
            lock (_gate)
            {
                if (id == (_wanted ?? _current) || _devices.All(d => d.Id != id)) return;
                _wanted = _toSend = id;
                start = !_running;
                _running = true;
            }
            Changed?.Invoke();
            if (start) _run(Work);
        }

        /// <summary>Ask Windows again: a device came or went, or something else changed the default.</summary>
        public void Refresh()
        {
            lock (_gate)
            {
                _readAsked = true;
                if (_running) return;
                _running = true;
            }
            _run(Work);
        }

        private void Work()
        {
            while (true)
            {
                string? send;
                lock (_gate)
                {
                    send = _toSend;
                    _toSend = null;
                    if (send == null)
                    {
                        if (!_readAsked)
                        {
                            _running = false;
                            return;
                        }
                        _readAsked = false;
                    }
                }
                if (send != null) Send(send);
                else Read();
            }
        }

        private void Send(string id)
        {
            Exception? failed = null;
            try { _select(id); }
            catch (Exception ex) { failed = ex; }
            lock (_gate)
            {
                _readAsked = true;
                if (_toSend != null) failed = null; // another was chosen meanwhile: that one counts
            }
            if (failed != null) Failed?.Invoke(failed);
        }

        private void Read()
        {
            try
            {
                var (devices, current) = _read();
                lock (_gate)
                {
                    _devices = devices;
                    _current = current;
                    _known = true;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Audio] the devices could not be read: {ex.Message}"); }
            lock (_gate)
                if (_toSend == null) _wanted = null; // otherwise one was chosen while Windows was asked, and still goes out
            Changed?.Invoke();
        }
    }
}
