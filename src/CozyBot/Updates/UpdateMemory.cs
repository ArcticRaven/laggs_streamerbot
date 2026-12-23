using System;
using System.Collections.Generic;
using System.IO;

namespace CozyBot
{
    public sealed class PendingSwap
    {
        public string From { get; set; }
        public string To { get; set; }
        public bool Back { get; set; }
    }

    // Result: updated, failed, wentBack or refused.
    public sealed class UpdateRow
    {
        public DateTime Utc { get; set; } = DateTime.UtcNow;
        public string From { get; set; }
        public string To { get; set; }
        public string Result { get; set; }
        public string Detail { get; set; }
    }

    // data\updates.json. Kept out of the database, because going back a version or restoring a copy replaces the database.
    public sealed class UpdateMemory
    {
        const int RowsKept = 50;

        public string LastVersion { get; set; }
        public PendingSwap Swap { get; set; }
        public UpdateRelease Release { get; set; }
        public string Skipped { get; set; }
        public bool AfterStream { get; set; }
        public string WaitingForImport { get; set; }
        public DateTime? CheckedUtc { get; set; }
        public DateTime? InstalledUtc { get; set; }
        public List<UpdateRow> History { get; set; } = new();

        public void Add(string from, string to, string result, string detail = null)
        {
            History.Insert(0, new UpdateRow { From = from, To = to, Result = result, Detail = detail });
            if (History.Count > RowsKept) History.RemoveAt(RowsKept);
        }

        public static UpdateMemory Load(string file, Log log)
        {
            if (!File.Exists(file)) return new UpdateMemory();
            try { return Json.Read<UpdateMemory>(File.ReadAllText(file)) ?? new UpdateMemory(); }
            catch (Newtonsoft.Json.JsonException e)
            {
                log.Warn("updates.json couldn't be read, so it starts empty: " + e.Message);
                return new UpdateMemory();
            }
        }
    }
}
