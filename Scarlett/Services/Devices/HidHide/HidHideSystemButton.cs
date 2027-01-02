using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A system button kept from Windows' shell by HidHide (the third-party driver by Nefarius): free while HidHide hides
    /// the device's controller from explorer.exe and ShellHost.exe, the two programs that turn the button into Game Bar.
    /// What it reads comes from HidHide's command line tool (<see cref="HidHideTool"/>), which answers without elevation
    /// (its registry settings don't), and is parsed by <see cref="HidHideState"/>. Read once as Scarlett starts, off the UI
    /// thread: a change to HidHide's lists only reaches a program when it next opens the controller, in practice after a
    /// restart. So a set-up Windows' shell hasn't taken in yet isn't free yet (<see cref="SystemButtonBlock.RestartNeeded"/>,
    /// see <see cref="HidHideSetupRules.Pending"/>), and after a removal of one that was in effect the button stays free
    /// until the shell starts again. Which controller is the
    /// device's is the device's to say (<c>controllerPaths</c>). The set-up from Scarlett is <see cref="Setup"/>, only while
    /// <c>setupOffered</c> says so (the Experimental channel, <see cref="HidHideSetupRules.SetupOffered"/>): otherwise it is
    /// null, so nothing offers it, while the reading at start still decides whether the button is free.
    /// </summary>
    internal sealed class HidHideSystemButton : ISystemButton
    {
        private readonly HidHideSetup _setup;
        private readonly Func<bool> _setupOffered;
        private volatile SystemButtonBlock _block = SystemButtonBlock.Checking;
        private int _started;

        /// <param name="nameKey">The button's name, as a resource key.</param>
        /// <param name="controllerPaths">The instance paths of the device's own controller (HID), as Windows' device manager has them; blocks briefly.</param>
        /// <param name="parentPaths">The USB parents of those paths, which a set-up hides with them; blocks briefly.</param>
        /// <param name="setupOffered">Whether Scarlett offers the set-up now (asked each time, so a channel switch follows).</param>
        internal HidHideSystemButton(string nameKey, Func<IReadOnlyCollection<string>> controllerPaths,
            Func<IReadOnlyCollection<string>, IReadOnlyCollection<string>> parentPaths, Func<bool> setupOffered)
        {
            NameKey = nameKey;
            _setupOffered = setupOffered;
            _setup = new HidHideSetup(controllerPaths, parentPaths);
        }

        public string NameKey { get; }
        public bool Free => _block == SystemButtonBlock.None;
        public SystemButtonBlock Block => _block;
        public event Action? Changed;
        public ISystemButtonSetup? Setup => _setupOffered() ? _setup : null;
        public ISystemButtonSetup? SetupMade => _setup;

        public void Start()
        {
            if (System.Threading.Interlocked.Exchange(ref _started, 1) != 0) return;
            _ = Task.Run(async () =>
            {
                // The set-up's first reading also decides the block, which then holds for the session: later readings
                // (a set-up or removal made now) only take effect after a restart.
                var block = (await _setup.ReadAsync().ConfigureAwait(false)).Block;
                DebugLogger.Log($"[SystemButton] {(block == SystemButtonBlock.None ? "free: HidHide keeps the controller from Windows' shell" : $"not free: {block}")}");
                if (block == _block) return;
                _block = block;
                Changed?.Invoke();
            });
        }
    }
}
