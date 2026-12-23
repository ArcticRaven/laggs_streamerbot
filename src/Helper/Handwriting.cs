using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace CozyBot.Helper
{
    // Her font, carried inside this program so nothing has to be installed.
    static class Handwriting
    {
        static readonly PrivateFontCollection fonts = new();

        public static readonly FontFamily Family = Load();

        static FontFamily Load()
        {
            using Stream file = typeof(Handwriting).Assembly.GetManifestResourceStream("laggieo.ttf");
            var bytes = new byte[file.Length];
            file.Read(bytes, 0, bytes.Length);
            // Both keep using this memory, so it is never freed.
            IntPtr memory = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            fonts.AddMemoryFont(memory, bytes.Length);
            // TextRenderer draws with GDI, which has its own list of fonts.
            Native.AddFontMemResourceEx(memory, bytes.Length, IntPtr.Zero, out _);
            return fonts.Families[0];
        }
    }
}
