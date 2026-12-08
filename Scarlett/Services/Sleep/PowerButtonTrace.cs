using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// One event from the kernel's power provider. <paramref name="TimestampQpc"/> is the event's own time stamp and
    /// <paramref name="ArrivedQpc"/> when it reached this process, both on the performance counter
    /// (<see cref="Stopwatch.GetTimestamp"/>). PowerAction is read from 555, Reason from 506 and 507 (null when absent).
    /// </summary>
    internal readonly record struct PowerButtonTraceEvent(ushort Id, byte Version, long TimestampQpc, long ArrivedQpc, uint? PowerAction, uint? Reason);

    /// <summary>
    /// Hears the power button through the kernel's own power events, for the devices whose button is a plain ACPI button
    /// that raw input can't see (the original ROG Ally and the Ally X). A tiny real-time ETW session of its own
    /// (<see cref="DefaultSessionName"/>) with Microsoft-Windows-Kernel-Power enabled behind an event ID filter:
    /// 555 (a power button press Windows was told to do nothing about), 506 and 507 (entering and leaving Modern Standby,
    /// with the reason). Event 557 shares 555's keyword and level and fires about a thousand times a second, which is
    /// why the ID filter is not optional.
    /// Enabling the provider takes administrator rights unless Scarlett's one-time setup gave Performance Log Users the
    /// right and the player is in that group: <see cref="Start"/> then fails with ERROR_ACCESS_DENIED (5), a normal answer.
    /// Events are delivered on a thread of this class (<see cref="Received"/>, <see cref="Ended"/>): callers must hand
    /// them to their own thread. Struct layouts are the 64-bit ones; on a 32-bit process <see cref="Start"/> refuses.
    /// </summary>
    internal sealed unsafe class PowerButtonTrace : IDisposable
    {
        public const string DefaultSessionName = "ScarlettPowerButton";
        public static readonly Guid KernelPower = new("331c3b3a-2005-44c2-ac5e-77220c37d6b4");
        public const ushort PressId = 555, StandbyEnterId = 506, StandbyExitId = 507;
        public static readonly IReadOnlyList<ushort> ButtonEventIds = new[] { PressId, StandbyEnterId, StandbyExitId };

        public const int ErrorAccessDenied = 5, ErrorNotSupported = 50, ErrorAlreadyExists = 183, ErrorInstanceNotFound = 4201;

        /// <summary>
        /// The session. 4 KB buffers, as few as ETW allows, one shared buffer pool rather than one per processor (the
        /// filter lets through a handful of events a day), non-paged memory (a kernel provider can't write to paged
        /// buffers), QPC time stamps, and a session that never makes the provider's writes to other sessions fail.
        /// <see cref="FlushTimerSeconds"/> is ETW's own flush (1 s is its minimum); <see cref="FastFlushMs"/> is how
        /// often <see cref="SetFastFlush"/> asks for a flush while a press must arrive quickly.
        /// <see cref="ExtraLogFileMode"/> exists for experiments only.
        /// </summary>
        public sealed record Settings(
            string SessionName,
            IReadOnlyList<ushort> EventIds,
            uint BufferKb = 4,
            uint MinimumBuffers = 2,
            uint MaximumBuffers = 4,
            uint FlushTimerSeconds = 1,
            int FastFlushMs = 100,
            uint ExtraLogFileMode = 0,
            int DiagnosticEventsPerId = 3);

        public static Settings Default => new(DefaultSessionName, ButtonEventIds);

        /// <summary>An event from the provider, on the trace's own thread.</summary>
        public event Action<PowerButtonTraceEvent>? Received;
        /// <summary>The session stopped delivering (error code of ProcessTrace, and whether <see cref="Stop"/> asked for it). On the trace's thread.</summary>
        public event Action<int, bool>? Ended;

        private const uint WnodeFlagTracedGuid = 0x00020000;
        private const uint RealTimeMode = 0x00000100, NoPerProcessorBuffering = 0x10000000, IndependentSessionMode = 0x08000000;
        private const uint ControlStop = 1, ControlFlush = 3;
        private const uint ProcessTraceModeRealTime = 0x00000100, ProcessTraceModeRawTimestamp = 0x00001000, ProcessTraceModeEventRecord = 0x10000000;
        private const uint ClockQpc = 1;
        private const uint EventControlCodeEnableProvider = 1;
        private const uint EventFilterTypeEventId = 0x80000200;
        private const ulong InvalidProcessTraceHandle = ulong.MaxValue;
        private const int NameChars = 1024;

        private readonly Settings _settings;
        private readonly object _gate = new();
        private readonly Dictionary<ushort, int> _seen = new();
        private ulong _session, _consumer = InvalidProcessTraceHandle;
        private EVENT_TRACE_LOGFILEW* _logfile;
        private char* _loggerName;
        private GCHandle _self;
        private Thread? _thread;
        private Timer? _flushTimer;
        private volatile bool _stopping;
        private bool _started, _fastFlush, _flushFailureLogged;

        public PowerButtonTrace(Settings settings) => _settings = settings;

        public string SessionName => _settings.SessionName;

        /// <summary>
        /// Start the session, enable the provider and start consuming. 0 when running; otherwise the Win32 error and
        /// nothing is left behind (no session, no thread). A session of the same name left by a process that died is
        /// stopped and the start tried once more.
        /// </summary>
        public int Start()
        {
            lock (_gate)
            {
                if (_started) return 0;
                if (LayoutProblem() is string problem)
                {
                    PowerButtonLog.Log($"trace: not available in this process ({problem})");
                    return ErrorNotSupported;
                }
                _stopping = false;
                int error = StartSession();
                if (error == ErrorAlreadyExists)
                {
                    int stopped = StopSessionByName(_settings.SessionName);
                    PowerButtonLog.Log($"trace: a session '{_settings.SessionName}' was left behind; stopping it ({stopped}) and starting again");
                    error = StartSession();
                }
                if (error != 0) return error;

                error = EnableProvider();
                if (error == 0) error = OpenConsumer();
                if (error != 0)
                {
                    StopSessionHandle();
                    FreeConsumer();
                    return error;
                }
                _started = true;
                _thread = new Thread(Consume) { IsBackground = true, Name = "Power button trace" };
                _thread.Start();
                return 0;
            }
        }

        /// <summary>Stop the session and wait (bounded) for the consumer thread. Safe to call more than once.</summary>
        public void Stop()
        {
            Thread? thread;
            lock (_gate)
            {
                if (!_started) return;
                _stopping = true;
                _flushTimer?.Dispose();
                _flushTimer = null;
                _fastFlush = false;
                StopSessionHandle();
                thread = _thread;
            }
            if (thread != null && thread != Thread.CurrentThread && !thread.Join(2000))
            {
                // ProcessTrace should have returned when the session stopped; closing the consumer makes it.
                lock (_gate) if (_consumer != InvalidProcessTraceHandle) CloseTrace(_consumer);
                thread.Join(1000);
            }
        }

        public void Dispose() => Stop();

        /// <summary>
        /// While a press must arrive within ~100 ms: ask ETW to flush every <see cref="Settings.FastFlushMs"/>. ETW's own
        /// flush timer can't go below a second (EVENT_TRACE_PROPERTIES.FlushTimer is documented in seconds).
        /// </summary>
        public void SetFastFlush(bool on)
        {
            lock (_gate)
            {
                if (!_started || _stopping || on == _fastFlush) return;
                _fastFlush = on;
                if (on) _flushTimer = new Timer(_ => Flush(), null, 0, _settings.FastFlushMs);
                else
                {
                    _flushTimer?.Dispose();
                    _flushTimer = null;
                }
            }
        }

        /// <summary>Stop a session of this name, whoever started it. 0, or the Win32 error (4201: there was none).</summary>
        public static int StopSessionByName(string name)
        {
            var buffer = NewProperties(out var props);
            try { return (int)ControlTraceW(0, name, props, ControlStop); }
            finally { NativeMemory.Free(buffer); }
        }

        // ── Session ───────────────────────────────────────────────────────

        private int StartSession()
        {
            var buffer = NewProperties(out var props);
            try
            {
                props->Wnode.ClientContext = ClockQpc;
                props->BufferSize = _settings.BufferKb;
                props->MinimumBuffers = _settings.MinimumBuffers;
                props->MaximumBuffers = _settings.MaximumBuffers;
                props->LogFileMode = RealTimeMode | NoPerProcessorBuffering | IndependentSessionMode | _settings.ExtraLogFileMode;
                props->FlushTimer = _settings.FlushTimerSeconds;
                ulong handle;
                int error = (int)StartTraceW(&handle, _settings.SessionName, props);
                if (error == 0) _session = handle;
                return error;
            }
            finally { NativeMemory.Free(buffer); }
        }

        private int EnableProvider()
        {
            var ids = _settings.EventIds;
            // EVENT_FILTER_EVENT_ID: BOOLEAN FilterIn, UCHAR Reserved, USHORT Count, USHORT Events[Count].
            int size = 4 + 2 * ids.Count;
            byte* filter = stackalloc byte[size];
            filter[0] = 1; // FilterIn: only these IDs
            filter[1] = 0;
            *(ushort*)(filter + 2) = (ushort)ids.Count;
            for (int i = 0; i < ids.Count; i++) *(ushort*)(filter + 4 + 2 * i) = ids[i];
            var descriptor = new EVENT_FILTER_DESCRIPTOR { Ptr = (ulong)filter, Size = (uint)size, Type = EventFilterTypeEventId };
            var parameters = new ENABLE_TRACE_PARAMETERS { Version = 2, EnableFilterDesc = &descriptor, FilterDescCount = 1 };
            var provider = KernelPower;
            // Every keyword and level: the three events have different keywords, and the ID filter does the choosing.
            return (int)EnableTraceEx2(_session, &provider, EventControlCodeEnableProvider, 5, 0, 0, 0, &parameters);
        }

        private int OpenConsumer()
        {
            _loggerName = (char*)NativeMemory.AllocZeroed((nuint)((_settings.SessionName.Length + 1) * sizeof(char)));
            _settings.SessionName.AsSpan().CopyTo(new Span<char>(_loggerName, _settings.SessionName.Length));
            _logfile = (EVENT_TRACE_LOGFILEW*)NativeMemory.AllocZeroed((nuint)sizeof(EVENT_TRACE_LOGFILEW));
            _self = GCHandle.Alloc(this);
            _logfile->LoggerName = (IntPtr)_loggerName;
            _logfile->ProcessTraceMode = ProcessTraceModeRealTime | ProcessTraceModeEventRecord | ProcessTraceModeRawTimestamp;
            _logfile->EventRecordCallback = (IntPtr)(delegate* unmanaged<EVENT_RECORD*, void>)&OnEventRecord;
            _logfile->Context = GCHandle.ToIntPtr(_self);
            ulong consumer = OpenTraceW(_logfile);
            if (consumer == InvalidProcessTraceHandle) return Marshal.GetLastPInvokeError() is int e && e != 0 ? e : 1;
            _consumer = consumer;
            return 0;
        }

        private void FreeConsumer()
        {
            if (_self.IsAllocated) _self.Free();
            if (_logfile != null) { NativeMemory.Free(_logfile); _logfile = null; }
            if (_loggerName != null) { NativeMemory.Free(_loggerName); _loggerName = null; }
        }

        private void StopSessionHandle()
        {
            if (_session == 0) return;
            var buffer = NewProperties(out var props);
            try
            {
                int result = (int)ControlTraceW(_session, null, props, ControlStop);
                if (result != 0 && result != ErrorInstanceNotFound) PowerButtonLog.Log($"trace: stopping the session failed ({result})");
            }
            finally { NativeMemory.Free(buffer); }
            _session = 0;
        }

        private void Flush()
        {
            lock (_gate)
            {
                if (!_fastFlush || _session == 0) return;
                var buffer = NewProperties(out var props);
                try
                {
                    int result = (int)ControlTraceW(_session, null, props, ControlFlush);
                    if (result != 0 && !_flushFailureLogged)
                    {
                        _flushFailureLogged = true;
                        PowerButtonLog.Log($"trace: flushing failed ({result}); presses arrive within ETW's own second instead");
                    }
                }
                finally { NativeMemory.Free(buffer); }
            }
        }

        /// <summary>EVENT_TRACE_PROPERTIES followed by room for the session and log file names, zeroed. Free with NativeMemory.Free.</summary>
        private static void* NewProperties(out EVENT_TRACE_PROPERTIES* props)
        {
            int size = sizeof(EVENT_TRACE_PROPERTIES) + 2 * NameChars * sizeof(char);
            void* buffer = NativeMemory.AllocZeroed((nuint)size);
            props = (EVENT_TRACE_PROPERTIES*)buffer;
            props->Wnode.BufferSize = (uint)size;
            props->Wnode.Flags = WnodeFlagTracedGuid;
            props->LoggerNameOffset = (uint)sizeof(EVENT_TRACE_PROPERTIES);
            props->LogFileNameOffset = (uint)(sizeof(EVENT_TRACE_PROPERTIES) + NameChars * sizeof(char));
            return buffer;
        }

        // ── Consuming ─────────────────────────────────────────────────────

        private void Consume()
        {
            int result;
            ulong consumer = _consumer;
            try { result = (int)ProcessTrace(&consumer, 1, null, null); }
            catch (Exception ex) { PowerButtonLog.Log($"trace: ProcessTrace threw {ex.Message}"); result = -1; }
            bool expected;
            lock (_gate)
            {
                expected = _stopping;
                if (_consumer != InvalidProcessTraceHandle) CloseTrace(_consumer);
                _consumer = InvalidProcessTraceHandle;
                _flushTimer?.Dispose();
                _flushTimer = null;
                _fastFlush = false;
                // Ended on its own (stopped from outside, or failed): don't leave the session behind.
                if (!expected) StopSessionHandle();
                FreeConsumer();
                _started = false;
            }
            try { Ended?.Invoke(result, expected); }
            catch (Exception ex) { PowerButtonLog.Log($"trace: end handler failed: {ex.Message}"); }
        }

        [UnmanagedCallersOnly]
        private static void OnEventRecord(EVENT_RECORD* record)
        {
            try
            {
                long arrived = Stopwatch.GetTimestamp();
                if (record == null || record->UserContext == IntPtr.Zero) return;
                if (GCHandle.FromIntPtr(record->UserContext).Target is PowerButtonTrace trace) trace.OnEvent(record, arrived);
            }
            catch { /* nothing may escape into ETW */ }
        }

        private void OnEvent(EVENT_RECORD* record, long arrived)
        {
            if (record->EventHeader.ProviderId != KernelPower) return; // e.g. the session's own header event
            ushort id = record->EventHeader.EventDescriptor.Id;
            byte version = record->EventHeader.EventDescriptor.Version;
            uint? powerAction = id == PressId ? ReadUInt(record, "PowerAction") : null;
            uint? reason = id is StandbyEnterId or StandbyExitId ? ReadUInt(record, "Reason") : null;

            int seen;
            lock (_seen)
            {
                _seen.TryGetValue(id, out seen);
                _seen[id] = seen + 1;
            }
            // A press whose power action couldn't be read gives the button back: always log what it carried.
            if (seen < _settings.DiagnosticEventsPerId || (id == PressId && powerAction == null)) LogEvent(record, arrived);

            try { Received?.Invoke(new PowerButtonTraceEvent(id, version, record->EventHeader.TimeStamp, arrived, powerAction, reason)); }
            catch (Exception ex) { PowerButtonLog.Log($"trace: event handler failed: {ex.Message}"); }
        }

        /// <summary>For a player's log: the raw payload and the decoded properties of the first few events of each ID.</summary>
        private static void LogEvent(EVENT_RECORD* record, long arrived)
        {
            var header = record->EventHeader;
            var payload = new ReadOnlySpan<byte>((void*)record->UserData, record->UserDataLength);
            double latencyMs = (arrived - header.TimeStamp) * 1000.0 / Stopwatch.Frequency;
            PowerButtonLog.Log($"trace: event {header.EventDescriptor.Id} v{header.EventDescriptor.Version} level {header.EventDescriptor.Level} keywords 0x{header.EventDescriptor.Keyword:X} " +
                $"arrived after {latencyMs.ToString("0.0", CultureInfo.InvariantCulture)} ms, payload {Convert.ToHexString(payload)}; {Describe(record)}");
        }

        // ── Properties (TDH) ──────────────────────────────────────────────

        /// <summary>An unsigned property up to 4 bytes, by name; null when the event doesn't have it.</summary>
        private static uint? ReadUInt(EVENT_RECORD* record, string name)
        {
            var value = ReadProperty(record, name);
            if (value == null) return null;
            return value.Length switch
            {
                1 => value[0],
                2 => BitConverter.ToUInt16(value),
                4 => BitConverter.ToUInt32(value),
                8 when BitConverter.ToUInt64(value) <= uint.MaxValue => (uint)BitConverter.ToUInt64(value),
                _ => null,
            };
        }

        private static byte[]? ReadProperty(EVENT_RECORD* record, string name)
        {
            fixed (char* namePtr = name)
            {
                var descriptor = new PROPERTY_DATA_DESCRIPTOR { PropertyName = (ulong)namePtr, ArrayIndex = uint.MaxValue };
                if (TdhGetPropertySize(record, 0, IntPtr.Zero, 1, &descriptor, out uint size) != 0 || size == 0 || size > 4096) return null;
                var value = new byte[size];
                fixed (byte* buffer = value)
                    if (TdhGetProperty(record, 0, IntPtr.Zero, 1, &descriptor, size, buffer) != 0) return null;
                return value;
            }
        }

        /// <summary>"Name=value, …" for the event's top-level properties, from its manifest. Diagnostics only.</summary>
        internal static string Describe(EVENT_RECORD* record)
        {
            try
            {
                uint size = 0;
                uint status = TdhGetEventInformation(record, 0, IntPtr.Zero, null, ref size);
                if (status != 122 /*ERROR_INSUFFICIENT_BUFFER*/ || size == 0) return $"no schema ({status})";
                var info = new byte[size];
                fixed (byte* p = info)
                {
                    status = TdhGetEventInformation(record, 0, IntPtr.Zero, p, ref size);
                    if (status != 0) return $"no schema ({status})";
                    // TRACE_EVENT_INFO: TopLevelPropertyCount at 104, EVENT_PROPERTY_INFO[] (24 bytes each) at 112.
                    uint count = *(uint*)(p + 104);
                    var parts = new List<string>();
                    for (uint i = 0; i < count && 112 + (i + 1) * 24 <= size; i++)
                    {
                        byte* property = p + 112 + i * 24;
                        uint flags = *(uint*)property, nameOffset = *(uint*)(property + 4);
                        ushort inType = *(ushort*)(property + 8);
                        if (nameOffset == 0 || nameOffset >= size) continue;
                        string name = new((char*)(p + nameOffset));
                        if ((flags & 1) != 0) { parts.Add($"{name}=(struct)"); continue; }
                        var value = ReadProperty(record, name);
                        parts.Add($"{name}={Format(value, inType)}");
                    }
                    return string.Join(", ", parts);
                }
            }
            catch (Exception ex) { return $"undecoded ({ex.Message})"; }
        }

        private static string Format(byte[]? value, ushort inType)
        {
            if (value == null) return "?";
            if (inType == 1 /*TDH_INTYPE_UNICODESTRING*/) return "\"" + Encoding.Unicode.GetString(value).TrimEnd('\0') + "\"";
            if (inType == 13 /*TDH_INTYPE_BOOLEAN*/ && value.Length == 4) return BitConverter.ToUInt32(value) != 0 ? "True" : "False";
            return value.Length switch
            {
                1 => value[0].ToString(CultureInfo.InvariantCulture),
                2 => BitConverter.ToUInt16(value).ToString(CultureInfo.InvariantCulture),
                4 => BitConverter.ToUInt32(value).ToString(CultureInfo.InvariantCulture),
                8 => BitConverter.ToUInt64(value).ToString(CultureInfo.InvariantCulture),
                _ => "0x" + Convert.ToHexString(value),
            };
        }

        /// <summary>Null when the structs below match the 64-bit Windows layouts this class was written against.</summary>
        internal static string? LayoutProblem()
        {
            if (IntPtr.Size != 8) return "32-bit process";
            if (sizeof(EVENT_TRACE_PROPERTIES) != 120) return $"EVENT_TRACE_PROPERTIES is {sizeof(EVENT_TRACE_PROPERTIES)} bytes";
            if (sizeof(EVENT_TRACE_LOGFILEW) != 448) return $"EVENT_TRACE_LOGFILEW is {sizeof(EVENT_TRACE_LOGFILEW)} bytes";
            if (sizeof(EVENT_RECORD) != 112) return $"EVENT_RECORD is {sizeof(EVENT_RECORD)} bytes";
            if (sizeof(ENABLE_TRACE_PARAMETERS) != 48) return $"ENABLE_TRACE_PARAMETERS is {sizeof(ENABLE_TRACE_PARAMETERS)} bytes";
            if (Marshal.OffsetOf<EVENT_TRACE_LOGFILEW>(nameof(EVENT_TRACE_LOGFILEW.Context)) != 440) return "EVENT_TRACE_LOGFILEW.Context misplaced";
            if (Marshal.OffsetOf<EVENT_RECORD>(nameof(EVENT_RECORD.UserContext)) != 104) return "EVENT_RECORD.UserContext misplaced";
            return null;
        }

        // ── Win32 (evntrace.h, evntcons.h, evntprov.h, tdh.h; 64-bit layouts) ──

        [StructLayout(LayoutKind.Sequential)]
        private struct WNODE_HEADER
        {
            public uint BufferSize, ProviderId;
            public ulong HistoricalContext;
            public long TimeStamp; // union with KernelHandle
            public Guid Guid;
            public uint ClientContext, Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_PROPERTIES
        {
            public WNODE_HEADER Wnode;
            public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags;
            public int AgeLimit;
            public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
            public IntPtr LoggerThreadId;
            public uint LogFileNameOffset, LoggerNameOffset;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_FILTER_DESCRIPTOR
        {
            public ulong Ptr;
            public uint Size, Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ENABLE_TRACE_PARAMETERS
        {
            public uint Version, EnableProperty, ControlFlags;
            public Guid SourceId;
            public EVENT_FILTER_DESCRIPTOR* EnableFilterDesc;
            public uint FilterDescCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_HEADER
        {
            public ushort Size, FieldTypeFlags;
            public uint Version, ThreadId, ProcessId;
            public long TimeStamp;
            public Guid Guid;
            public ulong ProcessorTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE
        {
            public EVENT_TRACE_HEADER Header;
            public uint InstanceId, ParentInstanceId;
            public Guid ParentGuid;
            public IntPtr MofData;
            public uint MofLength, ClientContext;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TRACE_LOGFILE_HEADER
        {
            public uint BufferSize, Version, ProviderVersion, NumberOfProcessors;
            public long EndTime;
            public uint TimerResolution, MaximumFileSize, LogFileMode, BuffersWritten;
            public Guid LogInstanceGuid;
            public IntPtr LoggerName, LogFileName;
            public fixed byte TimeZone[172]; // TIME_ZONE_INFORMATION
            public long BootTime, PerfFreq, StartTime;
            public uint ReservedFlags, BuffersLost;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_LOGFILEW
        {
            public IntPtr LogFileName, LoggerName;
            public long CurrentTime;
            public uint BuffersRead, ProcessTraceMode;
            public EVENT_TRACE CurrentEvent;
            public TRACE_LOGFILE_HEADER LogfileHeader;
            public IntPtr BufferCallback;
            public uint BufferSize, Filled, EventsLost;
            public IntPtr EventRecordCallback;
            public uint IsKernelTrace;
            public IntPtr Context;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct EVENT_DESCRIPTOR
        {
            public ushort Id;
            public byte Version, Channel, Level, Opcode;
            public ushort Task;
            public ulong Keyword;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct EVENT_HEADER
        {
            public ushort Size, HeaderType, Flags, EventProperty;
            public uint ThreadId, ProcessId;
            public long TimeStamp;
            public Guid ProviderId;
            public EVENT_DESCRIPTOR EventDescriptor;
            public ulong ProcessorTime;
            public Guid ActivityId;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct EVENT_RECORD
        {
            public EVENT_HEADER EventHeader;
            public byte ProcessorNumber, Alignment;
            public ushort LoggerId;
            public ushort ExtendedDataCount, UserDataLength;
            public IntPtr ExtendedData, UserData, UserContext;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTY_DATA_DESCRIPTOR
        {
            public ulong PropertyName;
            public uint ArrayIndex, Reserved;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint StartTraceW(ulong* handle, string name, EVENT_TRACE_PROPERTIES* properties);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint ControlTraceW(ulong handle, string? name, EVENT_TRACE_PROPERTIES* properties, uint code);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        private static extern uint EnableTraceEx2(ulong handle, Guid* provider, uint code, byte level, ulong matchAny, ulong matchAll, uint timeout, ENABLE_TRACE_PARAMETERS* parameters);
        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern ulong OpenTraceW(EVENT_TRACE_LOGFILEW* logfile);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        private static extern uint ProcessTrace(ulong* handles, uint count, long* start, long* end);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        private static extern uint CloseTrace(ulong handle);
        [DllImport("tdh.dll", ExactSpelling = true)]
        private static extern uint TdhGetPropertySize(EVENT_RECORD* record, uint contextCount, IntPtr context, uint descriptorCount, PROPERTY_DATA_DESCRIPTOR* descriptors, out uint size);
        [DllImport("tdh.dll", ExactSpelling = true)]
        private static extern uint TdhGetProperty(EVENT_RECORD* record, uint contextCount, IntPtr context, uint descriptorCount, PROPERTY_DATA_DESCRIPTOR* descriptors, uint bufferSize, byte* buffer);
        [DllImport("tdh.dll", ExactSpelling = true)]
        private static extern uint TdhGetEventInformation(EVENT_RECORD* record, uint contextCount, IntPtr context, byte* buffer, ref uint size);
    }
}
