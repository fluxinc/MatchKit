using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace MatchKit.Tray
{
    internal static class AppIconLoader
    {
        private const string EmbeddedIconResourceName = "MatchKit.Tray.matchkit.ico";

        public static Icon LoadTrayIcon()
        {
            try
            {
                using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedIconResourceName);
                if (stream != null)
                {
                    return new Icon(stream, SystemInformation.SmallIconSize);
                }
            }
            catch
            {
                // Fall back to system icon below.
            }

            return (Icon)SystemIcons.Application.Clone();
        }

        public static Icon LoadFormIcon()
        {
            try
            {
                using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedIconResourceName);
                if (stream != null)
                {
                    return new Icon(stream);
                }
            }
            catch
            {
                // Fall back to system icon below.
            }

            return (Icon)SystemIcons.Application.Clone();
        }
    }
}
