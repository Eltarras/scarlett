using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// Aim assist's eyes: finds the clickable things near the pointer (buttons, links, list items, desktop shortcuts,
    /// taskbar buttons) with Windows UI Automation, the accessibility interface every Windows app and browser answers.
    /// The pointer's output thread asks with <see cref="Request"/> every tick while the pointer moves, which only stores
    /// the latest position and wakes a worker; the worker scans at most about 25 times a second and publishes what it
    /// found as one immutable snapshot, which the output thread reads with <see cref="For"/>. So the output thread never
    /// waits on another process, however slow it is to answer.
    /// The worker is a thread of its own in the multithreaded apartment: UI Automation's guidance is that clients call it
    /// from MTA threads (an STA client must pump messages and can deadlock against providers that call back), and never
    /// from a thread with a user interface, which a call into another process could freeze. It exists only while aim
    /// assist is on: Dispose ends it and releases UI Automation, so it costs nothing otherwise.
    /// Asking a browser for its elements switches on its accessibility support (Chromium and Firefox build their
    /// accessibility tree only once a client asks), which costs the browser some work for as long as aim assist is on.
    /// Scarlett's own windows are never asked: a call from here into Scarlett's UI thread could wait on that thread.
    /// Everything fails soft: an element that vanished, a window running as administrator (UI Automation answers with
    /// access denied or an empty element), an app that does not answer in time, all just mean fewer targets.
    /// </summary>
    internal sealed class DesktopTargets : IDisposable
    {
        /// <summary>Results older than this many milliseconds are not used (the page may have scrolled).</summary>
        public const long MaxAgeMs = 400;
        /// <summary>Results taken further than this many 1080p pixels from the pointer's present position are not used.</summary>
        public const double MaxDrift = 150;

        /// <summary>The shortest time between scans in milliseconds: 25 a second.</summary>
        private const int ScanEveryMs = 40;
        /// <summary>The same once scans prove slow: half the rate.</summary>
        private const int SlowScanEveryMs = 80;
        /// <summary>Average scan milliseconds above which the rate halves and fewer points are sampled.</summary>
        private const double SlowAboveMs = 30;
        /// <summary>Average scan milliseconds below which the full rate comes back (a gap, so it does not flicker).</summary>
        private const double FastBelowMs = 15;
        /// <summary>A scan stops sampling more points once it has taken this many milliseconds.</summary>
        private const long ScanBudgetMs = 60;
        /// <summary>The pointer must have moved this many 1080p pixels since the last scan for a new one...</summary>
        private const double MoveAtLeast = 4;
        /// <summary>...or the last results must be this many milliseconds old while it still moves.</summary>
        private const long RefreshAfterMs = 250;
        /// <summary>
        /// Radii of the rings of sample points around the pointer, in 1080p pixels: scans take turns, and each turns its
        /// ring a little, so a few points a scan cover the area around a moving pointer over a few scans.
        /// </summary>
        private const double RingRadius = 28, InnerRingRadius = 14;
        /// <summary>
        /// Targets found by earlier scans are kept for this many milliseconds (while within MaxDrift of the pointer), so
        /// the targets known are the ones seen along the way, not only the few points of the latest scan. Forgotten at
        /// once on a click, key or scroll (<see cref="Forget"/>).
        /// </summary>
        private const long KeepMs = 700;
        /// <summary>The most targets kept; the oldest go first.</summary>
        private const int MaxKept = 96;
        /// <summary>How far ahead in the direction of travel the forward sample points lie, in 1080p pixels.</summary>
        private const double AheadDistance = 56;
        /// <summary>Parents climbed from an element that is not clickable itself (the text inside a link reports as Text).</summary>
        private const int MaxParents = 3;
        /// <summary>UI Automation's connection and transaction timeouts in milliseconds, so a hung app cannot hold a scan.</summary>
        private const uint TimeoutMs = 100;
        /// <summary>The fewest milliseconds between two lines about scan times in the log.</summary>
        private const long LogEveryMs = 60_000;

        private static int _failures;

        private readonly object _requestLock = new();
        private int _x, _y;
        private double _dirX, _dirY, _scale = 1;
        private long _requestSeq;

        private readonly AutoResetEvent _wake = new(false);
        private readonly ManualResetEvent _stop = new(false);
        private readonly Thread _thread;
        private readonly uint _ownPid = (uint)Environment.ProcessId;
        private volatile Snapshot? _latest;
        private volatile bool _disposed, _forget;

        /// <summary>One scan's result: the targets, the pointer position it was taken for, and when (Environment.TickCount64).</summary>
        private sealed record Snapshot(AimTarget[] Targets, int X, int Y, long At);

        /// <summary>Starts the worker. Create this only while aim assist is on; any thread.</summary>
        public DesktopTargets()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Scarlett aim targets" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        /// <summary>
        /// Ask for the targets around the pointer at (x, y), moving in the direction (dirX, dirY) (any length; zero when
        /// unknown), on a monitor whose pixel height divided by 1080 is scale. Only stores the request and wakes the
        /// worker: never blocks, never calls UI Automation. The output thread, every tick while the pointer moves.
        /// </summary>
        public void Request(int x, int y, double dirX, double dirY, double scale)
        {
            if (_disposed) return;
            lock (_requestLock)
            {
                _x = x;
                _y = y;
                _dirX = double.IsFinite(dirX) ? dirX : 0;
                _dirY = double.IsFinite(dirY) ? dirY : 0;
                _scale = scale > 0 && double.IsFinite(scale) ? scale : 1;
                _requestSeq++;
            }
            try { _wake.Set(); }
            catch (ObjectDisposedException) { }
        }

        /// <summary>
        /// The targets known as of the latest scan (its own and those kept from earlier ones), or none when that scan is
        /// older than <see cref="MaxAgeMs"/> or was taken more
        /// than <see cref="MaxDrift"/> (times scale) from the pointer at (x, y). Never allocates: the array is shared and
        /// must not be changed. The output thread, every tick.
        /// </summary>
        public AimTarget[] For(double x, double y, double scale)
        {
            var latest = _latest;
            if (latest == null || Environment.TickCount64 - latest.At > MaxAgeMs) return Array.Empty<AimTarget>();
            double far = MaxDrift * (scale > 0 && double.IsFinite(scale) ? scale : 1);
            double dx = x - latest.X, dy = y - latest.Y;
            return dx * dx + dy * dy > far * far ? Array.Empty<AimTarget>() : latest.Targets;
        }

        /// <summary>
        /// Forget every target found so far: a click, key or scroll may have moved them. The next scan starts afresh.
        /// Never blocks; the output thread.
        /// </summary>
        public void Forget()
        {
            _forget = true;
            _latest = null;
        }

        /// <summary>Ends the worker and releases UI Automation. Waits a moment for a scan in progress; any thread.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _latest = null;
            try { _stop.Set(); }
            catch (ObjectDisposedException) { }
            if (_thread != Thread.CurrentThread && !_thread.Join(500))
                DebugLogger.Log("[Aim] the target finder didn't stop in time");
        }

        // ------------------------------------------------------------------ worker

        /// <summary>Scan timing, for the minute's log line and the slow mode.</summary>
        private sealed class Timing
        {
            public double Average;
            public bool Slow, SlowLogged;
            public int Scans;
            public double TotalMs, LongestMs;
            public long Since = Environment.TickCount64;
        }

        private void Run()
        {
            IUIAutomation? automation = null;
            IUIAutomationCacheRequest? cache = null;
            IUIAutomationTreeWalker? walker = null;
            var timing = new Timing();
            try
            {
                automation = CreateAutomation();
                if (automation == null)
                {
                    Fail("UI Automation isn't available");
                    return;
                }
                if (!SetTimeouts(automation)) DebugLogger.Log("[Aim] UI Automation has no timeouts here; an app that hangs can slow the target finder");
                if (automation.CreateCacheRequest(out cache) < 0 || cache == null)
                {
                    Fail("UI Automation refused a cache request");
                    return;
                }
                foreach (int property in CachedProperties) cache.AddProperty(property);
                if (automation.get_ControlViewWalker(out walker) < 0 || walker == null)
                {
                    Fail("UI Automation has no control view");
                    return;
                }

                var handles = new WaitHandle[] { _stop, _wake };
                var found = new List<AimTarget>(32);
                var kept = new List<(AimTarget Target, long Seen)>(MaxKept);
                int turn = 0;
                long lastSeq = 0, lastScanAt = long.MinValue / 2;
                int lastX = int.MinValue / 2, lastY = int.MinValue / 2;
                while (!_disposed)
                {
                    if (WaitHandle.WaitAny(handles) == 0) break;
                    long wait = lastScanAt + (timing.Slow ? SlowScanEveryMs : ScanEveryMs) - Environment.TickCount64;
                    if (wait > 0 && _stop.WaitOne((int)wait)) break;

                    int x, y;
                    double dirX, dirY, scale;
                    long seq;
                    lock (_requestLock)
                    {
                        (x, y, dirX, dirY, scale, seq) = (_x, _y, _dirX, _dirY, _scale, _requestSeq);
                    }
                    if (seq == lastSeq) continue;
                    long now = Environment.TickCount64;
                    double mx = x - lastX, my = y - lastY;
                    double move = MoveAtLeast * scale;
                    if (mx * mx + my * my < move * move && now - lastScanAt < RefreshAfterMs) continue;
                    lastSeq = seq;
                    lastX = x;
                    lastY = y;

                    long started = Stopwatch.GetTimestamp();
                    try
                    {
                        found.Clear();
                        Scan(automation, cache, walker, x, y, dirX, dirY, scale, timing.Slow, turn++, found);
                        long seen = Environment.TickCount64;
                        if (_forget)
                        {
                            _forget = false;
                            kept.Clear();
                        }
                        Keep(kept, found, x, y, scale, seen);
                        var targets = new AimTarget[kept.Count];
                        for (int i = 0; i < kept.Count; i++) targets[i] = kept[i].Target;
                        // A Forget during the scan: what it found may already be stale, so it is not published.
                        if (!_forget) _latest = new Snapshot(targets, x, y, seen);
                    }
                    catch (Exception ex)
                    {
                        Fail("a scan failed: " + ex.Message);
                    }
                    lastScanAt = Environment.TickCount64;
                    Measure(timing, Stopwatch.GetElapsedTime(started).TotalMilliseconds, lastScanAt);
                }
            }
            catch (Exception ex)
            {
                Fail("the target finder stopped: " + ex.Message);
            }
            finally
            {
                if (timing.Scans > 0) LogTiming(timing, "stopped");
                Release(walker);
                Release(cache);
                Release(automation);
                try
                {
                    _wake.Dispose();
                    _stop.Dispose();
                }
                catch { }
            }
        }

        /// <summary>Keeps the average scan time, switches the slow mode, and logs the times once a minute at most.</summary>
        private static void Measure(Timing timing, double ms, long now)
        {
            timing.Average = timing.Scans == 0 && timing.Average == 0 ? ms : timing.Average * 0.8 + ms * 0.2;
            timing.Scans++;
            timing.TotalMs += ms;
            timing.LongestMs = Math.Max(timing.LongestMs, ms);
            if (!timing.Slow && timing.Average > SlowAboveMs)
            {
                timing.Slow = true;
                if (!timing.SlowLogged) DebugLogger.Log($"[Aim] scans are slow ({timing.Average:0} ms on average): half the rate, fewer points");
                timing.SlowLogged = true;
            }
            else if (timing.Slow && timing.Average < FastBelowMs) timing.Slow = false;
            if (now - timing.Since >= LogEveryMs) LogTiming(timing, "last minute");
        }

        private static void LogTiming(Timing timing, string when)
        {
            DebugLogger.Log($"[Aim] {when}: {timing.Scans} scans, {timing.TotalMs / Math.Max(1, timing.Scans):0.0} ms on average, longest {timing.LongestMs:0} ms{(timing.Slow ? ", slow mode" : "")}");
            timing.Scans = 0;
            timing.TotalMs = 0;
            timing.LongestMs = 0;
            timing.Since = Environment.TickCount64;
        }

        /// <summary>
        /// Merges a scan's targets into those kept from earlier scans: found ones are refreshed, and kept ones go when
        /// older than KeepMs, further than MaxDrift from the pointer at (x, y), or past MaxKept (the oldest first).
        /// </summary>
        private static void Keep(List<(AimTarget Target, long Seen)> kept, List<AimTarget> found, int x, int y, double scale, long now)
        {
            foreach (var target in found)
            {
                int at = kept.FindIndex(k => k.Target == target);
                if (at >= 0) kept.RemoveAt(at);
                kept.Add((target, now));
            }
            double far = MaxDrift * scale;
            kept.RemoveAll(k =>
            {
                if (now - k.Seen > KeepMs) return true;
                double dx = Math.Max(0, Math.Max(k.Target.Left - x, x - (k.Target.Right - 1)));
                double dy = Math.Max(0, Math.Max(k.Target.Top - y, y - (k.Target.Bottom - 1)));
                return dx * dx + dy * dy > far * far;
            });
            // Oldest first in the list (found ones were moved to the end), so the overflow is the oldest.
            if (kept.Count > MaxKept) kept.RemoveRange(0, kept.Count - MaxKept);
        }

        /// <summary>
        /// One scan: the element at the pointer, a ring around it and a few points ahead in the direction of travel (fewer
        /// in slow mode), each one cross-process call that brings the properties along. Stops early past its budget.
        /// turn: the scan's number; the ring alternates between two radii and turns by the golden angle each scan.
        /// </summary>
        private void Scan(IUIAutomation automation, IUIAutomationCacheRequest cache, IUIAutomationTreeWalker walker,
            int x, int y, double dirX, double dirY, double scale, bool slow, int turn, List<AimTarget> found)
        {
            long started = Environment.TickCount64;
            Sample(x, y);

            int ring = slow ? 4 : 8;
            double radius = (turn % 2 == 0 ? RingRadius : InnerRingRadius) * scale;
            double offset = turn * 2.39996323; // the golden angle, in radians
            for (int i = 0; i < ring; i++)
            {
                double angle = offset + i * 2 * Math.PI / ring;
                Sample(x + radius * Math.Cos(angle), y + radius * Math.Sin(angle));
            }

            double length = Math.Sqrt(dirX * dirX + dirY * dirY);
            if (length > 0)
            {
                double ahead = AheadDistance * scale, heading = Math.Atan2(dirY, dirX);
                Sample(x + ahead * Math.Cos(heading), y + ahead * Math.Sin(heading));
                if (!slow)
                {
                    // Either side of straight ahead, for a movement that is about to curve.
                    const double Side = 30 * Math.PI / 180;
                    Sample(x + ahead * Math.Cos(heading - Side), y + ahead * Math.Sin(heading - Side));
                    Sample(x + ahead * Math.Cos(heading + Side), y + ahead * Math.Sin(heading + Side));
                }
            }

            void Sample(double px, double py)
            {
                if (Environment.TickCount64 - started > ScanBudgetMs) return;
                SampleAt(automation, cache, walker, (int)Math.Round(px), (int)Math.Round(py), found);
            }
        }

        /// <summary>The clickable element at one point, if any, added to found unless its rectangle is there already.</summary>
        private void SampleAt(IUIAutomation automation, IUIAutomationCacheRequest cache, IUIAutomationTreeWalker walker, int x, int y, List<AimTarget> found)
        {
            var point = new POINT { X = x, Y = y };
            // Scarlett's own windows are skipped before UI Automation is asked. The outline window is click-through, so
            // WindowFromPoint looks past it to the window below.
            IntPtr window = WindowFromPoint(point);
            if (window == IntPtr.Zero) return;
            GetWindowThreadProcessId(window, out uint pid);
            if (pid == _ownPid) return;

            if (automation.ElementFromPointBuildCache(point, cache, out var element) < 0 || element == null) return;
            IUIAutomationElement? current = element;
            try
            {
                for (int depth = 0; ; depth++)
                {
                    var verdict = Judge(current, out var target);
                    if (verdict == Verdict.Target)
                    {
                        if (!found.Contains(target)) found.Add(target);
                        return;
                    }
                    if (verdict == Verdict.Stop || depth == MaxParents) return;
                    int hr = walker.GetParentElementBuildCache(current, cache, out var parent);
                    if (!ReferenceEquals(current, element)) Release(current);
                    current = hr >= 0 ? parent : null;
                    if (current == null) return;
                }
            }
            finally
            {
                if (current != null && !ReferenceEquals(current, element)) Release(current);
                Release(element);
            }
        }

        private enum Verdict { Target, Climb, Stop }

        /// <summary>
        /// Whether an element is something to aim at (enabled, on screen, a rectangle, and a clickable control type or
        /// one that can be invoked), or whether to look at its parent, or give up on this point.
        /// </summary>
        private Verdict Judge(IUIAutomationElement element, out AimTarget target)
        {
            target = default;
            if (Cached(element, ProcessIdProperty) is int pid && (uint)pid == _ownPid) return Verdict.Stop;
            int type = Cached(element, ControlTypeProperty) is int t ? t : 0;
            // A whole window or document: nothing above it is a target either.
            if (type is WindowType or DocumentType) return Verdict.Stop;
            bool clickable = Array.IndexOf(ClickableTypes, type) >= 0 || Cached(element, IsInvokePatternAvailableProperty) is true;
            if (!clickable) return Verdict.Climb;
            // A disabled or hidden control: its container is not what the player is aiming at.
            if (Cached(element, IsEnabledProperty) is false || Cached(element, IsOffscreenProperty) is true) return Verdict.Stop;
            if (Cached(element, BoundingRectangleProperty) is not double[] { Length: 4 } r
                || !double.IsFinite(r[0]) || !double.IsFinite(r[1]) || !(r[2] > 0) || !(r[3] > 0) || r[2] > 100_000 || r[3] > 100_000)
                return Verdict.Climb;
            target = new AimTarget((int)Math.Floor(r[0]), (int)Math.Floor(r[1]), (int)Math.Ceiling(r[0] + r[2]), (int)Math.Ceiling(r[1] + r[3]));
            return Verdict.Target;
        }

        /// <summary>A property the element was fetched with, or null when it can't be read or the element doesn't support it.</summary>
        private static object? Cached(IUIAutomationElement element, int property)
        {
            if (element.GetCachedPropertyValue(property, out var value) < 0) return null;
            // An unsupported property comes back as UI Automation's "not supported" object.
            if (value != null && Marshal.IsComObject(value))
            {
                Release(value);
                return null;
            }
            return value;
        }

        private static IUIAutomation? CreateAutomation()
        {
            // CUIAutomation8 (Windows 8 and later) first: it offers IUIAutomation2 and its timeouts.
            foreach (var clsid in new[] { CUIAutomation8, CUIAutomation })
            {
                object? created = null;
                try
                {
                    var type = Type.GetTypeFromCLSID(clsid);
                    created = type != null ? Activator.CreateInstance(type) : null;
                    if (created is IUIAutomation automation) return automation;
                }
                catch { }
                Release(created);
            }
            return null;
        }

        /// <summary>
        /// Sets IUIAutomation2's connection and transaction timeouts. IUIAutomation2 is called through its vtable here
        /// instead of declared as an interface: a ComImport interface does not inherit its base's slots, so declaring it
        /// would mean repeating all 55 of IUIAutomation's. Slots, counted from the start of the vtable: IUnknown 0 to 2,
        /// IUIAutomation 3 to 57, then IUIAutomation2's get_AutoSetFocus 58, put_AutoSetFocus 59, get_ConnectionTimeout 60,
        /// put_ConnectionTimeout 61, get_TransactionTimeout 62, put_TransactionTimeout 63.
        /// </summary>
        private static bool SetTimeouts(IUIAutomation automation)
        {
            IntPtr unknown = IntPtr.Zero, second = IntPtr.Zero;
            try
            {
                unknown = Marshal.GetIUnknownForObject(automation);
                IntPtr unknownTable = Marshal.ReadIntPtr(unknown);
                var query = Marshal.GetDelegateForFunctionPointer<QueryInterfaceFn>(Marshal.ReadIntPtr(unknownTable, 0));
                var iid = IID_IUIAutomation2;
                if (query(unknown, ref iid, out second) < 0 || second == IntPtr.Zero) return false;
                IntPtr table = Marshal.ReadIntPtr(second);
                var connection = Marshal.GetDelegateForFunctionPointer<PutTimeoutFn>(Marshal.ReadIntPtr(table, PutConnectionTimeoutSlot * IntPtr.Size));
                var transaction = Marshal.GetDelegateForFunctionPointer<PutTimeoutFn>(Marshal.ReadIntPtr(table, PutTransactionTimeoutSlot * IntPtr.Size));
                bool done = connection(second, TimeoutMs) >= 0;
                done &= transaction(second, TimeoutMs) >= 0;
                return done;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (second != IntPtr.Zero) Marshal.Release(second);
                if (unknown != IntPtr.Zero) Marshal.Release(unknown);
            }
        }

        private static void Release(object? com)
        {
            try { if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com); }
            catch { }
        }

        private static void Fail(string what)
        {
            if (Interlocked.Increment(ref _failures) <= 3) DebugLogger.Log("[Aim] " + what);
        }

        // ------------------------------------------------------------------ UI Automation

        private static readonly Guid CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
        private static readonly Guid CUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
        private static readonly Guid IID_IUIAutomation2 = new("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
        private const int PutConnectionTimeoutSlot = 61, PutTransactionTimeoutSlot = 63;

        // Property ids (UIAutomationClient.h).
        private const int BoundingRectangleProperty = 30001, ProcessIdProperty = 30002, ControlTypeProperty = 30003,
            IsEnabledProperty = 30010, IsOffscreenProperty = 30022, IsInvokePatternAvailableProperty = 30031;
        private static readonly int[] CachedProperties =
            { BoundingRectangleProperty, ProcessIdProperty, ControlTypeProperty, IsEnabledProperty, IsOffscreenProperty, IsInvokePatternAvailableProperty };

        // Control type ids.
        private const int ButtonType = 50000, CheckBoxType = 50002, ComboBoxType = 50003, EditType = 50004, HyperlinkType = 50005,
            ListItemType = 50007, MenuItemType = 50011, RadioButtonType = 50013, TabItemType = 50019, TreeItemType = 50024,
            DataItemType = 50029, DocumentType = 50030, SplitButtonType = 50031, WindowType = 50032, HeaderItemType = 50035;

        /// <summary>
        /// Control types that are clicked as a whole: buttons of every kind (taskbar buttons are Buttons), links, the items
        /// of lists, menus, tabs and trees (desktop shortcuts are ListItems in the desktop's list view), rows in File
        /// Explorer's details view (DataItem) and their column headers, and text fields. Anything else counts when it
        /// supports the Invoke pattern (a clickable block in a web page). Text, images, panes and groups do not: the thing
        /// to click is their parent, if anything.
        /// </summary>
        private static readonly int[] ClickableTypes =
        {
            ButtonType, CheckBoxType, ComboBoxType, EditType, HyperlinkType, ListItemType, MenuItemType, RadioButtonType,
            TabItemType, TreeItemType, DataItemType, SplitButtonType, HeaderItemType,
        };

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QueryInterfaceFn(IntPtr self, ref Guid iid, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int PutTimeoutFn(IntPtr self, uint milliseconds);

        // Every interface lists its slots in UIAutomationClient.h's order up to the last one called. The slots not called
        // are placeholders that only keep the order (they are never called, so their signatures do not matter).

        [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomation
        {
            void CompareElements();
            void CompareRuntimeIds();
            void GetRootElement();
            void ElementFromHandle();
            void ElementFromPoint();
            void GetFocusedElement();
            void GetRootElementBuildCache();
            void ElementFromHandleBuildCache();
            [PreserveSig] int ElementFromPointBuildCache(POINT pt, IUIAutomationCacheRequest cacheRequest, out IUIAutomationElement? element);
            void GetFocusedElementBuildCache();
            void CreateTreeWalker();
            [PreserveSig] int get_ControlViewWalker(out IUIAutomationTreeWalker? walker);
            void get_ContentViewWalker();
            void get_RawViewWalker();
            void get_RawViewCondition();
            void get_ControlViewCondition();
            void get_ContentViewCondition();
            [PreserveSig] int CreateCacheRequest(out IUIAutomationCacheRequest? cacheRequest);
        }

        [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationElement
        {
            void SetFocus();
            void GetRuntimeId();
            void FindFirst();
            void FindAll();
            void FindFirstBuildCache();
            void FindAllBuildCache();
            void BuildUpdatedCache();
            void GetCurrentPropertyValue();
            void GetCurrentPropertyValueEx();
            [PreserveSig] int GetCachedPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
        }

        [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationCacheRequest
        {
            [PreserveSig] int AddProperty(int propertyId);
        }

        [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationTreeWalker
        {
            void GetParentElement();
            void GetFirstChildElement();
            void GetLastChildElement();
            void GetNextSiblingElement();
            void GetPreviousSiblingElement();
            void NormalizeElement();
            [PreserveSig] int GetParentElementBuildCache(IUIAutomationElement element, IUIAutomationCacheRequest cacheRequest, out IUIAutomationElement? parent);
        }

        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    }
}
