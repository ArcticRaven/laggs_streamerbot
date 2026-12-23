using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // Who is at the current stream. Someone is stored once they count as attending;
    // until then they are only in memory.
    public sealed class Attendees
    {
        const int EmotesKept = 20;
        const int EmotesHeld = 40;
        const int RaidMinutes = 5;

        readonly Bot bot;
        readonly Dictionary<string, Seat> seats = new();
        int? raidMinute;

        sealed class Seat
        {
            public Attendance Row;
            public int FocusBefore;
            public bool Changed;
        }

        public Attendees(Bot bot) => this.bot = bot;

        public void Open()
        {
            seats.Clear();
            int stream = bot.Live.StreamId;
            foreach (Attendance row in bot.Store.Attendance.Find(a => a.StreamId == stream))
                seats[row.Viewer] = new Seat { Row = row, FocusBefore = (bot.Viewers.Find(row.Viewer)?.FocusSessions ?? 0) - row.Focus };
            raidMinute = bot.Store.Events.Find(e => e.StreamId == stream).Where(e => e.Kind == "raid_in").Max(e => (int?)e.Minute);
        }

        public void Close()
        {
            Save();
            seats.Clear();
        }

        public void Raided() => raidMinute = bot.Live.Minute;

        // The row to change for someone who is here now. Null while offline or when they aren't counted.
        public Attendance Of(Viewer viewer)
        {
            if (bot.Live.Stream == null || !viewer.Counted) return null;
            int minute = bot.Live.Minute;
            if (!seats.TryGetValue(viewer.Key, out Seat seat)) seats[viewer.Key] = seat = Arrive(viewer, minute);
            seat.Row.LastMinute = minute;
            seat.Changed = true;
            return seat.Row;
        }

        Seat Arrive(Viewer viewer, int minute) => new()
        {
            FocusBefore = viewer.FocusSessions,
            Row = new Attendance
            {
                Id = Attendance.IdFor(bot.Live.StreamId, viewer.Key),
                StreamId = bot.Live.StreamId,
                Viewer = viewer.Key,
                FirstMinute = minute,
                FirstEver = viewer.Streams == 0 || viewer.Streams == 1 && viewer.LastStreamId == bot.Live.StreamId,
                AfterRaid = minute - raidMinute <= RaidMinutes
            }
        };

        public void SetSub(string viewerKey, string kind)
        {
            if (!seats.TryGetValue(viewerKey, out Seat seat)) return;
            seat.Row.Sub = kind;
            seat.Changed = true;
        }

        public static void AddEmotes(Attendance row, IReadOnlyList<string> emotes)
        {
            foreach (string emote in emotes)
            {
                if (string.IsNullOrEmpty(emote)) continue;
                row.Emotes.TryGetValue(emote, out int count);
                row.Emotes[emote] = count + 1;
            }
            if (row.Emotes.Count > EmotesHeld) KeepTopEmotes(row);
        }

        static void KeepTopEmotes(Attendance row) =>
            row.Emotes = row.Emotes.OrderByDescending(e => e.Value).Take(EmotesKept).ToDictionary(e => e.Key, e => e.Value);

        public void Save()
        {
            var changed = new List<Attendance>();
            foreach (Seat seat in seats.Values)
            {
                CountFocus(seat);
                if (!seat.Changed || !Attended(seat.Row)) continue;
                changed.Add(seat.Row);
                seat.Changed = false;
            }
            if (changed.Count > 0) bot.Store.Attendance.Upsert(changed);
        }

        // The focus timer counts sessions on the viewer; the difference belongs to this stream.
        void CountFocus(Seat seat)
        {
            if (bot.Viewers.Find(seat.Row.Viewer) is not Viewer viewer) return;
            int focus = viewer.FocusSessions - seat.FocusBefore;
            if (focus == seat.Row.Focus) return;
            seat.Row.Focus = focus;
            seat.Changed = true;
        }

        bool Attended(Attendance row) => row.Messages > 0 || row.Minutes >= bot.Options.General.AttendMinutes;

        public void Remove(string viewerKey)
        {
            seats.Remove(viewerKey);
            bot.Store.Attendance.Delete(Attendance.IdFor(bot.Live.StreamId, viewerKey));
        }
    }
}
