using System;
using Scarlett.Models;

namespace Scarlett.Services.Devices
{
    // What a handheld can do, one small interface each (see IHandheld). Plain values, enums and resource keys only:
    // how a capability is shown is the page's business, so a new device never needs a UI change to be offered it.

    /// <summary>The firmware's fan profiles: which one the fans follow, chosen in Settings and the in-game menu.</summary>
    internal interface IThermalControl
    {
        /// <summary>The firmware offers the profiles. Checked once, the first time it is asked (it may ask the firmware).</summary>
        bool Available { get; }
        /// <summary>The choices in the order they are stepped through: the id saved in settings, the mode it stands for, its label's resource key.</summary>
        (string Id, string Mode, string Key)[] Choices { get; }
        /// <summary>Choose a profile by its id. Returns an error to show, or null.</summary>
        string? Set(string? id);
        /// <summary>A saved choice as one of <see cref="Choices"/>' ids: the default for anything unknown.</summary>
        string Normalize(string? id);
        /// <summary>The label's resource key for a saved choice.</summary>
        string KeyFor(string? id);
        /// <summary>Why the profiles can't be chosen on this device although it has them (a resource key), or null.</summary>
        string? UnsupportedReasonKey { get; }
        /// <summary>The resource key of the line under the row that says what the choices do on this device.</summary>
        string DescriptionKey => "FanModeDescription";
    }

    /// <summary>A limit the battery stops charging at, kinder to it on a device that is mostly plugged in.</summary>
    internal interface IChargeLimit
    {
        /// <summary>The limits offered (percent), lowest first.</summary>
        int[] Choices { get; }
        /// <summary>Write a limit. True when the device took it.</summary>
        bool Set(int percent);
        /// <summary>Why the limit can't be set on this device although it has one (a resource key), or null.</summary>
        string? UnsupportedReasonKey { get; }
        /// <summary>The resource key of the line under the row that says what the limits do on this device.</summary>
        string DescriptionKey => "60Percent80Percent100PercentLowerIsKinder";
    }

    /// <summary>The device's own temperature and fan readings. Each is null while the device doesn't report it.</summary>
    internal interface ISensorReadings
    {
        /// <summary>°C.</summary>
        int? CpuTemperature { get; }
        /// <summary>°C.</summary>
        int? GpuTemperature { get; }
        /// <summary>Revolutions per minute.</summary>
        int? FanRpm { get; }
    }

    /// <summary>
    /// The built-in controller switched off and back on: around a sleep with a game frozen, and while download mode is
    /// dark. Every method blocks: call them off the UI thread.
    /// </summary>
    internal interface IControllerPower
    {
        /// <summary>The controller was found (asked of the hardware the first time; takes a few milliseconds).</summary>
        bool Present { get; }
        /// <summary>Scarlett switched the controller off and hasn't switched it on again, in this run or one that crashed.</summary>
        bool IsOff { get; }
        /// <summary>Switch the controller off. True when it went off (it stays off until <see cref="TurnOn"/>).</summary>
        bool TurnOff();
        /// <summary>
        /// Undo <see cref="TurnOff"/>, and bring back a controller left off some other way. <paramref name="post"/> runs the
        /// follow-up work that belongs on the UI thread there (the shape of the host event bus's post); null runs it here.
        /// </summary>
        void TurnOn(Action<Action>? post);
        /// <summary>Restarting only the gamepad, in Windows, can be set up here (false while that is still being checked).</summary>
        bool RestartTasksAvailable { get; }
        /// <summary>That restart is set up (false while that is still being checked).</summary>
        bool RestartTasksInstalled { get; }
        /// <summary>Start a restart of only the gamepad. True when it was started.</summary>
        bool StartRestart();
    }

    /// <summary>Which edge of the screen a device's power button is nearest to.</summary>
    internal enum HintSide { Left, Right }

    /// <summary>The power button as Enhanced sleep sees it: whether its presses can be told apart, and where it is.</summary>
    internal interface IPowerButton
    {
        /// <summary>The device's part of whether Enhanced sleep can run here (living room and development preview are the caller's).</summary>
        bool CanRun { get; }
        /// <summary>The model has an Xbox button, or null when the model isn't known.</summary>
        bool? HasXboxButton { get; }
        /// <summary>
        /// A device whose button may only be seen through Windows' power events, depending on the model: the family
        /// PowerButtonAccess.NeedsTrace judges.
        /// </summary>
        bool NeedsTraceFamily { get; }
        /// <summary>How far in from <see cref="HintEdgeSide"/> the sleep screen's hint is centred, as a share of the screen's width.</summary>
        double HintInset { get; }
        /// <summary>The edge of the screen the power button is on.</summary>
        HintSide HintEdgeSide { get; }
    }

