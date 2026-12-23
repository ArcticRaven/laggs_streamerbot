using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // Works out one stream's figures from its rows. Touches no database, so it can run on any thread.
    sealed class FigureMaker
    {
        // Raise this when a calculation below changes, and every stream is worked out again.
        public const int Version = 2;

        public const int CameBackStreams = 3;
        public const int ReturnStreams = 5;
        public const int RaidSize = 5;
        public const int MomentBefore = 5;
        public const int MomentAfter = 10;
        const int RaidWindow = 5;
        const int BeforeRaid = 10;
        const double RaidRise = 1.3;

        readonly StreamRecord stream;
        readonly StreamRows rows;
        readonly ViewerLine line;
        readonly List<Attendance> known;
        readonly List<HashSet<string>> later;

        // later: who attended each of the next streams, nearest first.
        public FigureMaker(StreamRecord stream, StreamRows rows, int attendMinutes, List<HashSet<string>> later)
        {
            this.stream = stream;
            this.rows = rows;
            this.later = later;
            line = new ViewerLine(rows.Samples);
            known = rows.Attendance.Where(a => Attended(a, attendMinutes)).ToList();
        }

        public static bool Attended(Attendance row, int attendMinutes) => row.Minutes >= attendMinutes || row.Messages > 0;

        public StreamFigures Make()
        {
            var figures = new StreamFigures { Id = stream.Id, StartUtc = stream.StartUtc, EndUtc = stream.EndUtc, Version = Version };
            if (rows.Samples.Count == 0 && rows.Attendance.Count == 0) FromTotals(figures);
            else FromRows(figures);
            AddSupport(figures);
            return figures;
        }

        // A purge can remove the detail of old streams. Their summary stays.
        void FromTotals(StreamFigures figures)
        {
            StreamTotals totals = stream.Totals;
            if (totals == null) return;
            if (totals.PeakViewers > 0)
                figures.Whole = new RaidSensitive { TypicalViewers = totals.MedianViewers, PeakViewers = totals.PeakViewers, PeakMinute = totals.PeakMinute };
            figures.Known = totals.Known;
            figures.FirstTime = totals.FirstTime;
            figures.Chatters = totals.Chatters;
            figures.Messages = totals.Messages;
            figures.Follows = totals.Follows;
            if (stream.LengthMinutes > 0) figures.MessagesPerMinute = (double)totals.Messages / stream.LengthMinutes;
        }

        void FromRows(StreamFigures figures)
        {
            figures.Known = known.Count;
            figures.FirstTime = known.Count(a => a.FirstEver);
            figures.Chatters = known.Count(a => a.Messages > 0);
            figures.Messages = rows.Samples.Sum(s => s.Messages);
            if (rows.Samples.Count > 0) figures.MessagesPerMinute = (double)figures.Messages / rows.Samples.Count;
            figures.MinutesInChat = Numbers.Median(known.Select(a => (double)a.Minutes));
            figures.Stay5 = Stayed(known, 5);
            figures.Stay15 = Stayed(known, 15);
            figures.Stay30 = Stayed(known, 30);
            figures.Stay60 = Stayed(known, 60);
            figures.Follows = rows.Events.Count(e => e.Kind == "follow");
            figures.FollowersReturn = ReturnRate(known.Where(a => a.Followed), ReturnStreams);
            figures.Raids = Raids();
            figures.Ads = rows.Events.Where(e => e.Kind == "ad").Select(Ad).ToList();
            figures.Moments = Moments();
            figures.Whole = Viewers(line.Length, known);
            if (RaidThatLiftedViewers() is StreamEvent raid)
                figures.BeforeRaid = Viewers(raid.Minute, known.Where(a => !RaidEvents.Any(r => CameWith(a, r.Minute, r.Minute + RaidWindow))).ToList());
        }

        void AddSupport(StreamFigures figures)
        {
            if (stream.Totals == null) return;
            figures.Subs = stream.Totals.Subs;
            figures.Resubs = stream.Totals.Resubs;
            figures.GiftSubs = stream.Totals.GiftSubs;
            figures.Bits = stream.Totals.Bits;
        }

        RaidSensitive Viewers(int until, List<Attendance> people)
        {
            var viewers = new RaidSensitive
            {
                TypicalViewers = line.Typical(0, until),
                CameBack = ReturnRate(people, CameBackStreams),
                NewViewerReturn = ReturnRate(people.Where(a => a.FirstEver), ReturnStreams)
            };
            for (int minute = 0; minute < until && minute < line.Length; minute++)
            {
                if (line.At(minute) is not int count || count <= (viewers.PeakViewers ?? -1)) continue;
                viewers.PeakViewers = count;
                viewers.PeakMinute = minute;
            }
            return viewers;
        }

        // Someone who arrived 20 minutes before the end had no chance to stay 30, so they are left out of that share.
        double? Stayed(List<Attendance> people, int minutes)
        {
            int last = Math.Max(line.Length - 1, 0);
            var could = people.Where(a => a.FirstMinute + minutes <= last).ToList();
            return Numbers.Share(could.Count(a => a.LastMinute - a.FirstMinute >= minutes), could.Count);
        }

        double? ReturnRate(IEnumerable<Attendance> people, int streams)
        {
            if (later.Count < streams) return null;
            int all = 0, back = 0;
            foreach (Attendance person in people)
            {
                all++;
                if (later.Take(streams).Any(s => s.Contains(person.Viewer))) back++;
            }
            return Numbers.Share(back, all);
        }

        IEnumerable<StreamEvent> RaidEvents => rows.Events.Where(e => e.Kind == "raid_in");

        static bool CameWith(Attendance person, int from, int to) => person.FirstMinute >= from && person.FirstMinute < to;

        // The first minutes, while people are still arriving, can't stand for a whole stream.
        StreamEvent RaidThatLiftedViewers() => RaidEvents.FirstOrDefault(e =>
            e.Amount >= RaidSize && e.Minute >= BeforeRaid && line.Typical(e.Minute - BeforeRaid, e.Minute) is double before && line.Typical(e.Minute + 1, e.Minute + 11) >= before * RaidRise);

        List<RaidFigures> Raids()
        {
            var raids = RaidEvents.ToList();
            if (raids.Count == 0) return new();
            double usual = UsualArrivals(raids);
            return raids.Select((raid, i) =>
            {
                int until = raid.Minute + RaidWindow;
                if (i + 1 < raids.Count) until = Math.Min(until, raids[i + 1].Minute);
                var arrived = known.Where(a => CameWith(a, raid.Minute, until)).ToList();
                return new RaidFigures
                {
                    Minute = raid.Minute,
                    Size = raid.Amount,
                    Arrivals = (int)Math.Round(Math.Max(0, arrived.Count - usual * (until - raid.Minute) / RaidWindow)),
                    Stayed = Stayed(arrived, 15),
                    CameBack = ReturnRate(arrived, ReturnStreams)
                };
            }).ToList();
        }

        // New faces per 5 minutes when no raid is arriving.
        double UsualArrivals(List<StreamEvent> raids)
        {
            var counts = new double[line.Length / RaidWindow + 1];
            foreach (Attendance person in known)
                if (person.FirstMinute / RaidWindow < counts.Length) counts[person.FirstMinute / RaidWindow]++;
            return Numbers.Median(counts.Where((_, i) => !raids.Any(r =>
                (i + 1) * RaidWindow > r.Minute && i * RaidWindow < r.Minute + RaidWindow))) ?? 0;
        }

        AdFigures Ad(StreamEvent ad)
        {
            int over = ad.Minute + (int)Math.Ceiling(ad.Amount / 60.0);
            return new AdFigures { Minute = ad.Minute, Seconds = ad.Amount, Change = line.Change(ad.Minute, 5, over, 5) };
        }

        List<Moment> Moments()
        {
            var moments = new List<Moment>();
            foreach (StreamEvent e in rows.Events)
                if (Markers.IsMarker(e.Kind) && line.Change(e.Minute, MomentBefore, e.Minute + 1, MomentAfter) is double change)
                    moments.Add(new Moment { Kind = e.Kind, Minute = e.Minute, Change = change });
            return moments;
        }
    }
}
