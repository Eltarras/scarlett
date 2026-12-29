using System;
using Mapping = Scarlett.Services.Devices.AllyChipWrites.PairMapping;

namespace Scarlett.Services.Devices
{
    /// <summary>How writing M1 and M2 to an X20's controller went last, for the panel.</summary>
    internal enum X20BackButtonState
    {
        /// <summary>Nothing was tried since Scarlett started, or the buttons are the controller's own again.</summary>
        NotTried,
        /// <summary>The controller took them. Whether they then do as told only a player can see.</summary>
        Taken,
        NotFound,
        NotReady,
        Refused,
    }

    /// <summary>An X20's controller, open for as long as one write takes.</summary>
    internal interface IX20Chip : IDisposable
    {
        /// <summary>For the log: "0B05:1B4C MI_02".</summary>
        string Ids { get; }
        /// <summary>It answers that it is ready (the greeting and question the lights ask with too).</summary>
        bool Ready();
        /// <summary>Send one feature report. Null: taken; else Windows' error number.</summary>
        int? Send(byte[] report);
    }

    /// <summary>
    /// M1 and M2 on the ROG Xbox Ally X20 (<see cref="AllyRemapping"/>). One report is ever sent: command 0x02 for the pair
    /// 0x08, the back buttons. With Scarlett's mapping, or to give them back with the one the controller comes with
    /// (<see cref="AllyFactoryLayout"/>).
    /// <para>
    /// Unlike on the other Allys (<see cref="AllyChipWrites"/>), the gamepad mode isn't sent before it. The newer Linux
    /// driver says that a mode change resets every button mapping to its default, and as Scarlett doesn't write the X20's
    /// front buttons, the player's from Armoury Crate would be gone. The price: a mapping written while the controller is
    /// in Armoury Crate's desktop mode may count only there. It is written again every two minutes, after a wake, and when
    /// <see cref="Power.MouseMode"/> has put stuck controls back in gamepad mode.
    /// </para>
    /// Not found or not ready: looked for again at the next write. Refused <see cref="MostRefusals"/> times in a row: left
    /// alone until <see cref="TryAgain"/>. Called under AllyController's lock. Unverified on a device: nobody at Scarlett has
    /// an X20. Pure: the tests check it.
    /// </summary>
    internal sealed class X20BackButtonWriter
    {
        internal const int MostRefusals = 3;
        /// <summary>Between two looks for a controller that isn't there or not ready, as the buttons are given back.</summary>
        internal const int LookAgainMs = 330;

        private readonly Func<IX20Chip?> _open;
        private readonly Func<string> _seen;
        private readonly Action<string> _log;
        private readonly Action<int> _sleep;
        private readonly Action<bool> _onController;
        private readonly Action _changed;
        private Mapping? _written;
        private int _refusals;
        private string? _said;
        private volatile X20BackButtonState _state;

        /// <param name="open">The controller, or null when it isn't found.</param>
        /// <param name="seen">For the log: the ASUS devices Windows has, when the controller isn't found.</param>
        /// <param name="onController">Scarlett's mapping is on the controller (true), or its own is back (false).</param>
        /// <param name="changed"><see cref="State"/> changed.</param>
        internal X20BackButtonWriter(Func<IX20Chip?> open, Func<string> seen, Action<string> log, Action<int> sleep,
            Action<bool> onController, Action changed) =>
            (_open, _seen, _log, _sleep, _onController, _changed) = (open, seen, log, sleep, onController, changed);

        /// <summary>Read on any thread.</summary>
        internal X20BackButtonState State => _state;
        /// <summary>It refused too often: nothing more is sent until <see cref="TryAgain"/>.</summary>
        internal bool GivenUp => _refusals >= MostRefusals;

        /// <summary>
        /// Bring M1 and M2 to <paramref name="want"/>, if they aren't there or with <paramref name="force"/> (the
        /// controller may have lost it). <paramref name="what"/>: the mapping in words, for the log.
        /// </summary>
        internal void Write(Mapping want, string what, bool force)
        {
            if (GivenUp || (!force && _written == want)) return;
            using var chip = _open();
            if (!Answers(chip)) return;
            bool news = _written != want || _state != X20BackButtonState.Taken;
            if (chip!.Send(AllyChipReports.Mapping(AllyChipReports.BackPair, want)) is int error)
            {
                _written = null;
                _refusals++;
                Say($"refused {what}, error {error} ({_refusals} of {MostRefusals})"
                    + (GivenUp ? ". Nothing more is sent until the option is turned off and on, or Scarlett starts again" : ""));
                Set(X20BackButtonState.Refused);
                return;
            }
            _refusals = 0;
            _written = want;
            if (news) Say($"took {what} (one report, the back button pair; the gamepad mode isn't sent on an X20)");
            _onController(true);
            Set(X20BackButtonState.Taken);
        }

        /// <summary>
        /// Put back the mapping M1 and M2 come with, under which Armoury Crate knows them. Asked for up to
        /// <paramref name="tries"/> times while <paramref name="still"/> holds. False: not done, so Scarlett's may still be there.
        /// </summary>
        internal bool GiveBack(int tries, Func<bool> still)
        {
            _written = null;
            for (int left = tries; ; )
            {
                using (var chip = _open())
                    if (Answers(chip))
                    {
                        if (chip!.Send(AllyFactoryLayout.BackButtons()) is int error)
                        {
                            Say($"refused its own M1 and M2 mapping, error {error}, so Scarlett's may still be on it");
                            Set(X20BackButtonState.Refused);
                            return false;
                        }
                        Say("took its own M1 and M2 mapping back: Scarlett sends it nothing more");
                        _refusals = 0;
                        _onController(false);
                        Set(X20BackButtonState.NotTried);
                        return true;
                    }
                if (--left <= 0 || !still()) return false;
                _sleep(LookAgainMs);
            }
        }

        /// <summary>The player turned the option on or off: what went wrong before no longer counts.</summary>
        internal void TryAgain()
        {
            (_refusals, _written, _said) = (0, null, null);
            Set(X20BackButtonState.NotTried);
        }

        /// <summary>The controller is there and ready; says so, or why nothing is sent.</summary>
        private bool Answers(IX20Chip? chip)
        {
            if (chip == null)
            {
                Trouble($"the controller wasn't found, nothing is sent. ASUS devices in Windows: {_seen()}", X20BackButtonState.NotFound);
                return false;
            }
            _ids = chip.Ids;
            if (chip.Ready()) return true;
            Trouble("never answered ready, nothing is sent", X20BackButtonState.NotReady);
            return false;
        }

        private string? _ids;

        private void Trouble(string line, X20BackButtonState state)
        {
            _written = null;
            Say(line);
            Set(state);
        }

        /// <summary>Once per line in a row: the write is tried again every two minutes.</summary>
        private void Say(string line)
        {
            if (line == _said) return;
            _said = line;
            _log($"[Ally] X20 back buttons: {(line.StartsWith("the controller wasn't", StringComparison.Ordinal) ? "" : $"{_ids} ")}{line}");
        }

        private void Set(X20BackButtonState state)
        {
            if (_state == state) return;
            _state = state;
            _changed();
        }
    }
}
