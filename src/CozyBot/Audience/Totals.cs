using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    static class Totals
    {
        public static StreamTotals Of(Store store, int streamId, List<Attendance> rows)
        {
            List<StreamEvent> events = store.Events.Find(e => e.StreamId == streamId).ToList();
            var totals = new StreamTotals
            {
                Known = rows.Count,
                FirstTime = rows.Count(r => r.FirstEver),
                Returning = rows.Count(r => !r.FirstEver),
                Chatters = rows.Count(r => r.Messages > 0),
                WatchMinutes = rows.Sum(r => r.Minutes),
                Follows = Count("follow"),
                Subs = Count("sub"),
                Resubs = Count("resub"),
                GiftSubs = Sum("gift") + Sum("giftbomb"),
                Bits = Sum("cheer"),
                Raids = Count("raid_in"),
                RaidViewers = Sum("raid_in"),
                AdBreaks = Count("ad"),
                AdSeconds = Sum("ad"),
                FocusRounds = Count("focus_work"),
                ModActions = store.ModLog.Count(m => m.StreamId == streamId && m.Action != "watched")
            };
            AddSamples(totals, store.Samples.Find(s => s.StreamId == streamId).ToList());
            return totals;

            int Count(string kind) => events.Count(e => e.Kind == kind);
            int Sum(string kind) => events.Where(e => e.Kind == kind).Sum(e => e.Amount);
        }

        static void AddSamples(StreamTotals totals, List<Sample> samples)
        {
            totals.Messages = samples.Sum(s => s.Messages);
            bool twitch = samples.Any(s => s.Viewers != null);
            var counted = samples.Select(s => (s.Minute, Viewers: twitch ? s.Viewers : s.YouTubeViewers)).Where(s => s.Viewers != null)
                .Select(s => (s.Minute, Viewers: s.Viewers.Value)).OrderBy(s => s.Viewers).ThenByDescending(s => s.Minute).ToList();
            if (counted.Count == 0) return;
            int middle = counted.Count / 2;
            totals.MedianViewers = counted.Count % 2 == 1 ? counted[middle].Viewers : (counted[middle - 1].Viewers + counted[middle].Viewers) / 2.0;
            totals.AverageViewers = counted.Average(s => s.Viewers);
            totals.PeakViewers = counted[counted.Count - 1].Viewers;
            totals.PeakMinute = counted[counted.Count - 1].Minute;
        }
    }
}
