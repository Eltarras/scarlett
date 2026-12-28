using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Enhanced trackpad's ears and hand: reads the trackpad's own reports and Windows' pointer movement (raw input), asks
    /// <see cref="TrackpadStartRules"/> what Windows is leaving out, and moves the pointer by that. Reading takes nothing
    /// away from Windows. A thread and a window of its own, so both arrive in one queue in the order they happened, and a
    /// busy UI doesn't hold the pointer up. While it is off (<see cref="Set"/>) nothing is registered and the thread sleeps.
    /// Raw input gives the mouse to one window per process, so while this is on it hands movement over Scarlett on to
    /// <see cref="RawMouse"/>, which counts what is sent here as the finger's: it is.
    /// The same reports go to <see cref="PalmWatch"/>, which only counts; for that alone the mouse is left where it is.
    /// Over Scarlett's screens and other programs the pointer is put in its new place (SetCursorPos, which no program gets an
    /// event for), while <see cref="TrackpadPlaceRules"/> allows it. Only in a game is movement sent. With anti-cheat running
    /// behind Scarlett, reading is registered for while Scarlett is in front only, so nothing arrives over anything else.
    /// Trackball mode, on the same thread, is in TrackpadStartInput.Glide.cs.
    /// </summary>
    internal static partial class TrackpadStartInput
    {
        /// <summary>The extra information of what is sent here, to tell it from Windows' own movement, which has no device either.</summary>
        internal const uint Mark = 0x5CA21E77;
        /// <summary>How long the touchpad's settings are kept before a new touch reads them again.</summary>
        private const long SettingsMs = 2000;

        /// <summary>Whether a trackpad with these USB numbers is read.</summary>
        internal static Func<uint, uint, bool> Accepts = TrackpadStartGate.IsPad;
        /// <summary>Movement heard while <see cref="ScarlettInFront"/>: steps, or that it was a place. This thread.</summary>
        internal static Action<int, int, bool>? MouseHeard;
        /// <summary>The mouse was asked for but Windows refused, or was given back. This thread.</summary>
        internal static Action? MouseLeft;
        /// <summary>One of Scarlett's windows is in front: set by whoever switches this on.</summary>
        internal static volatile bool ScarlettInFront;

        /// <summary>The pointer is hidden and parked over Scarlett: what the finger did is then only passed on (<see cref="MouseHeard"/>). Any thread.</summary>
        internal static Func<bool>? PointerHidden;
        /// <summary>A finger landed. Whether its movement has to wait for the next <see cref="Set"/> or <see cref="Looked"/>. On this thread.</summary>
        internal static Func<bool>? Landed;
        /// <summary>Movement that waited longer than this is dropped: the pointer would jump well after the finger did.</summary>
        private const double WaitMs = 250;

        /// <summary>What placing the pointer goes by; without it nothing is placed. Any thread.</summary>
        /// <param name="Ticket"><see cref="Ticket"/> from before it was looked at what is near.</param>
        /// <param name="Window">The window that was in front then: over another one nothing is placed, unless it is one of Scarlett's.</param>
        /// <param name="IsScreen">A window is one of Scarlett's own screens.</param>
        /// <param name="StillSuspended">With <see cref="TrackpadPlaceNear.Suspended"/>: look again whether every game with anti-cheat is. Takes a while; not on this thread.</param>
        /// <param name="IsSuspended">A process belongs to a suspended game.</param>
        /// <param name="Lost">A look no longer found them suspended: nothing is placed over other programs any more.</param>
        internal sealed record PlaceLeave(int Ticket, IntPtr Window, TrackpadPlaceNear Near, Func<IntPtr, bool> IsScreen,
            Func<bool>? StillSuspended = null, Func<uint, bool>? IsSuspended = null, Action? Lost = null);

        private const uint WmInput = 0x00FF, WmDeviceChange = 0x00FE, WmQuit = 0x0012, WmSet = 0x8001, WmLooked = 0x8002;
        private static readonly object Gate = new();
        private static Thread? _thread;
        private static IntPtr _window;
        private static volatile bool _count, _quit, _inGame, _asking;
        private static volatile TrackpadWay _wanted;
        private static bool _wantedEverywhere;
        private static string _wantedWhere = "";

        // Held while the pointer is placed, so that once LettingGo has returned, no more of it comes.
        private static readonly object PlaceGate = new();
        private static PlaceLeave? _leave;
        private static int _ticket;
        private static double? _confirmedAt;
        private static bool _looking;

        // This thread's only.
        private static WndProc? _proc;
        private static bool _registered, _everywhere, _padEverywhere;
        private static TrackpadWay _way;
        private static string _where = "";
        private static bool Active => _way != TrackpadWay.Off;
        private static readonly TrackpadStartRules Rules = new();
        private static readonly TrackpadPlaceCurve Curve = new();
        private static int _waitX, _waitY, _waitStepsX, _waitStepsY; // to be placed or sent, once a look has answered
        private static double? _waitsSince;
        private static bool _waitHeld;
        private static readonly Dictionary<IntPtr, Pad?> Pads = new();
        private static IntPtr _buffer;
        private static uint _bufferSize;
        private static readonly Dictionary<IntPtr, bool> FromController = new(); // a mouse device: it is one of the pad's controllers
        private static int _errors, _touches, _filled, _refused, _late;
        private static bool _touching, _sentThisTouch;
        private static long _settingsAt = long.MinValue;
        private static bool _padOn, _settingsInGame, _settingsView;
        private static volatile bool _readAgain;
        private static bool _placing; // for this touch, instead of sending: at speeds where what is sent doesn't go as far as Windows' own

        /// <summary>Start or stop moving the pointer by what Windows leaves out, and counting for palm rejection. Any thread; doing it again changes nothing.</summary>
        /// <param name="place">With <see cref="TrackpadWay.Place"/>: where it may.</param>
        /// <param name="inGame">A game is in front: where it hides the pointer only movement that is sent means anything to it.</param>
        /// <param name="where">What is in front, for the log.</param>
        internal static void Set(TrackpadWay way, bool count = false, PlaceLeave? place = null, bool inGame = false, string where = "")
        {
            _inGame = inGame;
            if (place == null && way == TrackpadWay.Place) way = TrackpadWay.Off;
            lock (PlaceGate)
            {
                // A game was let go since it was looked at: that look says nothing any more.
                _leave = way == TrackpadWay.Place && place!.Ticket == _ticket ? place : null;
                if (_leave?.Near != TrackpadPlaceNear.Suspended) _confirmedAt = null;
            }
            // Next to a game with anti-cheat that runs, only while Scarlett is in front.
            bool everywhere = way == TrackpadWay.Send || (way == TrackpadWay.Place && place!.Near != TrackpadPlaceNear.Running);
            lock (Gate)
            {
                if (_quit) return;
                bool other = _wanted != way, same = !other && _count == count && _wantedEverywhere == everywhere && _wantedWhere == where, asked = _asking;
                // The answer before the end of the wait for it: what waited looks at it, and a "no" must not let it out.
                (_wanted, _count, _wantedEverywhere, _wantedWhere) = (way, count, everywhere, where);
                _asking = false;
                if (other) EndGlide(GlideEnd.NotAllowed);
                if (_window != IntPtr.Zero)
                {
                    if (!same) PostMessage(_window, WmSet, IntPtr.Zero, IntPtr.Zero);
                    if (asked) PostMessage(_window, WmLooked, IntPtr.Zero, IntPtr.Zero);
                }
                else if ((way != TrackpadWay.Off || count) && _thread == null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "TrackpadStart" };
                    _thread.Start();
                }
            }
        }

        /// <summary>The look <see cref="Landed"/> asked for found nothing new: what waited goes on. Any thread.</summary>
        internal static void Looked()
        {
            lock (Gate)
            {
                if (!_asking) return;
                _asking = false;
                if (_window != IntPtr.Zero) PostMessage(_window, WmLooked, IntPtr.Zero, IntPtr.Zero);
            }
        }

        /// <summary>To be read before looking whether the games are suspended, for <see cref="PlaceLeave"/>. Any thread.</summary>
        internal static int Ticket { get { lock (PlaceGate) return _ticket; } }

        /// <summary>
        /// A suspended game is about to run again: when this returns, the pointer isn't placed any more and doesn't glide, until
        /// <see cref="Set"/> comes with a look from after this. Any thread.
        /// </summary>
        internal static void LettingGo()
        {
            lock (PlaceGate)
            {
                _ticket++;
                _leave = null;
                _confirmedAt = null;
            }
            EndGlide(GlideEnd.NotAllowed);
        }

        /// <summary>Scarlett is closing.</summary>
        internal static void Stop()
        {
            LettingGo();
            lock (Gate)
            {
                _quit = true;
                (_wanted, _count) = (TrackpadWay.Off, false);
                EndGlide(GlideEnd.NotAllowed);
                if (_window != IntPtr.Zero) PostMessage(_window, WmQuit, IntPtr.Zero, IntPtr.Zero);
            }
            _thread?.Join(300); // its last lines for the log
        }

        private static void Run()
        {
            IntPtr window = IntPtr.Zero;
            try
            {
                _proc = WindowProc;
                var wc = new WNDCLASSEX { cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = _proc, lpszClassName = "ScarlettTrackpad", hInstance = GetModuleHandle(null) };
                RegisterClassEx(ref wc);
                window = CreateWindowEx(0, "ScarlettTrackpad", "", 0, 0, 0, 0, 0, new IntPtr(-3) /* HWND_MESSAGE */, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
                if (window == IntPtr.Zero)
                {
                    DebugLogger.Log($"[Trackpad] no window to listen with (error {Marshal.GetLastWin32Error()})");
                    MouseLeft?.Invoke();
                    return; // _thread stays: it isn't tried again this run
                }
                lock (Gate)
                {
                    if (_quit) return;
                    _window = window;
                }
                Follow();
                int result;
                while ((result = GetMessage(out var msg, IntPtr.Zero, 0, 0)) > 0)
                {
                    DispatchMessage(ref msg);
                    if (!Glides()) { result = 0; break; }
                }
                if (result < 0) DebugLogger.Log($"[Trackpad] listener ended: GetMessage failed (error {Marshal.GetLastWin32Error()})");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Trackpad] listener failed: {ex.Message}");
            }
            finally
            {
                lock (Gate) _window = IntPtr.Zero;
                if (_registered) Listen(TouchpadPage, Touchpad, false);
                if (Active) Listen(MousePage, Mouse, false);
                PalmWatch.Close();
                CloseGlide();
                Tally();
                if (window != IntPtr.Zero) DestroyWindow(window);
                foreach (var pad in Pads.Values) pad?.Release();
                Pads.Clear();
                if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                _bufferSize = 0;
            }
        }

        private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            // An error let out of a window procedure ends the app.
            try
            {
                if (msg == WmSet) Follow();
                else if (msg == WmDeviceChange && wParam.ToInt64() == 2 /* gone */ && Pads.Remove(lParam, out var gone)) gone?.Release();
                else if (msg == WmInput && (_registered || Active)) Read(lParam);
                else if (msg == WmLooked)
                {
                    Waited();
                    GlideWaited();
                }
            }
            catch (Exception ex) { if (_errors++ < 3) DebugLogger.Log($"[Trackpad] reading failed: {ex.Message}"); }
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private const ushort TouchpadPage = 0x0D, Touchpad = 0x05, MousePage = 0x01, Mouse = 0x02;

        /// <summary>Bring what is registered in line with what is wanted: the trackpad for any use, the mouse not for counting alone.</summary>
        private static void Follow()
        {
            TrackpadWay way;
            bool count, everywhere;
            string where;
            lock (Gate) (way, count, everywhere, where) = (_wanted, _count, _wantedEverywhere, _wantedWhere);
            if (where != _where || way != _way) Tally();
            _where = where;
            bool read = way != TrackpadWay.Off || count, pad = everywhere || count, was = _everywhere;
            if (read != _registered || (read && pad != _padEverywhere))
            {
                bool ok = Listen(TouchpadPage, Touchpad, read, pad);
                if (read && !ok)
                {
                    DebugLogger.Log($"[Trackpad] the trackpad can't be read (error {Marshal.GetLastWin32Error()})");
                    if (_registered) Listen(TouchpadPage, Touchpad, false);
                }
                _registered = read && ok;
                _padEverywhere = pad;
            }
            if (!_registered) way = TrackpadWay.Off;
            _everywhere = everywhere;
            PalmWatch.Listen(count);
            if (way == _way)
            {
                if (_wanted != TrackpadWay.Off && way == TrackpadWay.Off) MouseLeft?.Invoke();
                // From Scarlett to another program and back: a stroke under way goes on.
                if (way == TrackpadWay.Off || everywhere == was || Listen(MousePage, Mouse, true, everywhere)) return;
                way = TrackpadWay.Off; // refused
            }
            Rules.Reset(Now);
            ForgetGlide();
            _touching = false;
            _settingsAt = long.MinValue;
            Forget();
            if (way != TrackpadWay.Off)
            {
                bool had = Active;
                bool ok = Listen(MousePage, Mouse, true, everywhere);
                _way = ok ? way : TrackpadWay.Off;
                if (ok) return;
                DebugLogger.Log($"[Trackpad] the mouse can't be heard (error {Marshal.GetLastWin32Error()}): the pointer isn't moved");
                if (had) Listen(MousePage, Mouse, false);
            }
            else
            {
                _way = TrackpadWay.Off;
                FromController.Clear();
                Listen(MousePage, Mouse, false);
            }
            MouseLeft?.Invoke();
        }

        /// <summary>For the log: how the touches over one program, game or Scarlett went.</summary>
        private static void Tally()
        {
            if (_touches > 0)
                DebugLogger.Log($"[Trackpad] {(_where.Length > 0 ? _where + ": " : "")}the start of {_filled} of {_touches} touches was filled in"
                    + (_late > 0 ? $"; {_late} waited too long to be told whether they may be" : "") + (_refused > 0 ? $"; Windows refused {_refused} movements" : ""));
            _touches = _filled = _refused = _late = 0;
        }

        /// <summary>Hear a kind of device, or no longer; <paramref name="everywhere"/>: also while another program is in front.</summary>
        private static bool Listen(ushort page, ushort usage, bool on, bool everywhere = true)
        {
            const uint Remove = 0x00000001, InputSink = 0x00000100, DeviceNotify = 0x00002000;
            var device = new RAWINPUTDEVICE
            {
                usUsagePage = page, usUsage = usage, hwndTarget = on ? _window : IntPtr.Zero,
                // A trackpad that goes says so, to let go of what is known about it.
                dwFlags = !on ? Remove : (page == TouchpadPage ? DeviceNotify : 0) | (everywhere ? InputSink : 0),
            };
            return RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        }

        private static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        private static void Read(IntPtr handle)
        {
            const uint RidInput = 0x10000003;
            uint size = 0, header = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            GetRawInputData(handle, RidInput, IntPtr.Zero, ref size, header);
            if (size == 0) return;
            if (size > _bufferSize)
            {
                if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
                _bufferSize = 0;
                _buffer = Marshal.AllocHGlobal((int)size);
                _bufferSize = size;
            }
            if (GetRawInputData(handle, RidInput, _buffer, ref size, header) == uint.MaxValue) return;
            uint type = (uint)Marshal.ReadInt32(_buffer);
            var device = Marshal.ReadIntPtr(_buffer, 8);
            if (type == 0)
            {
                GlideHeard(device, _buffer + (int)header);
                MouseMoved(device, _buffer + (int)header);
            }
            else if (type == 2)
            {
                if (!Pads.TryGetValue(device, out var pad)) Pads[device] = pad = Pad.Open(device);
                if (pad == null) return;
                int length = Marshal.ReadInt32(_buffer, (int)header), count = Marshal.ReadInt32(_buffer, (int)header + 4);
                if (length <= 0 || count <= 0 || header + 8 + (long)length * count > size) return;
                for (int i = 0; i < count; i++)
                    if (pad.Read(_buffer + (int)header + 8 + length * i, length, out var fingers))
                    {
                        if (_count) PalmWatch.Report(fingers, pad.Width, pad.Height, Now, heard: Active);
                        if (!Active) continue;
                        var glide = GlideTouched(fingers); // a finger stops it before anything else is done
                        Fingers(fingers);
                        GlideLifted(glide);
                    }
            }
        }

        private static void MouseMoved(IntPtr device, IntPtr mouse)
        {
            bool place = (Marshal.ReadInt16(mouse) & 0x0001 /* MOUSE_MOVE_ABSOLUTE */) != 0;
            int dx = Marshal.ReadInt32(mouse, 12), dy = Marshal.ReadInt32(mouse, 16);
            uint extra = (uint)Marshal.ReadInt32(mouse, 20);
            if (_count) PalmWatch.Mouse(device, place, dx, dy, buttons: Marshal.ReadInt16(mouse, 4), extra, Now);
            // Windows' movement for a trackpad has no device. Anything else a program sends in steps looks the same (gyro
            // aiming): then nothing more is sent for the touch, as before this feature.
            if (device == IntPtr.Zero && !place && (dx != 0 || dy != 0) && extra != Mark && !RawMouse.FromTouch(extra)) Rules.WindowsMoved(Now);
            // The controller itself moves the pointer, as a mouse: this may be the same finger, so the touch is left to that.
            else if (_touching && device != IntPtr.Zero && (place || dx != 0 || dy != 0) && IsController(device)) Rules.HandOver();
            if (ScarlettInFront && !RawMouse.FromTouch(extra)) MouseHeard?.Invoke(place ? 0 : dx, place ? 0 : dy, place);
        }

        private static void Fingers(ReadOnlySpan<PadFinger> fingers)
        {
            bool down = fingers.Length > 0, was = _touching;
            double now = Now, posted = (uint)GetMessageTime();
            if (down && !was)
            {
                _touches++;
                _sentThisTouch = false;
                ReadSettings();
                if (Landed?.Invoke() == true) _asking = true;
                if (_way == TrackpadWay.Place || _placing)
                {
                    if (GetCursorPos(out var at)) Curve.Scale = ScaleOf(MonitorFromPoint(at, 2 /* MONITOR_DEFAULTTONEAREST */));
                    Curve.Land(now, posted);
                }
                if (_way == TrackpadWay.Place && _padOn) LookAgain(now);
            }
            _touching = down;
            if (!_padOn || !Active) return;
            // The game shows its pointer now, or hides it: what goes on counts for the other of the two, so Windows does the rest.
            if (_inGame && Rules.AsksForButtons && _settingsInGame && PointerDrawn() == _settingsView) Rules.HandOver();
            bool held = Rules.AsksForButtons && ButtonDown();
            var (x, y) = Rules.Report(fingers, now, held);
            var (right, below) = (_way == TrackpadWay.Place || _placing) && (down || was) ? Curve.Pixels(x, y, now, posted) : (0, 0);
            if (x == 0 && y == 0) return;
            if (_waitsSince == null) (_waitsSince, _waitHeld) = (now, held);
            (_waitX, _waitY, _waitStepsX, _waitStepsY) = (_waitX + right, _waitY + below, _waitStepsX + x, _waitStepsY + y);
            Waited(); // at once, unless a look hasn't answered yet
        }

        /// <summary>A screen's scaling, 1 at 100 %.</summary>
        private static double ScaleOf(IntPtr monitor) => GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

        /// <summary>What the finger did, unless a look hasn't answered yet: then it waits for that.</summary>
        private static void Waited()
        {
            if (_asking || _waitsSince is not { } since || (_way == TrackpadWay.Place && Unconfirmed())) return;
            var (right, below, x, y) = (_waitX, _waitY, _waitStepsX, _waitStepsY);
            Forget();
            // Pressed or let go while it waited: it would drag, or fall short of where the drag ended.
            if (ButtonDown() != _waitHeld) return;
            if (Now - since > WaitMs) _late++;
            else Move(right, below, x, y);
        }

        private static void Forget() => (_waitX, _waitY, _waitStepsX, _waitStepsY, _waitsSince) = (0, 0, 0, 0, null);

        /// <summary>Move the pointer on: sent as movement, or placed.</summary>
        private static void Move(int right, int below, int x, int y)
        {
            if (_wanted != _way) return; // not allowed any more, and this thread hasn't followed yet
            bool placed = _way == TrackpadWay.Place || _placing;
            bool? moved = _way == TrackpadWay.Place ? Place(right, below, x, y) : _placing ? PlaceBy(right, below) : GameSession.MoveMouse(x, y, Mark);
            if (moved == null) return;
            if (moved == false) { _refused++; return; }
            if (!_sentThisTouch) _filled++;
            _sentThisTouch = true;
            if (_count && placed) PalmWatch.Placed(Now); // placing makes no movement to be heard
        }

        /// <summary>
        /// A touch began, or a glide goes on: look whether the games with anti-cheat are still suspended, unless that was just
        /// seen. The look goes through every process, so not on this thread; what the finger does meanwhile waits for its
        /// answer. Over Scarlett's own screens there is nothing to ask.
        /// </summary>
        /// <param name="gliding">The last answer counts until this one is there.</param>
        private static void LookAgain(double now, bool gliding = false)
        {
            PlaceLeave leave;
            lock (PlaceGate)
            {
                // One under way is for this touch too: a flick can come in pieces.
                if (_looking || _leave is not { Near: TrackpadPlaceNear.Suspended, StillSuspended: not null }) return;
                if (!TrackpadPlaceRules.NeedsLook(_confirmedAt is { } at ? now - at : null) || _leave.IsScreen(GetForegroundWindow())) return;
                leave = _leave;
                if (!gliding) _confirmedAt = null;
                _looking = true;
            }
            Task.Run(() =>
            {
                bool suspended = false;
                try { suspended = leave.StillSuspended!(); }
                catch (Exception ex) { DebugLogger.Log($"[Trackpad] whether the game is still suspended can't be told: {ex.Message}"); }
                bool lost = false;
                lock (PlaceGate)
                {
                    _looking = false;
                    // From when the look began. A game was let go since, or nothing is placed any more: this answer isn't for that.
                    if (_leave is { Near: TrackpadPlaceNear.Suspended } && _leave.Ticket == leave.Ticket)
                    {
                        lost = !suspended;
                        if (lost) _leave = _leave with { Near = TrackpadPlaceNear.Running };
                        _confirmedAt = lost ? null : now;
                    }
                }
                if (lost) leave.Lost?.Invoke();
                lock (Gate) if (_window != IntPtr.Zero) PostMessage(_window, WmLooked, IntPtr.Zero, IntPtr.Zero);
            });
        }

        /// <summary>Over a program next to suspended games, and the look whether they still are hasn't answered.</summary>
        private static bool Unconfirmed()
        {
            lock (PlaceGate)
                return _looking && _confirmedAt == null && _leave is { Near: TrackpadPlaceNear.Suspended } leave && !leave.IsScreen(GetForegroundWindow());
        }

        /// <summary>
        /// Put the pointer where the finger took it. A press in the middle of a stroke leaves it alone; Scarlett is told of the
        /// steps, as there is no movement to be heard.
        /// </summary>
        /// <returns>Null: it may not be moved there.</returns>
        private static bool? Place(int right, int below, int stepsX, int stepsY)
        {
            lock (PlaceGate)
            {
                if (!GetCursorPos(out var from)) return false;
                if (MayPlace((from.X, from.Y), (right, below)) is not { } to) return null;
                // Hidden in its corner it is brought back by PointerHider, moved on by these steps.
                bool own = ScarlettInFront;
                if (!(own && PointerHidden?.Invoke() == true) && to != (from.X, from.Y) && !SetCursorPos(to.X, to.Y)) return false;
                if (own) MouseHeard?.Invoke(stepsX, stepsY, false);
                return true;
            }
        }

        /// <summary>Where the pointer may be put, coming from here and going on by this; null: nowhere. With <see cref="PlaceGate"/> held.</summary>
        private static (int X, int Y)? MayPlace((int X, int Y) from, (int X, int Y) by)
        {
            if (_leave is not { } leave) return null;
            var front = GetForegroundWindow();
            var to = (X: from.X + by.X, Y: from.Y + by.Y); // Windows keeps it on the screens
            var facts = new TrackpadPlaceFacts(leave.Near, ScreenInFront: leave.IsScreen(front), LookedAt: front == leave.Window && front != IntPtr.Zero);
            if (leave.Near != TrackpadPlaceNear.Nothing)
            {
                if (facts.ScreenInFront)
                {
                    if (!GetWindowRect(front, out var area)) return null;
                    to = TrackpadPlaceRules.Target(from, by, area.Left, area.Top, area.Right, area.Bottom);
                    facts = facts with { OverScreen = Over(front, from) && Over(front, to) };
                }
                else facts = facts with
                {
                    OverSuspended = leave.IsSuspended is not { } suspended || suspended(ProcessAt(from)) || suspended(ProcessAt(to)),
                    ConfirmedAgo = _confirmedAt is { } at ? Now - at : null,
                };
            }
            return TrackpadPlaceRules.May(facts) ? to : null;
        }

        /// <summary>
        /// Put the pointer of a game further on that shows one, where what is sent doesn't go as far as Windows' own: no
        /// anti-cheat is near. Windows keeps it on the screens.
        /// </summary>
        private static bool PlaceBy(int right, int below) =>
            (right == 0 && below == 0) || (GetCursorPos(out var from) && SetCursorPos(from.X + right, from.Y + below));

        /// <summary>What is at a point of the screen is this window, or belongs to it (a menu it opened).</summary>
        private static bool Over(IntPtr screen, (int X, int Y) at)
        {
            var window = WindowFromPoint(new POINT { X = at.X, Y = at.Y });
            return window != IntPtr.Zero && (GetAncestor(window, 2 /* GA_ROOT */) == screen || GetAncestor(window, 3 /* GA_ROOTOWNER */) == screen);
        }

        /// <summary>The process whose window is at a point of the screen; 0: none.</summary>
        private static uint ProcessAt((int X, int Y) at)
        {
            GetWindowThreadProcessId(WindowFromPoint(new POINT { X = at.X, Y = at.Y }), out uint process);
            return process;
        }

        /// <summary>The device is a mouse that one of the pad's controllers has as well.</summary>
        private static bool IsController(IntPtr device)
        {
            if (FromController.TryGetValue(device, out bool known)) return known;
            const uint DeviceName = 0x20000007;
            uint length = 0;
            GetRawInputDeviceInfo(device, DeviceName, IntPtr.Zero, ref length);
            bool ours = false;
            if (length is > 0 and < 1024)
            {
                var text = Marshal.AllocHGlobal(((int)length + 1) * 2);
                try
                {
                    if (GetRawInputDeviceInfo(device, DeviceName, text, ref length) is > 0 and not uint.MaxValue)
                        ours = TrackpadStartRules.UsbNumbers(Marshal.PtrToStringUni(text)) is { } numbers && Accepts(numbers.Vendor, numbers.Product);
                }
                finally { Marshal.FreeHGlobal(text); }
            }
            return FromController[device] = ours;
        }

        /// <summary>The program in front shows a pointer. One Windows leaves out only because a touch screen was used counts as shown.</summary>
        private static bool PointerDrawn()
        {
            var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
            return !GetCursorInfo(ref info) || info.flags != 0;
        }

        private static bool ButtonDown() => Down(0x01) || Down(0x02) || Down(0x04); // left, right, middle
        private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

        /// <summary>Scarlett changed Windows' settings (WindowsTouchpad): the next touch reads them again. Any thread.</summary>
        internal static void ReadAgain() => _readAgain = true;

        /// <summary>The touchpad is on in Windows, and how fast the pointer goes with it and with a mouse.</summary>
        private static void ReadSettings()
        {
            long now = Environment.TickCount64;
            bool view = _inGame && !PointerDrawn();
            if (!_readAgain && _settingsAt != long.MinValue && now - _settingsAt < SettingsMs && _settingsInGame == _inGame && _settingsView == view) return;
            _readAgain = false; // before reading: a change from here on asks again
            (_settingsAt, _settingsInGame, _settingsView) = (now, _inGame, view);
            const uint GetTouchpad = 0xAE, GetMouseSpeed = 0x70, GetMouse = 0x03;
            var pad = new int[11];
            pad[0] = 1; // TOUCHPAD_PARAMETERS_V1
            bool read = SystemParametersInfo(GetTouchpad, 44, pad, 0);
            const int Enabled = 0x8, Active = 0x10;
            _padOn = _touchpadOn = read && (pad[3] & (Enabled | Active)) == (Enabled | Active);
            var mouse = new int[3];
            var speed = new int[1];
            if (!SystemParametersInfo(GetMouse, 0, mouse, 0) || !SystemParametersInfo(GetMouseSpeed, 0, speed, 0)) _padOn = false;
            // Where what is sent wouldn't go as far as Windows' own movement, the pointer would jump at the start of a stroke.
            // It is placed then: that has a curve of its own, which needs only the touchpad's speed. A game's view needs none of this.
            // Without acceleration Windows' own movement is as plain as what is sent, so that fits as it is.
            bool plain = TrackpadStartSpeed.Plain((pad[4] & TrackpadStartSpeed.FollowsPrecision) != 0, mouse[2] != 0);
            double? factor = TrackpadStartSpeed.Factor(pad[6], speed[0], mouse[2] != 0, plain, steps: view);
            _placing = _way == TrackpadWay.Send && factor == null;
            // Next to suspended games nothing is sent, and a place means nothing to a game's view.
            if (_padOn && pad[6] is >= 1 and <= 20 && !(_way == TrackpadWay.Place && view))
            {
                Rules.Speed = _way == TrackpadWay.Place || _placing ? 1 : factor!.Value;
                Curve.TouchpadSpeed = pad[6];
                Curve.Plain = plain ? TrackpadStartSpeed.MouseShare(speed[0]) : null;
            }
            else
            {
                _padOn = false;
                Rules.Reset(Now);
            }
        }

        /// <summary>One trackpad: where its reports keep each finger.</summary>
        private sealed class Pad
        {
            private const int Success = 0x00110000;
            private readonly IntPtr _layout;
            // Each finger a report can carry is a collection of its own (its link).
            private readonly List<ushort> _links = new();
            private (int Min, int Max, double Mm) _x, _y;
            private ushort _countLink;
            private bool _hasCount;
            private readonly ushort[] _usages = new ushort[16];
            private PadFinger[] _fingers = Array.Empty<PadFinger>();
            private byte[] _report = Array.Empty<byte>();

            private Pad(IntPtr layout) => _layout = layout;

            internal double Width => _x.Mm;
            internal double Height => _y.Mm;

            internal void Release() => Marshal.FreeHGlobal(_layout);

            internal static Pad? Open(IntPtr device)
            {
                const uint DeviceInfo = 0x2000000B, PreparsedData = 0x20000005;
                var info = new int[8];
                info[0] = 32;
                uint size = 32;
                // cbSize, type (2: HID), vendor, product, version, usage page and usage.
                if (GetRawInputDeviceInfo(device, DeviceInfo, info, ref size) == uint.MaxValue || info[1] != 2 || info[5] != (0x05 << 16 | 0x0D)) return null;
                if (!Accepts((uint)info[2], (uint)info[3])) return null;
                size = 0;
                GetRawInputDeviceInfo(device, PreparsedData, IntPtr.Zero, ref size);
                if (size == 0) return null;
                var layout = Marshal.AllocHGlobal((int)size);
                var pad = new Pad(layout);
                if (GetRawInputDeviceInfo(device, PreparsedData, layout, ref size) != uint.MaxValue && pad.ReadLayout())
                {
                    DebugLogger.Log(FormattableString.Invariant($"[Trackpad] reading {info[2]:X4}:{info[3]:X4}, {pad._links.Count} fingers a report, {pad._x.Mm:0} x {pad._y.Mm:0} mm"));
                    return pad;
                }
                pad.Release();
                return null;
            }

            private bool ReadLayout()
            {
                var caps = new byte[64];
                if (HidP_GetCaps(_layout, caps) != Success) return false;
                ushort count = BitConverter.ToUInt16(caps, 48);
                if (count == 0) return false;
                var values = new byte[count * 72];
                if (HidP_GetValueCaps(0 /* input */, values, ref count, _layout) != Success) return false;
                var withX = new SortedSet<ushort>();
                var withY = new HashSet<ushort>();
                for (int i = 0; i < count; i++)
                {
                    int at = i * 72;
                    ushort page = BitConverter.ToUInt16(values, at), link = BitConverter.ToUInt16(values, at + 6), usage = BitConverter.ToUInt16(values, at + 56);
                    int min = BitConverter.ToInt32(values, at + 40), max = BitConverter.ToInt32(values, at + 44);
                    // The size: the physical range in centimetres or inches times a power of ten (a four-bit exponent).
                    int exponent = BitConverter.ToInt32(values, at + 32) & 0xF;
                    if (exponent > 7) exponent -= 16;
                    uint unit = BitConverter.ToUInt32(values, at + 36);
                    double mm = ((double)BitConverter.ToInt32(values, at + 52) - BitConverter.ToInt32(values, at + 48))
                        * Math.Pow(10, exponent) * (unit == 0x11 ? 10 : unit == 0x13 ? 25.4 : 0);
                    if (page == 0x01 && usage == 0x30) { withX.Add(link); _x = (min, max, mm); }
                    else if (page == 0x01 && usage == 0x31) { withY.Add(link); _y = (min, max, mm); }
                    else if (page == 0x0D && usage == 0x54) { _hasCount = true; _countLink = link; }
                }
                foreach (ushort link in withX)
                    if (withY.Contains(link)) _links.Add(link);
                _fingers = new PadFinger[_links.Count];
                // Without a size there is no telling how far a finger went.
                return _links.Count > 0 && _x.Max > _x.Min && _y.Max > _y.Min && _x.Mm is > 5 and < 300 && _y.Mm is > 5 and < 300;
            }

            /// <summary>The fingers down in this report; false when it says nothing about them.</summary>
            internal bool Read(IntPtr data, int length, out ReadOnlySpan<PadFinger> fingers)
            {
                fingers = default;
                if (_report.Length != length) _report = new byte[length];
                Marshal.Copy(data, _report, 0, length);
                int limit = _links.Count, down = 0;
                if (_hasCount)
                {
                    if (HidP_GetUsageValue(0, 0x0D, _countLink, 0x54, out uint contacts, _layout, _report, (uint)length) != Success) return false;
                    if (contacts == 0) return false; // more of the report before
                    limit = (int)Math.Min(contacts, (uint)limit);
                }
                for (int i = 0; i < limit; i++)
                {
                    ushort link = _links[i];
                    uint count = (uint)_usages.Length;
                    if (HidP_GetUsages(0, 0x0D, link, _usages, ref count, _layout, _report, (uint)length) != Success) return false;
                    bool tip = false, meant = false;
                    for (int u = 0; u < count && u < _usages.Length; u++)
                    {
                        if (_usages[u] == 0x42) tip = true;
                        else if (_usages[u] == 0x47) meant = true;
                    }
                    if (!tip) continue;
                    if (HidP_GetUsageValue(0, 0x0D, link, 0x51, out uint id, _layout, _report, (uint)length) != Success
                        || HidP_GetUsageValue(0, 0x01, link, 0x30, out uint x, _layout, _report, (uint)length) != Success
                        || HidP_GetUsageValue(0, 0x01, link, 0x31, out uint y, _layout, _report, (uint)length) != Success) return false;
                    bool placed = (int)x >= _x.Min && (int)x <= _x.Max && (int)y >= _y.Min && (int)y <= _y.Max;
                    _fingers[down++] = new PadFinger((int)id, meant, placed,
                        ((int)x - _x.Min) * _x.Mm / (_x.Max - (double)_x.Min), ((int)y - _y.Min) * _y.Mm / (_y.Max - (double)_y.Min));
                }
                fingers = _fingers.AsSpan(0, down);
                return true;
            }
        }

        private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize, style;
            public WndProc lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string? lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public uint cbSize, flags; public IntPtr hCursor; public POINT ptScreenPos; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
        [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern int GetMessageTime();
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr handle, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, [In, Out] int[] data, ref uint size);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, uint param, [In, Out] int[] value, uint save);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr layout, byte[] caps);
        [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, byte[] caps, ref ushort length, IntPtr layout);
        [DllImport("hid.dll")] private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort link, ushort[] usages, ref uint length, IntPtr layout, byte[] report, uint reportLength);
        [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort link, ushort usage, out uint value, IntPtr layout, byte[] report, uint reportLength);
    }
}
