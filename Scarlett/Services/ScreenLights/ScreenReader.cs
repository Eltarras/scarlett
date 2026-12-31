using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Scarlett.Services.ScreenLights
{
    /// <summary>What a look at the screen gave.</summary>
    internal enum ScreenLook
    {
        /// <summary>A picture, of the look before this one.</summary>
        Picture,
        /// <summary>Nothing new on screen since, or the last picture isn't ready yet: what was seen still holds.</summary>
        Same,
        /// <summary>The screen can't be read now (the display changes, Windows asks for approval): asked again in a second.</summary>
        Lost,
    }

    /// <summary>
    /// Reads the colours of the display a window is on, for Match the screen in games, with Windows' Desktop Duplication: the
    /// picture the display shows, as Windows has it. Nothing is put into the game, and no picture is kept or leaves the
    /// graphics chip: it shrinks the picture there to 32 by 32 dots, and only those are read, then forgotten.
    /// <para>Made to cost a game next to nothing: a look asks only for what is there (it never waits for a frame), is one
    /// draw of 32 by 32, and the dots are read at the next look, when the graphics chip is long done, so nothing waits for
    /// it either. The desktop's frame is given back at once: while it is held, Windows can't go on to the next.</para>
    /// <para>One thread at a time: whoever opened it. COM by hand, as nothing else in Scarlett draws with Direct3D.</para>
    /// </summary>
    internal sealed unsafe class ScreenReader : IDisposable
    {
        /// <summary>The shrunk picture's size, each way. The panel's picture may lie on its side, so it is square.</summary>
        private const int Size = 32;
        private const long AgainAfterMs = 1000;

        private const uint Fp16 = 10, Bgra8 = 87, Rgba8 = 28;
        private const int WaitTimeout = unchecked((int)0x887A0027), StillDrawing = unchecked((int)0x887A000A);

        private void* _device, _context, _duplication, _vertex, _pixel, _small, _smallTarget, _staging, _sampler, _white, _copy;
        private IntPtr _monitor;
        private ScreenTurn _turn;
        private bool _pending;
        private long _failedAt = long.MinValue / 2;
        private int _failures;

        /// <summary>
        /// Looks at the display <paramref name="window"/> is on. Opens it at the first look and again when the window moves to
        /// another or Windows takes it away (another resolution, full screen begins or ends, the approval prompt).
        /// </summary>
        internal ScreenLook Look(IntPtr window, out SideColours colours)
        {
            colours = default;
            long now = Environment.TickCount64;
            var monitor = MonitorFromWindow(window, 2 /*MONITOR_DEFAULTTONEAREST*/);
            if (_duplication != null && monitor != _monitor) Close();
            if (_duplication == null)
            {
                if (now - _failedAt < AgainAfterMs) return ScreenLook.Lost;
                try
                {
                    Open(monitor);
                    _failures = 0;
                }
                catch (Exception ex)
                {
                    Close();
                    _failedAt = now;
                    // The first of a row only: it is asked again every second.
                    if (_failures++ == 0) DebugLogger.Log($"[ScreenLights] the screen can't be read now: {ex.Message}");
                    return ScreenLook.Lost;
                }
            }
            var result = ScreenLook.Same;
            if (_pending)
            {
                int hr = Read(ref colours);
                if (hr == StillDrawing) return ScreenLook.Same; // a busy graphics chip: no new draw behind the one waiting
                _pending = false;
                if (hr < 0) return Gone(hr, "reading the picture", now);
                result = ScreenLook.Picture;
            }
            int got = Draw();
            return got < 0 && got != WaitTimeout ? Gone(got, "the next picture", now) : result;
        }

        private ScreenLook Gone(int hr, string what, long now)
        {
            DebugLogger.Log($"[ScreenLights] {what}: 0x{hr:X8}; opening the screen again");
            Close();
            _failedAt = now;
            return ScreenLook.Lost;
        }

        /// <summary>Takes the newest frame, if there is one, and has it shrunk. Windows' answer.</summary>
        private int Draw()
        {
            byte* info = stackalloc byte[48]; // DXGI_OUTDUPL_FRAME_INFO: starts with when the picture last changed
            void* resource = null;
            int hr = ((delegate* unmanaged[Stdcall]<void*, uint, void*, void**, int>)Table(_duplication)[8])(_duplication, 0, info, &resource); // AcquireNextFrame
            if (hr < 0) return hr;
            void* texture = null, view = null;
            try
            {
                if (*(long*)info == 0) return hr; // only the mouse pointer moved
                texture = Query(resource, "6f15aaf2-d208-4e89-9ab4-489535d34f9c"); // ID3D11Texture2D
                if (texture == null) return hr;
                view = View(7, texture, required: false);
                if (view == null)
                {
                    // Not every driver lets a shader read the desktop's own texture.
                    uint* about = stackalloc uint[11];
                    ((delegate* unmanaged[Stdcall]<void*, void*, void>)Table(texture)[10])(texture, about); // GetDesc
                    if (_copy == null) _copy = Texture(about[0], about[1], about[4], 0, 8 /*a shader reads it*/, 0);
                    Copy(_copy, texture);
                    view = View(7, _copy, required: true);
                }
                Shrink(view);
                _pending = true;
                return hr;
            }
            finally
            {
                Release(view);
                Release(texture);
                Release(resource);
                ((delegate* unmanaged[Stdcall]<void*, int>)Table(_duplication)[14])(_duplication); // ReleaseFrame
            }
        }

        private void Shrink(void* view)
        {
            void* c = _context;
            void* target = _smallTarget, sampler = _sampler, white = _white, none = null;
            float* viewport = stackalloc float[6] { 0, 0, Size, Size, 0, 1 };
            ((delegate* unmanaged[Stdcall]<void*, uint, void**, void*, void>)Table(c)[33])(c, 1, &target, null); // OMSetRenderTargets
            ((delegate* unmanaged[Stdcall]<void*, uint, void*, void>)Table(c)[44])(c, 1, viewport); // RSSetViewports
            ((delegate* unmanaged[Stdcall]<void*, uint, void>)Table(c)[24])(c, 4); // IASetPrimitiveTopology: triangles
            ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)Table(c)[11])(c, _vertex, null, 0); // VSSetShader
            ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)Table(c)[9])(c, _pixel, null, 0); // PSSetShader
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Table(c)[8])(c, 0, 1, &view); // PSSetShaderResources
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Table(c)[10])(c, 0, 1, &sampler); // PSSetSamplers
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Table(c)[16])(c, 0, 1, &white); // PSSetConstantBuffers
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void>)Table(c)[13])(c, 3, 0); // Draw
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Table(c)[8])(c, 0, 1, &none);
            Copy(_staging, _small);
            ((delegate* unmanaged[Stdcall]<void*, void>)Table(c)[111])(c); // Flush
        }

        /// <summary>The dots drawn at the look before. Windows' answer; <see cref="StillDrawing"/> when they aren't ready.</summary>
        private int Read(ref SideColours colours)
        {
            void** mapped = stackalloc void*[2]; // D3D11_MAPPED_SUBRESOURCE: the data, then the length of a row
            int hr = ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, void*, int>)Table(_context)[14])(_context, _staging, 0, 1 /*read*/, 0x100000 /*don't wait*/, mapped); // Map
            if (hr < 0) return hr;
            int pitch = (int)*(uint*)(mapped + 1);
            colours = ScreenColours.Of(new ReadOnlySpan<byte>(mapped[0], pitch * (Size - 1) + Size * 4), pitch, Size, _turn);
            ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Table(_context)[15])(_context, _staging, 0); // Unmap
            return hr;
        }

        // ── Opening ─────────────────────────────────────────────

        private void Open(IntPtr monitor)
        {
            Find(monitor, out void* adapter, out void* output, out string name);
            try
            {
                void* device = null, context = null;
                // The graphics chip the display hangs on, which on a docked handheld may not be the game's.
                Check(D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20 /*BGRA*/, null, 0, 7, &device, null, &context), "D3D11CreateDevice");
                _device = device;
                _context = context;
                _duplication = Duplicate(output);
            }
            finally
            {
                Release(output);
                Release(adapter);
            }
            _monitor = monitor;
            uint* about = stackalloc uint[9]; // DXGI_OUTDUPL_DESC
            ((delegate* unmanaged[Stdcall]<void*, void*, void>)Table(_duplication)[7])(_duplication, about); // GetDesc
            uint format = about[4];
            _turn = (ScreenTurn)about[7];
            // HDR: the picture is light rather than the usual numbers, and white is as bright as the player set it in Windows.
            float white = format == Fp16 ? SdrWhite(name) : 0;
            _vertex = Shader(VertexCode, vertex: true);
            _pixel = Shader(PixelCode, vertex: false);
            _small = Texture(Size, Size, Rgba8, 0, 0x20 /*drawn to*/, 0);
            _smallTarget = View(9, _small, required: true);
            _staging = Texture(Size, Size, Rgba8, 3 /*staging*/, 0, 0x20000 /*read*/);
            _sampler = Sampler();
            _white = Constant(white);
            DebugLogger.Log($"[ScreenLights] reading {name}: {about[0]}x{about[1]}, {(format == Fp16 ? $"HDR format, white at {white * 80:0} nits" : format == Bgra8 ? "standard" : $"format {format}")}, turn {_turn}");
        }

        /// <summary>The display on this monitor, the graphics chip it hangs on, and Windows' name for it.</summary>
        private static void Find(IntPtr monitor, out void* adapter, out void* output, out string name)
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            void* factory = null;
            Check(CreateDXGIFactory1(&iid, &factory), "CreateDXGIFactory1");
            try
            {
                byte* about = stackalloc byte[96]; // DXGI_OUTPUT_DESC: name (32 characters), rectangle, attached, rotation, monitor
                for (uint a = 0; ; a++)
                {
                    void* chip = null;
                    if (((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Table(factory)[12])(factory, a, &chip) < 0) break; // EnumAdapters1
                    for (uint o = 0; ; o++)
                    {
                        void* display = null;
                        if (((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Table(chip)[7])(chip, o, &display) < 0) break; // EnumOutputs
                        if (((delegate* unmanaged[Stdcall]<void*, void*, int>)Table(display)[7])(display, about) >= 0 // GetDesc
                            && *(IntPtr*)(about + 88) == monitor)
                        {
                            adapter = chip;
                            output = display;
                            name = new string((char*)about);
                            return;
                        }
                        Release(display);
                    }
                    Release(chip);
                }
            }
            finally { Release(factory); }
            throw new InvalidOperationException("the game's display wasn't found");
        }

        private void* Duplicate(void* output)
        {
            void* duplication = null;
            void* newer = Query(output, "80A07424-AB52-42EB-833C-0C42FD282D98"); // IDXGIOutput5
            if (newer != null)
            {
                // HDR as it is where there is any (Windows' own conversion washes it out), and the usual format otherwise.
                uint* formats = stackalloc uint[2] { Fp16, Bgra8 };
                int hr = ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint*, void**, int>)Table(newer)[26])(newer, _device, 0, 2, formats, &duplication); // DuplicateOutput1
                Release(newer);
                if (hr >= 0) return duplication;
                duplication = null;
            }
            void* older = Query(output, "00cddea8-939b-4b83-a340-a685226666cc"); // IDXGIOutput1
            if (older == null) throw new NotSupportedException("Windows can't duplicate this display");
            int result = ((delegate* unmanaged[Stdcall]<void*, void*, void**, int>)Table(older)[22])(older, _device, &duplication); // DuplicateOutput
            Release(older);
            Check(result, "DuplicateOutput");
            return duplication;
        }

        /// <summary>One triangle over the whole target.</summary>
        private const string VertexCode =
            "float4 main(uint i:SV_VertexID):SV_Position{float2 u=float2((i<<1)&2,i&2);return float4(u*float2(2,-2)+float2(-1,1),0,1);}";

        /// <summary>
        /// Each dot is the average of 16 places in its part of the picture (each itself the average of the four pixels around
        /// it), of the whole screen 16,000. white: 0 for the usual format; else how bright white is, in light, which is turned
        /// into the usual numbers, with what is brighter still counting as white.
        /// </summary>
        private const string PixelCode =
            "Texture2D t:register(t0);SamplerState s:register(s0);cbuffer b:register(b0){float white;float3 unused;}" +
            "float4 main(float4 p:SV_Position):SV_Target{float3 c=0;" +
            "[unroll]for(int y=0;y<4;y++)[unroll]for(int x=0;x<4;x++){" +
            "float3 v=t.SampleLevel(s,(p.xy-0.5+(float2(x,y)+0.5)/4)/32,0).rgb;" +
            "c+=white>0?pow(saturate(v/white),1/2.2):v;}" +
            "return float4(c/16,1);}";

        private void* Shader(string source, bool vertex)
        {
            void* code = null, errors = null, shader = null;
            byte[] text = Encoding.ASCII.GetBytes(source), entry = Encoding.ASCII.GetBytes("main\0"), target = Encoding.ASCII.GetBytes(vertex ? "vs_4_0\0" : "ps_4_0\0");
            try
            {
                fixed (byte* t = text, e = entry, p = target)
                    Check(D3DCompile(t, (nuint)text.Length, null, null, null, e, p, 0, 0, &code, &errors), "D3DCompile");
                void* data = ((delegate* unmanaged[Stdcall]<void*, void*>)Table(code)[3])(code); // GetBufferPointer
                nuint size = ((delegate* unmanaged[Stdcall]<void*, nuint>)Table(code)[4])(code); // GetBufferSize
                Check(((delegate* unmanaged[Stdcall]<void*, void*, nuint, void*, void**, int>)Table(_device)[vertex ? 12 : 15])(_device, data, size, null, &shader), "the shader"); // CreateVertexShader, CreatePixelShader
                return shader;
            }
            finally
            {
                Release(errors);
                Release(code);
            }
        }

        private void* Texture(uint width, uint height, uint format, uint usage, uint bind, uint cpu)
        {
            uint* about = stackalloc uint[11] { width, height, 1, 1, format, 1, 0, usage, bind, cpu, 0 };
            void* texture = null;
            Check(((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)Table(_device)[5])(_device, about, null, &texture), "CreateTexture2D");
            return texture;
        }

        /// <summary>A texture as something a shader reads (7) or draws to (9).</summary>
        private void* View(int kind, void* texture, bool required)
        {
            void* view = null;
            int hr = ((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)Table(_device)[kind])(_device, texture, null, &view);
            if (hr >= 0) return view;
            if (required) Check(hr, "the texture's view");
            return null;
        }

        private void* Sampler()
        {
            uint* about = stackalloc uint[13]; // D3D11_SAMPLER_DESC: between four pixels, clamped at the edges
            for (int i = 0; i < 13; i++) about[i] = 0;
            about[0] = 0x14;
            about[1] = about[2] = about[3] = 3;
            about[5] = 1;
            about[6] = 1;
            void* sampler = null;
            Check(((delegate* unmanaged[Stdcall]<void*, void*, void**, int>)Table(_device)[23])(_device, about, &sampler), "CreateSamplerState");
            return sampler;
        }

        private void* Constant(float value)
        {
            float* data = stackalloc float[4] { value, 0, 0, 0 };
            uint* about = stackalloc uint[6] { 16, 0, 4 /*constants*/, 0, 0, 0 }; // D3D11_BUFFER_DESC
            void** first = stackalloc void*[2] { data, null }; // D3D11_SUBRESOURCE_DATA
            void* buffer = null;
            Check(((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)Table(_device)[3])(_device, about, first, &buffer), "CreateBuffer");
            return buffer;
        }

        private void Copy(void* to, void* from) =>
            ((delegate* unmanaged[Stdcall]<void*, void*, void*, void>)Table(_context)[47])(_context, to, from); // CopyResource

        /// <summary>
        /// How bright Windows shows white on this display in HDR (Settings → Display → HDR → SDR content brightness), as
        /// the picture has it: 1 is 80 nits. 2.5 (200 nits) when Windows doesn't say.
        /// </summary>
        private static float SdrWhite(string display)
        {
            const float Usual = 2.5f;
            const int PathSize = 72, ModeSize = 64;
            uint paths = 0, modes = 0;
            if (GetDisplayConfigBufferSizes(2 /*active*/, &paths, &modes) != 0) return Usual;
            byte[] path = new byte[Math.Max(1, paths) * PathSize], mode = new byte[Math.Max(1, modes) * ModeSize];
            fixed (byte* p = path, m = mode)
            {
                if (QueryDisplayConfig(2, &paths, p, &modes, m, null) != 0) return Usual;
                byte* source = stackalloc byte[84]; // DISPLAYCONFIG_SOURCE_DEVICE_NAME: a header (20), then the name
                byte* level = stackalloc byte[24]; // DISPLAYCONFIG_SDR_WHITE_LEVEL: a header, then thousandths of 80 nits
                for (uint i = 0; i < paths; i++)
                {
                    byte* at = p + i * PathSize;
                    Header(source, 1, 84, *(long*)at, *(uint*)(at + 8));
                    if (DisplayConfigGetDeviceInfo(source) != 0 || new string((char*)(source + 20)) != display) continue;
                    Header(level, 11, 24, *(long*)(at + 20), *(uint*)(at + 28));
                    if (DisplayConfigGetDeviceInfo(level) != 0) return Usual;
                    uint thousandths = *(uint*)(level + 20);
                    return thousandths >= 500 ? thousandths / 1000f : Usual;
                }
            }
            return Usual;

            static void Header(byte* to, uint type, uint size, long adapter, uint id)
            {
                new Span<byte>(to, (int)size).Clear();
                *(uint*)to = type;
                *(uint*)(to + 4) = size;
                *(long*)(to + 8) = adapter;
                *(uint*)(to + 16) = id;
            }
        }

        private void Close()
        {
            _pending = false;
            foreach (var used in new[] { (IntPtr)_copy, (IntPtr)_white, (IntPtr)_sampler, (IntPtr)_staging, (IntPtr)_smallTarget, (IntPtr)_small,
                (IntPtr)_pixel, (IntPtr)_vertex, (IntPtr)_duplication, (IntPtr)_context, (IntPtr)_device })
                Release((void*)used);
            _copy = _white = _sampler = _staging = _smallTarget = _small = _pixel = _vertex = _duplication = _context = _device = null;
            _monitor = IntPtr.Zero;
        }

        public void Dispose() => Close();

        // ── COM ─────────────────────────────────────────────────

        private static void** Table(void* com) => *(void***)com;

        private static void Release(void* com)
        {
            if (com != null) ((delegate* unmanaged[Stdcall]<void*, uint>)Table(com)[2])(com);
        }

        private static void* Query(void* com, string iid)
        {
            var id = new Guid(iid);
            void* found = null;
            return ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)Table(com)[0])(com, &id, &found) >= 0 ? found : null;
        }

        private static void Check(int hr, string what)
        {
            if (hr < 0) throw new InvalidOperationException($"{what} 0x{hr:X8}");
        }

        [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(void* adapter, int driver, IntPtr software, uint flags, void* levels, uint levelCount, uint sdk, void** device, void* level, void** context);
        [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(Guid* iid, void** factory);
        [DllImport("d3dcompiler_47.dll")] private static extern int D3DCompile(byte* source, nuint length, void* name, void* defines, void* include, byte* entry, byte* target, uint flags1, uint flags2, void** code, void** errors);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, uint* paths, uint* modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, uint* paths, byte* path, uint* modes, byte* mode, void* topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(byte* request);
    }
}
