using System;

namespace Scarlett.Services.Library
{
    /// <summary>What the loading screen does about a question of Steam's that waits.</summary>
    internal enum SteamAnswerStep
    {
        /// <summary>Steam's window is being read: no card yet, so none changes under the player's thumb.</summary>
        Reading,
        /// <summary>It can't be answered here: the card says what is asked, and Y shows Steam.</summary>
        InSteam,
        /// <summary>The card has Steam's own options.</summary>
        Options,
        /// <summary>The player picked one, and Steam hasn't shown yet that it got it.</summary>
        OnItsWay,
        /// <summary>Steam still waits a while after that: the card says so, and Y shows Steam. It isn't tried again.</summary>
        NotArrived,
        /// <summary>Steam has the answer: the card goes.</summary>
        Arrived,
    }

    /// <summary>
    /// One question of Steam's at a time, from reading it to Steam having its answer. A press is passed on once, whatever
    /// happens to it. Nothing about it is remembered. The window and the clock are the caller's; it is asked from the launch's
    /// looks and answered from the screen, so it can be used from both at once.
    /// </summary>
    internal sealed class SteamAnswer
    {
        /// <summary>How long the card waits for the reading, and how long an answer may take to arrive.</summary>
        internal static readonly TimeSpan ReadsFor = TimeSpan.FromSeconds(4), ArrivesWithin = TimeSpan.FromSeconds(5);

        private readonly object _lock = new();
        private int _question = -1;
        private DateTime _since, _pickedAt;
        private SteamAnswerStep _step;

        /// <summary>What was read, while it can be answered or is being answered.</summary>
        public FoundDialog? Dialog { get; private set; }

        /// <summary>The option the player picked, -1 for none.</summary>
        public int Picked { get; private set; } = -1;

        /// <summary>The answer Steam has is its Cancel: it ends the start.</summary>
        public bool Cancelled { get { lock (_lock) return _step == SteamAnswerStep.Arrived && Dialog != null && Picked == Dialog.Start; } }

        /// <summary>One look while Steam waits for the player.</summary>
        /// <param name="question">Which of this start's questions it is (<see cref="SteamLaunchLog.Turn"/>): each is read once.</param>
        /// <param name="readable">It is one that can be answered here, with a window to read.</param>
        /// <param name="read">The reading should begin now.</param>
        public SteamAnswerStep Look(int question, bool readable, DateTime now, out bool read)
        {
            lock (_lock)
            {
                read = false;
                if (question != _question)
                {
                    (_question, _since, Dialog, Picked) = (question, now, null, -1);
                    _step = readable ? SteamAnswerStep.Reading : SteamAnswerStep.InSteam;
                    read = readable;
                }
                if (_step == SteamAnswerStep.Reading && now - _since >= ReadsFor) _step = SteamAnswerStep.InSteam;
                if (_step == SteamAnswerStep.OnItsWay && now - _pickedAt >= ArrivesWithin) _step = SteamAnswerStep.NotArrived;
                return _step;
            }
        }

        /// <summary>The reading is over. One that comes too late, or for a question that is gone, changes nothing.</summary>
        public bool Read(int question, FoundDialog? dialog)
        {
            lock (_lock)
            {
                if (question != _question || _step != SteamAnswerStep.Reading) return false;
                Dialog = dialog;
                _step = dialog != null ? SteamAnswerStep.Options : SteamAnswerStep.InSteam;
                return dialog != null;
            }
        }

        /// <summary>The player picked an option: true once, and only while the question can be answered.</summary>
        public bool Pick(int question, int option, DateTime now)
        {
            lock (_lock)
            {
                if (question != _question || _step != SteamAnswerStep.Options || option < 0 || option >= Dialog!.Options.Count) return false;
                (_step, Picked, _pickedAt) = (SteamAnswerStep.OnItsWay, option, now);
                return true;
            }
        }

        /// <summary>Steam's window doesn't show the question any more after the press: Steam has the answer, also when that took longer.</summary>
        public void Gone(int question)
        {
            lock (_lock)
                if (question == _question && _step is SteamAnswerStep.OnItsWay or SteamAnswerStep.NotArrived) _step = SteamAnswerStep.Arrived;
        }
    }
}
