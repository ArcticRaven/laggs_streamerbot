using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    sealed class Headline
    {
        public string Key;
        public string Label;
        public Unit Unit;
        public double? Value;
        public string Text;
        public string Tag;
        public double? UsualFrom;
        public double? UsualTo;
        public int BasedOn;
        public string BasedOnType;
        public Locked Locked;
    }

    sealed class MarkerPoint
    {
        public int Minute;
        public string Kind;
        public string Text;
    }

    sealed class Dip
    {
        public int Minute;
        public int Minutes;
        public int From;
        public int To;
        public string Text;
        public List<MarkerPoint> Before;
    }

    // One stream: its numbers against her usual ones, the viewer line, and the dips in it.
    sealed class StreamReport
    {
        const int MinEarlier = 5;
        const int DipMinutes = 5;

        public int Id;
        public DateTime StartUtc;
        public string Date;
        public string Type;
        public string Title;
        public string Category;
        public int LengthMinutes;
        public bool Running;
        public bool Complete;
        public bool Exclude;
        public bool Comparable;
        public string Note;
        public bool RaidAdjusted;
        public int? PeakMinute;
        public List<Headline> Headlines;
        public List<int?> Viewers;
        public List<MarkerPoint> Markers;
        public List<Dip> Dips;
        public List<RaidFigures> Raids;
        public List<AdFigures> Ads;

        // names: viewer key to display name, for raiders.
        public static StreamReport Make(PastStream stream, StreamRows rows, IEnumerable<PastStream> past, IReadOnlyDictionary<string, string> names, Choices choices)
        {
            StreamRecord record = stream.Record;
            Segment last = record.Segments.LastOrDefault();
            var line = new ViewerLine(rows.Samples);
            var markers = rows.Events.Where(e => CozyBot.Markers.IsMarker(e.Kind)).Select(e => Mark(e, names)).ToList();
            var earlier = CozyBot.Comparison.Comparable(past, record.StartUtc.AddDays(-choices.Days), record.StartUtc);
            return new StreamReport
            {
                Id = record.Id,
                StartUtc = record.StartUtc,
                Date = record.LocalDate,
                Type = record.Type,
                Title = last?.Title,
                Category = Grouping.MainCategory(record),
                LengthMinutes = record.EndUtc == null ? line.Length : record.LengthMinutes,
                Running = record.EndUtc == null,
                Complete = record.Complete,
                Exclude = record.Exclude,
                Comparable = record.EndUtc != null && stream.Comparable,
                Note = record.Note ?? "",
                RaidAdjusted = choices.RaidAdjusted && stream.Figures.BeforeRaid != null,
                PeakMinute = stream.Figures.Viewers(choices.RaidAdjusted).PeakMinute,
                Headlines = Metric.All.Select(m => Head(m, stream, earlier, choices.RaidAdjusted)).ToList(),
                Viewers = Enumerable.Range(0, line.Length).Select(line.At).ToList(),
                Markers = markers,
                Dips = FindDips(line, markers),
                Raids = stream.Figures.Raids,
                Ads = stream.Figures.Ads
            };
        }

        static MarkerPoint Mark(StreamEvent e, IReadOnlyDictionary<string, string> names)
        {
            string raider = null;
            if (e.Viewer != null) names.TryGetValue(e.Viewer, out raider);
            return new MarkerPoint { Minute = e.Minute, Kind = e.Kind, Text = CozyBot.Markers.Describe(e, raider) };
        }

        static Headline Head(Metric metric, PastStream stream, List<PastStream> earlier, bool raidAdjusted)
        {
            var head = new Headline { Key = metric.Key, Label = metric.Label, Unit = metric.Unit };
            bool waiting = metric.AfterEnd && stream.Record.EndUtc == null;
            head.Value = waiting ? null : metric.Of(stream, raidAdjusted);
            if (head.Value is not double value)
            {
                head.Locked = Locked.Until(stream.Figures.Next.Count, metric.LaterStreams, "not enough later streams yet");
                head.Text = waiting ? "Counted when the stream ends" : null;
                return head;
            }

            head.Text = metric.Show(value);
            if (stream.Record.EndUtc == null)
            {
                head.Locked = Locked.Because("Compared when the stream ends");
                return head;
            }
            var sameType = Comparison.Values(earlier.Where(s => s.Record.Type == stream.Record.Type), metric, raidAdjusted);
            bool enough = sameType.Count >= MinEarlier;
            List<double> values = enough ? sameType : Comparison.Values(earlier, metric, raidAdjusted);
            head.BasedOn = values.Count;
            head.BasedOnType = enough ? stream.Record.Type : null;
            head.Locked = Locked.Until(values.Count, MinEarlier);
            if (head.Locked != null) return head;

            var usual = new Spread(values);
            head.UsualFrom = usual.UsualFrom;
            head.UsualTo = usual.UsualTo;
            head.Tag = value > usual.UsualTo ? "above" : value < usual.UsualFrom ? "below" : "within";
            return head;
        }

        public static List<Dip> FindDips(ViewerLine line, List<MarkerPoint> markers)
        {
            var dips = new List<Dip>();
            for (int minute = DipMinutes; minute + DipMinutes <= line.Length; minute++)
            {
                if (line.Typical(minute - 10, minute) is not double before) continue;
                double limit = Math.Min(before * 0.8, before - 3);
                int end = minute;
                while (end < line.Length && line.At(end) <= limit) end++;
                if (end - minute < DipMinutes) continue;
                dips.Add(Describe(line, minute, end, before, markers));
                minute = end;
            }
            return dips;
        }

        static Dip Describe(ViewerLine line, int start, int end, double before, List<MarkerPoint> markers)
        {
            var dip = new Dip
            {
                Minute = start,
                Minutes = end - start,
                From = (int)Math.Round(before),
                To = (int)line.Between(start, end).Min(),
                Before = markers.Where(m => m.Minute >= start - 5 && m.Minute <= start).ToList()
            };
            string events = dip.Before.Count == 0
                ? "Nothing was recorded in the 5 minutes before."
                : "In the 5 minutes before: " + Words.List(dip.Before.Select(m => char.ToLowerInvariant(m.Text[0]) + m.Text.Substring(1))) + ".";
            dip.Text = $"Viewers went from {dip.From} to {dip.To} at {start / 60}:{start % 60:00} and stayed low for {Words.Count(dip.Minutes, "minute")}. {events}";
            return dip;
        }
    }
}
