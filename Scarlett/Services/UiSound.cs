using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// Navigation sounds for Scarlett's own controller-driven UI. Silent when the user turns sounds off
    /// (ElementSoundPlayer.State is Off), and plays each kind of sound at most once per 50 ms so fast
    /// scrolling doesn't stack them.
    /// </summary>
    public static class UiSound
    {
        private const long MinGapMs = 50;
        private static readonly Dictionary<ElementSoundKind, long> LastPlayed = new();

        public static void Play(ElementSoundKind kind)
        {
            long now = Environment.TickCount64;
            if (LastPlayed.TryGetValue(kind, out long last) && now - last < MinGapMs) return;
            LastPlayed[kind] = now;
            try { ElementSoundPlayer.Play(kind); } catch { }
        }
    }
}