    /// <summary>The lights around the sticks, where Scarlett knows how to set them.</summary>
    internal interface IStickLighting
    {
        /// <summary>Scarlett can set this model's lights.</summary>
        bool Supported { get; }
        /// <summary>Download mode's screen-off: dark with the screen, back after. Blocks for a few milliseconds.</summary>
        void SetDark(bool dark);
        /// <summary>Why the lights can't be set on this device although it has them (a resource key), or null.</summary>
        string? UnsupportedReasonKey { get; }
        /// <summary>A note under the lighting switch (a resource key), such as it being experimental here, or null.</summary>
        string? NoteKey { get; }
        /// <summary>How the lights are set on the controller itself (AllyLighting does the rest), or null where Scarlett can't.</summary>
        IControllerLights? Controller { get; }
    }

    /// <summary>
    /// Vibration strength on a controller that takes only that (no dead zones), from the shared vibration settings
    /// (ControllerFeel's percent steps, a default and per-game values). The Ally's is part of <see cref="IControllerConfig.Feel"/>.
    /// </summary>
    internal interface IVibrationStrength
    {
        /// <summary>A note for the vibration row (a resource key), such as it being experimental here, or null.</summary>
        string? NoteKey { get; }
        /// <summary>The user changed a vibration strength on this device (before it is saved): from now on the stored values are this device's to write.</summary>
        void UserChanged();
        /// <summary>
        /// The strength for the context in front, in percent (null or 100: the device's own). Called on every context
        /// change and settings save: writes, off the calling thread, only when it differs from what was last written,
        /// and only values the user picked on this device.
        /// </summary>
        void Apply(int? percent);
    }

    /// <summary>What the built-in controller's own chip takes from Scarlett, and which of its inputs are its own.</summary>
    internal interface IControllerConfig
    {
        /// <summary>The chip remaps buttons itself, back buttons included.</summary>
        bool HardwareRemapping { get; }
        /// <summary>The chip takes trigger actuation points (may ask the chip the first time).</summary>
        bool TriggerRanges { get; }
        /// <summary>The chip takes dead zones and vibration strength (may ask the chip the first time).</summary>
        bool Feel { get; }
        /// <summary>One of the controller's back buttons.</summary>
        bool IsBackButton(GamepadInputId id);
        /// <summary>A gamepad with these USB ids is this device's own controller, not one plugged in.</summary>
        bool IsBuiltInGamepad(ushort vendorId, ushort productId);
        /// <summary>Vibration strength alone, where the controller takes it without the dead zones of <see cref="Feel"/>; null otherwise.</summary>
        IVibrationStrength? Vibration { get; }
    }

    /// <summary>The device's extra front buttons, as far as Scarlett handles them.</summary>
    internal interface IDeviceButtons
    {
        /// <summary>The family the buttons' names and limits follow (the living-room case is the caller's).</summary>
        DeviceButtonFamily? Family { get; }
        /// <summary>The buttons are the maker's software's while it is in control: Scarlett leaves them alone until it has the device.</summary>
        bool OemOwnsButtonsWhileOemInControl { get; }
        /// <summary>The button that opens Scarlett's menu over a game, by its name on the device.</summary>
        string MenuButtonName { get; }
        /// <summary>
        /// The device's system button (the Xbox Allys' Xbox button), which Windows' shell takes before any app, or null
        /// for a device without one.
        /// </summary>
        ISystemButton? SystemButton { get; }
    }

    /// <summary>
    /// A system button Windows' shell takes before any app (it opens Game Bar on the Xbox Allys' Xbox button). It is
    /// free for Scarlett while something keeps it from the shell: then Windows no longer reacts to it, and Scarlett reads
    /// it and runs what Settings → Controller sets for it. How it is kept from the shell (a driver today) is the
    /// implementation's business, so another driver or device only needs an implementation of its own.
    /// </summary>
    internal interface ISystemButton
    {
        /// <summary>The button's name, as a resource key ("DeviceButtonXbox").</summary>
        string NameKey { get; }
        /// <summary>The button is free for Scarlett now: <see cref="Block"/> is <see cref="SystemButtonBlock.None"/>.</summary>
        bool Free { get; }
        /// <summary>Why it isn't free (<see cref="SystemButtonBlock.Checking"/> until <see cref="Start"/> has read it).</summary>
        SystemButtonBlock Block { get; }
        /// <summary>
        /// Read whether it is free, once, off the UI thread; <see cref="Changed"/> follows. What is read holds for the
        /// session: a change of the driver's settings only reaches Windows' shell after a restart.
        /// </summary>
        void Start();
        /// <summary>Raised (on a pool thread) when <see cref="Block"/> has changed.</summary>
        event Action? Changed;
    }
}
