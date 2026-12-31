using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// FreeSync on Windows' main screen, for VRR among the refresh rates (<see cref="VrrRules"/>). Only on the Experimental
    /// channel and not on a living-room PC; anywhere else, or when it isn't certain which of the driver's screens is the
    /// main one, it reads as unsupported and nothing is written.
    /// </summary>
    public static unsafe partial class AmdGraphics
    {
        internal const string FreeSyncName = VrrRules.Name;

        /// <param name="Min">The lowest refresh rate VRR covers (Hz); 0 when the screen doesn't say.</param>
        public sealed record Sync(bool Supported, bool On, int Min = 0, int Max = 0);

        /// <summary>VRR is among the refresh rates: the Experimental channel.</summary>
        internal static bool FreeSyncOffered => ExperimentalFeatures.IsOn(ExperimentalFeature.VariableRefreshRate);

        /// <summary>
        /// FreeSync as it is, for putting it back: also on the Stable channel, where <see cref="Read"/> has none to offer,
        /// while a preset's change is still to be put back.
        /// </summary>
        internal static Sync FreeSyncToPutBack()
        {
            if (FreeSyncOffered) return Read().FreeSync;
            lock (Gate) return FreeSync(null);
        }

        // Said in the log once and again when it differs: it is read every few seconds.
        private static string? _freeSyncLogged;

        /// <summary>
        /// Turns FreeSync on or off. The driver's own state decides afterwards, not its answer to the write: one that says
        /// yes and changes nothing counts as turned down, and is tried again like any other (<see cref="IsPending"/>).
        /// </summary>
        /// <inheritdoc cref="SetRsr"/>
        internal static string? SetFreeSync(bool on, bool background = false) =>
            Change(() => FreeSync(on).Supported, FreeSyncName, background, wanted: new(on, null));

        /// <summary>A FreeSync change still waiting is dropped, and the next read asks the driver.</summary>
        internal static void DropFreeSync()
        {
            lock (Gate)
            {
                Waiting.Remove(FreeSyncName);
                _cached = null;
            }
        }

        /// <summary><see cref="SetFreeSync"/> for <see cref="VrrRules.Choose"/>.</summary>
        internal static FreeSyncAnswer AskFreeSync(bool on, bool background = false)
        {
            string? error = SetFreeSync(on, background);
            var answer = error != null ? FreeSyncAnswer.Refused : IsPending(FreeSyncName) ? FreeSyncAnswer.Later : FreeSyncAnswer.Taken;
            DebugLogger.Log($"[VRR] FreeSync {(on ? "on" : "off")}: {answer switch { FreeSyncAnswer.Taken => "taken", FreeSyncAnswer.Later => "turned down, to be tried again", _ => "turned down" }}");
            return answer;
        }

        /// <summary>
        /// Under <see cref="Gate"/>. IADLXSystem::GetDisplaysServices (3); its GetDisplays (4), list Size (3) and At (11),
        /// GetFreeSync (9); IsSupported 3, IsEnabled 4, SetEnabled 5.
        /// </summary>
        private static Sync FreeSync(bool? on)
        {
            bool offered = FreeSyncOffered;
            var kept = SettingsStore.Data.FreeSyncBefore;
            if (DeviceProfile.IsLivingRoom || (!offered && kept.Count == 0) || !Init()) return NoSync;
            IntPtr services = IntPtr.Zero, list = IntPtr.Zero, sync = IntPtr.Zero;
            var displays = new List<IntPtr>();
            try
            {
                if (MainScreen.Read() is not { } main) return Unavailable("not exactly one main screen");
                if (!VrrRules.MayAsk(offered, kept.TryGetValue(main.Id, out bool before) ? before : null, on)) return NoSync;
                if (!Ok(((delegate* unmanaged<IntPtr, IntPtr*, int>)Vtbl(_system)[3])(_system, &services)) || services == IntPtr.Zero) return Unavailable("no display services");
                if (!Ok(((delegate* unmanaged<IntPtr, IntPtr*, int>)Vtbl(services)[4])(services, &list)) || list == IntPtr.Zero) return Unavailable("no list of screens");

                uint count = ((delegate* unmanaged<IntPtr, uint>)Vtbl(list)[3])(list);
                var screens = new List<DriverScreen>();
                for (uint i = 0; i < count; i++)
                {
                    IntPtr display = IntPtr.Zero;
                    if (!Ok(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Vtbl(list)[11])(list, i, &display)) || display == IntPtr.Zero) continue;
                    displays.Add(display);
                    screens.Add(Screen(display));
                }
                int at = VrrScreen.Match(main.Edid, main.Active, screens);
                if (at < 0) return Unavailable($"the main screen isn't told apart among the driver's {screens.Count} (Windows uses {main.Active})");

                if (!Ok(((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)Vtbl(services)[9])(services, displays[at], &sync)) || sync == IntPtr.Zero) return Unavailable("the screen has no FreeSync settings");
                byte supported = 0;
                int answer = ((delegate* unmanaged<IntPtr, byte*, int>)Vtbl(sync)[3])(sync, &supported);
                if (!Ok(answer) || supported == 0) return Unavailable(Ok(answer) ? "the driver says this screen has no FreeSync" : $"the driver doesn't say whether the screen has FreeSync ({answer})");
                // Not readable: neither on nor off can be shown for it.
                if (Enabled(sync) is not bool now) return Unavailable("the driver doesn't say whether FreeSync is on");

                var range = VrrScreen.Range(main.Edid);
                if (on is bool wanted)
                {
                    bool said = Said("FreeSync " + (wanted ? "on" : "off"), ((delegate* unmanaged<IntPtr, byte, int>)Vtbl(sync)[5])(sync, (byte)(wanted ? 1 : 0)));
                    IntPtr asked = sync;
                    bool has = said && VrrRules.ReadBack(wanted, () => Enabled(asked), () => System.Threading.Thread.Sleep(40));
                    bool? after = has ? wanted : Enabled(sync);
                    DebugLogger.Log($"[VRR] FreeSync was {OnOff(now)}, asked {OnOff(wanted)}, reads {(after is bool a ? OnOff(a) : "nothing")}");
                    if (!has) _refused = true;
                    now = after ?? now;
                }
                string state = $"FreeSync {OnOff(now)}, {(range is { } r ? $"{r.Min}–{r.Max} Hz" : "range unknown")}, screen {at + 1} of {screens.Count}"
                    + $" (maker {screens[at].Maker:X4}, {screens[at].Width}×{screens[at].Height}, EDID from the driver {(string.IsNullOrEmpty(screens[at].Edid) ? "no" : "yes")})";
                Say(state);
                return new Sync(true, now, range?.Min ?? 0, range?.Max ?? 0);
            }
            catch (Exception ex) { return Unavailable(ex.Message); }
            finally
            {
                Release(sync);
                foreach (var display in displays) Release(display);
                Release(list);
                Release(services);
            }
        }

        private static bool? Enabled(IntPtr sync)
        {
            byte enabled = 0;
            return Ok(((delegate* unmanaged<IntPtr, byte*, int>)Vtbl(sync)[4])(sync, &enabled)) ? enabled != 0 : null;
        }

        /// <summary>IADLXDisplay: ManufacturerID 3, EDID 7, NativeResolution 8. The text is the driver's: not freed.</summary>
        private static DriverScreen Screen(IntPtr display)
        {
            var v = Vtbl(display);
            uint maker = 0;
            int w = 0, h = 0;
            byte* edid = null;
            ((delegate* unmanaged<IntPtr, uint*, int>)v[3])(display, &maker);
            if (!Ok(((delegate* unmanaged<IntPtr, byte**, int>)v[7])(display, &edid))) edid = null;
            ((delegate* unmanaged<IntPtr, int*, int*, int>)v[8])(display, &w, &h);
            return new DriverScreen(maker, w, h, edid == null ? null : Marshal.PtrToStringAnsi((IntPtr)edid));
        }

        private static string OnOff(bool on) => on ? "on" : "off";

        private static Sync Unavailable(string why)
        {
            Say("not available: " + why);
            return NoSync;
        }

        private static void Say(string state)
        {
            if (state == _freeSyncLogged) return;
            _freeSyncLogged = state;
            DebugLogger.Log("[VRR] " + state);
        }
    }
}
