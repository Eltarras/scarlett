using System;
using Scarlett.Services.Sleep;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Ally's controller switched off and on: <see cref="ControlsPower"/> (the chip's switch, or only the gamepad's
    /// with <see cref="GamepadRestart"/> set up), found through <see cref="AllyController"/>.
    /// </summary>
    internal sealed class AllyControllerPower : IControllerPower
    {
        public bool Present => AllyController.Present;
        public bool IsOff => ControlsPower.IsOff;
        public bool TurnOff() => ControlsPower.TurnOff();
        public void TurnOn(Action<Action>? post) => ControlsPower.TurnOn(post);
        public bool RestartTasksAvailable => GamepadRestart.Available;
        public bool RestartTasksInstalled => GamepadRestart.Installed;
        public bool StartRestart() => GamepadRestart.Start();
    }
}
