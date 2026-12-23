using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // A way to sort streams into groups, such as by weekday.
    sealed class Grouping
    {
        public static readonly IReadOnlyList<Grouping> All = new[]
        {
            new Grouping("type", "Stream type", s => One(s.Type), g => g + " streams"),
            new Grouping("category", "Main category", s => One(MainCategory(s)), g => "Streams in " + g),
            new Grouping("weekday", "Weekday", s => One(s.Weekday.ToString()), g => g + " streams"),
            new Grouping("hour", "Start hour", s => One($"{s.LocalStartMinute / 60:00}:00"), g => $"Streams that started in the {g} hour"),
            new Grouping("length", "Length", s => One(Length(s.LengthMinutes)), g => "Streams of " + g),
            new Grouping("tag", "Tag", s => s.Segments.SelectMany(p => p.Tags).Distinct(StringComparer.OrdinalIgnoreCase), g => "Streams tagged " + g)
        };

        readonly Func<StreamRecord, IEnumerable<string>> groupsOf;
        readonly Func<string, string> describe;

        Grouping(string key, string label, Func<StreamRecord, IEnumerable<string>> groupsOf, Func<string, string> describe)
        {
            Key = key;
            Label = label;
            this.groupsOf = groupsOf;
            this.describe = describe;
        }

        public string Key { get; }
        public string Label { get; }

        public string Describe(string group, bool clock24) => describe(NameOf(group, clock24));

        // Hours are grouped as 19:00 whatever clock she uses, so a dismissed suggestion stays dismissed.
        public string NameOf(string group, bool clock24)
        {
            if (Key != "hour" || clock24) return group;
            int hour = int.Parse(group.Substring(0, 2));
            return $"{(hour % 12 == 0 ? 12 : hour % 12)} {(hour < 12 ? "AM" : "PM")}";
        }

        public static Grouping Find(string key) =>
            All.FirstOrDefault(g => g.Key == key) ?? throw new InvalidValueException("Pick one of the groups in the list.");

        public Dictionary<string, List<PastStream>> Split(IEnumerable<PastStream> streams)
        {
            var groups = new Dictionary<string, List<PastStream>>(StringComparer.OrdinalIgnoreCase);
            foreach (PastStream stream in streams)
                foreach (string group in groupsOf(stream.Record))
                {
                    if (!groups.TryGetValue(group, out List<PastStream> list)) groups[group] = list = new List<PastStream>();
                    list.Add(stream);
                }
            return groups;
        }

        static IEnumerable<string> One(string group) => string.IsNullOrEmpty(group) ? Array.Empty<string>() : new[] { group };

        // The one that was on longest.
        public static string MainCategory(StreamRecord stream) => stream.Segments
            .GroupBy(s => s.Category)
            .OrderByDescending(g => g.Sum(s => ((s.EndUtc ?? stream.EndUtc ?? DateTime.UtcNow) - s.StartUtc).TotalMinutes))
            .Select(g => g.Key).FirstOrDefault();

        static string Length(int minutes) => minutes switch
        {
            < 120 => "under 2 hours",
            < 180 => "2 to 3 hours",
            < 240 => "3 to 4 hours",
            _ => "4 hours or more"
        };
    }
}
