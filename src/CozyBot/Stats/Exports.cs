using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CozyBot
{
    // Spreadsheet files in data\exports. Runs off the loop.
    sealed class Exports
    {
        // Excel reads curly quotes and accents correctly only when the file starts with this mark.
        static readonly UTF8Encoding WithMark = new(true);

        // The details of other kinds can hold a name or something a viewer typed.
        static readonly HashSet<string> KindsWithDetail = new()
        {
            "title", "category", "tags", "mode", "scene", "sub", "resub", "gift", "giftbomb",
            "superchat", "member", "redeem", "poll", "ad", "shared_chat"
        };

        readonly string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        readonly string folder;

        public Exports(string dataFolder)
        {
            folder = Path.Combine(dataFolder, "exports");
            Directory.CreateDirectory(folder);
        }

        public string Folder => folder;
        public List<string> Files { get; } = new();

        StreamWriter Open(string name, params string[] headers)
        {
            string file = $"{name}-{stamp}.csv";
            Files.Add(file);
            var writer = new StreamWriter(Path.Combine(folder, file), false, WithMark);
            Row(writer, headers);
            return writer;
        }

        static void Row(TextWriter writer, params object[] cells) => writer.WriteLine(string.Join(",", cells.Select(Cell)));

        internal static string Cell(object value)
        {
            if (value is DateTime time) return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (value is not string text) return Convert.ToString(value, CultureInfo.InvariantCulture);
            // A title starting with = would run as a formula in the spreadsheet.
            if (text.Length > 0 && "=+-@".IndexOf(text[0]) >= 0) text = "'" + text;
            return text.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        // The way the page shows it: 58% instead of 0.583333.
        static object Amount(Unit unit, double? value) => unit == Unit.Percent && value is double share ? Math.Round(share * 100) + "%" : value;

        public void Write(StreamReport report)
        {
            using (StreamWriter numbers = Open("report", "Number", "Value", "Compared with usual", "Usual from", "Usual to", "Streams compared"))
                foreach (Headline h in report.Headlines) 
                    Row(numbers, h.Label, Amount(h.Unit, h.Value), h.Tag, Amount(h.Unit, h.UsualFrom), Amount(h.Unit, h.UsualTo), h.BasedOn);
            using (StreamWriter viewers = Open("report-viewers", "Minute", "Viewers"))
                for (int i = 0; i < report.Viewers.Count; i++) Row(viewers, i, report.Viewers[i]);
            using (StreamWriter markers = Open("report-markers", "Minute", "What happened"))
                foreach (MarkerPoint m in report.Markers) Row(markers, m.Minute, m.Text);
            if (report.Raids.Count > 0)
            {
                using StreamWriter raids = Open("report-raids", "Minute", "Size", "Arrived", "Here after 15 min", "Came back");
                foreach (RaidFigures r in report.Raids)
                    Row(raids, r.Minute, r.Size, r.Arrivals, Amount(Unit.Percent, r.Stayed), Amount(Unit.Percent, r.CameBack));
            }
            if (report.Ads.Count > 0)
            {
                using StreamWriter ads = Open("report-ads", "Minute", "Seconds", "Change in viewers");
                foreach (AdFigures a in report.Ads) Row(ads, a.Minute, a.Seconds, a.Change);
            }
        }

        public void Write(Comparison comparison)
        {
            using StreamWriter writer = Open("compare", "Group", "Streams", comparison.Label, "Usual from", "Usual to", "Lowest", "Highest");
            Unit unit = comparison.Unit;
            foreach (ComparedGroup g in comparison.Groups)
                Row(writer, g.Name, g.Streams, Amount(unit, g.Spread?.Typical), Amount(unit, g.Spread?.UsualFrom), Amount(unit, g.Spread?.UsualTo),
                    Amount(unit, g.Spread?.Lowest), Amount(unit, g.Spread?.Highest));
        }

        public void Write(List<MomentKind> kinds)
        {
            using StreamWriter writer = Open("moments", "Moment", "Times", "Streams", "Typical change", "Usual from", "Usual to");
            foreach (MomentKind k in kinds) Row(writer, k.Label, k.Moments, k.Streams, k.Change?.Typical, k.Change?.UsualFrom, k.Change?.UsualTo);
        }

        public void Write(Suggestions suggestions)
        {
            using StreamWriter writer = Open("suggestions", "Suggestion", "Streams", "Other streams");
            foreach (Suggestion s in suggestions.Items) Row(writer, s.Text, s.StreamIds.Count, s.OtherStreamIds.Count);
        }

        public void Write(List<ExperimentResult> results)
        {
            using StreamWriter writer = Open("experiments", "Name", "Change", "Number", "Start (UTC)", "Before", "Streams before", "After", "Streams after", "Result");
            foreach (ExperimentResult r in results)
                Row(writer, r.Experiment.Name, r.Experiment.Change, r.Label, r.Experiment.StartUtc, Amount(r.Unit, r.Before?.Typical), r.StreamsBefore,
                    Amount(r.Unit, r.After?.Typical), r.StreamsAfter, r.Verdict ?? r.Locked.Text);
        }

        public void Write(List<GoalProgress> goals)
        {
            using StreamWriter writer = Open("goals", "Number", "Per", "Target", "Now", "Streams", "Reached", "First reached (UTC)");
            foreach (GoalProgress g in goals)
                Row(writer, g.Label, g.Goal.Scope, Amount(g.Unit, g.Goal.Target), Amount(g.Unit, g.Value), g.Streams, g.Reached ? "yes" : "no", g.ReachedUtc);
        }

        public void Write(Community community)
        {
            using StreamWriter writer = Open("community", "List", "Name", "Streams", "Minutes in chat list", "Last seen (UTC)", "Note");
            foreach ((string list, List<CommunityPerson> people) in new[]
            {
                ("Regulars", community.Regulars), ("Almost regulars", community.AlmostRegulars), ("Missing lately", community.MissingLately)
            })
                foreach (CommunityPerson p in people) Row(writer, list, p.Name, p.Streams, p.Minutes, p.LastSeenUtc, p.Text);
        }

        public void WriteStreams(List<PastStream> past, bool raidAdjusted)
        {
            string[] about = { "Stream", "Start (UTC)", "Local date", "Weekday", "Minutes", "Type", "Title", "Category", "Complete", "Left out", "Note" };
            using StreamWriter writer = Open("streams", about.Concat(Metric.All.Select(m => m.Label)).ToArray());
            foreach (PastStream p in past)
            {
                StreamRecord r = p.Record;
                object[] facts =
                {
                    r.Id, r.StartUtc, r.LocalDate, r.Weekday, r.LengthMinutes, r.Type, r.Segments.LastOrDefault()?.Title,
                    Grouping.MainCategory(r), r.Complete ? "yes" : "no", r.Exclude ? "yes" : "no", r.Note
                };
                Row(writer, facts.Concat(Metric.All.Select(m => Amount(m.Unit, m.Of(p, raidAdjusted)))).ToArray());
            }
        }

        // Events are written without names, so a file can't outlast a !forgetme.
        public async Task WriteEverything(List<PastStream> past, bool raidAdjusted, StreamHistory history)
        {
            WriteStreams(past, raidAdjusted);
            using StreamWriter samples = Open("samples", "Stream", "Minute", "Viewers", "Chat list", "Messages", "Chatters", "YouTube viewers");
            using StreamWriter events = Open("events", "Stream", "Time (UTC)", "Minute", "Kind", "Amount", "Detail");
            foreach (PastStream p in past)
            {
                StreamRows rows = await history.Rows(p.Record.Id, false).ConfigureAwait(false);
                foreach (Sample s in rows.Samples) Row(samples, s.StreamId, s.Minute, s.Viewers, s.ChatList, s.Messages, s.Chatters, s.YouTubeViewers);
                foreach (StreamEvent e in rows.Events) Row(events, e.StreamId, e.Utc, e.Minute, e.Kind, e.Amount, KindsWithDetail.Contains(e.Kind) ? e.Detail : null);
            }
        }
    }
}
