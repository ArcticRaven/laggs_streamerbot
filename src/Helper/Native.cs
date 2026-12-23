using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CozyBot.Helper
{
    static class Native
    {
        const uint ExcludeFromCapture = 0x11;
        const uint ShowBlackInCapture = 0x1;
        const int CornerPreference = 33;
        const int LimitedInformation = 0x1000;

        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("gdi32.dll")] public static extern IntPtr AddFontMemResourceEx(IntPtr font, int size, IntPtr reserved, out int count);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, int length, int flags);

        // Windows before 10 version 2004 can only show the card as a black box in a capture.
        public static void HideFromCapture(IntPtr window)
        {
            if (!SetWindowDisplayAffinity(window, ExcludeFromCapture)) SetWindowDisplayAffinity(window, ShowBlackInCapture);
        }

        // Windows 11 only; older versions ignore it.
        public static void RoundCorners(IntPtr window)
        {
            int round = 2;
            DwmSetWindowAttribute(window, CornerPreference, ref round, sizeof(int));
        }

        public static float ScaleAt(Point point) =>
            GetDpiForMonitor(MonitorFromPoint(point, 2), 0, out uint dpi, out _) == 0 ? dpi / 96f : 1;

        // Also works for a process running as administrator. Null when Windows refuses.
        public static string PathOf(int processId)
        {
            IntPtr process = OpenProcess(LimitedInformation, false, processId);
            if (process == IntPtr.Zero) return null;
            try
            {
                int length = 32767;
                var path = new StringBuilder(length);
                return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        // The real place of a file, whatever link or drive letter it was reached through.
        public static string FinalPath(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var path = new StringBuilder(32767);
            return GetFinalPathNameByHandle(stream.SafeFileHandle, path, path.Capacity, 0) > 0 ? path.ToString() : Path.GetFullPath(file);
        }
    }
}
