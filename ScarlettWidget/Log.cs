using System;
using System.IO;
using Windows.Storage;

namespace ScarlettWidget
{
    /// <summary>Small log in the widget's LocalState folder (widget.log), for debugging over SSH.</summary>
    internal static class Log
    {
        private static readonly object Gate = new object();
        private static DateTimeOffset? _start;

        /// <summary>
        /// "+1234 ms": time since Windows started the widget's process, to see how much of opening is Windows starting
        /// the widget and how much is the widget and Scarlett. Empty if the start time can't be read.
        /// </summary>
        public static string Since()
        {
            try
            {
                if (_start == null) _start = Windows.System.Diagnostics.ProcessDiagnosticInfo.GetForCurrentProcess().ProcessStartTime;
                return "+" + (long)(DateTimeOffset.Now - _start.Value).TotalMilliseconds + " ms";
            }
            catch { return ""; }
        }

        public static void Write(string line)
        {
            try
            {
                lock (Gate)
                    File.AppendAllText(Path.Combine(ApplicationData.Current.LocalFolder.Path, "widget.log"),
                        "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + line + Environment.NewLine);
            }
            catch { }
        }
    }
}
