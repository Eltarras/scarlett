using Microsoft.UI.Dispatching;
using System;

namespace Scarlett.Services
{
    /// <summary>
    /// A UI thread's queue as a plain "post this" action, for the device capabilities, which take no UI framework types
    /// (Services/Devices). Work the queue refuses (it is shutting down) runs on the calling thread instead, as the callers
    /// did with TryEnqueue before.
    /// </summary>
    internal static class DispatcherPost
    {
        internal static Action<Action>? To(DispatcherQueue? ui) =>
            ui == null ? null : work => { if (!ui.TryEnqueue(() => work())) work(); };
    }
}
