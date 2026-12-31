using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>What a start went through, with the time since Play of each step, for the loading screen's Details. No WinUI here.</summary>
    internal sealed class StartSteps
    {
        /// <summary>As many as fit beside a question. The oldest go first.</summary>
        internal const int Most = 7;

        private readonly List<(TimeSpan At, string Text)> _steps = new();

        public IReadOnlyList<(TimeSpan At, string Text)> All => _steps;

        /// <summary>
        /// Notes a step. The same one with another number in it ("Updating 38 %") stays one step, with the newest number and
        /// its first time. True when there is something new to show.
        /// </summary>
        public bool Note(string text, TimeSpan at)
        {
            text = text.TrimEnd('…', '.', ' ');
            if (text.Length == 0) return false;
            if (_steps.Count > 0 && _steps[^1] is var last && Plain(last.Text) == Plain(text))
            {
                if (last.Text == text) return false;
                _steps[^1] = (last.At, text);
                return true;
            }
            _steps.Add((at, text));
            if (_steps.Count > Most) _steps.RemoveAt(0);
            return true;
        }

        private static string Plain(string text) => new(text.Where(c => !char.IsDigit(c)).ToArray());
    }
}
