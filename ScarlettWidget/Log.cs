using System;
using System.IO;
using Windows.Storage;

namespace ScarlettWidget
{
    /// <summary>Small log in the widget's LocalState folder (widget.log), for debugging over SSH.</summary>
    internal static class Log
    {
        private static readonly object Gate = new object();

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
