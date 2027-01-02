using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Typing a PC's PIN with the controller: a number pad the directions move over and A presses, X takes the last digit away.
    /// Touch and the mouse press the keys themselves. The rules only; the page draws it.
    /// </summary>
    internal sealed class PinPad
    {
        /// <summary>The keys, three to a row: a digit, or taking one away; a space is no key.</summary>
        public const string Keys = "123456789 0<";
        public const int Columns = 3;
        public const char Delete = '<';

        /// <summary>The key the cursor is on; it starts on the 5, as near as can be to every digit.</summary>
        public int At { get; private set; } = 4;
        public string Typed { get; private set; } = "";
        public bool Full => Typed.Length == HostProtocol.PinLength;

        /// <summary>True when the button is one of the pad's.</summary>
        public bool Handle(PadButton button)
        {
            switch (button)
            {
                case PadButton.Left: Move(-1, 0); return true;
                case PadButton.Right: Move(1, 0); return true;
                case PadButton.Up: Move(0, -1); return true;
                case PadButton.Down: Move(0, 1); return true;
                case PadButton.A: Press(Keys[At]); return true;
                case PadButton.X: Press(Delete); return true;
                default: return false;
            }
        }

        private void Move(int x, int y)
        {
            int column = At % Columns + x, row = At / Columns + y;
            if (column is < 0 or >= Columns || row < 0 || row >= Keys.Length / Columns) return;
            int to = row * Columns + column;
            // Beside the 0 is no key: from the 7 down goes to the 0.
            if (Keys[to] == ' ')
            {
                if (y == 0) return;
                to++;
            }
            At = to;
        }

        /// <summary>A key pressed, wherever the cursor is. False when there is nothing to do for it.</summary>
        public bool Press(char key)
        {
            if (key == Delete)
            {
                if (Typed.Length == 0) return false;
                Typed = Typed[..^1];
                return true;
            }
            if (!char.IsAsciiDigit(key) || Full) return false;
            Typed += key;
            if (Keys.Contains(key)) At = Keys.IndexOf(key);
            return true;
        }

        public void Clear() => Typed = "";
    }
}
