using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CozyBot
{
    // One text file a day in data\logs. Written from several threads.
    public sealed class Log
    {
        const int DaysKept = 14;
        readonly object gate = new();
        readonly string folder;

        public Log(string folder)
        {
            this.folder = folder;
            Directory.CreateDirectory(folder);
            foreach (FileInfo old in new DirectoryInfo(folder).GetFiles("*.log").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-DaysKept)))
                old.Delete();
        }

        public string Folder => folder;
        public void Info(string text) => Write("info ", text);
        public void Warn(string text) => Write("warn ", text);
        public void Error(string text, Exception e = null) => Write("error", e == null ? text : text + ": " + e);

        void Write(string level, string text)
        {
            DateTime now = DateTime.Now;
            lock (gate)
            {
                // A full disk or a locked file loses the line. Throwing from here would end Streamer.bot.
                try { File.AppendAllText(Path.Combine(folder, now.ToString("yyyy-MM-dd") + ".log"), $"{now:HH:mm:ss} {level} {text}\r\n"); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }

        public string[] Tail(int lines)
        {
            lock (gate)
            {
                var all = new List<string>();
                foreach (string file in Directory.GetFiles(folder, "*.log").OrderByDescending(f => f))
                {
                    all.InsertRange(0, File.ReadAllLines(file));
                    if (all.Count >= lines) break;
                }
                return all.Skip(all.Count - lines).ToArray();
            }
        }
    }
}
