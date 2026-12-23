using System;
using System.IO;
using System.Windows.Forms;

namespace CozyBot.Helper
{
    static class Program
    {
        // This file lives in bot\versions\<version>\.
        public static readonly string Root =
            Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));

        [STAThread]
        static int Main(string[] args)
        {
            // Windows Forms' own error dialog makes a sound.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            switch (args.Length == 1 ? args[0] : "")
            {
                case "popups": Application.Run(new PopupCards()); return 0;
                case "restart": RestartWindow.Run(); return 0;
                default: return 1;
            }
        }
    }
}
