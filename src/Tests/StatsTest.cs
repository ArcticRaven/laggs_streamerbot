using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace CozyBot.Tests
{
    public class StatsTest
    {
        [Fact]
        public void Numbers_come_from_the_rows_stay_locked_until_there_are_enough_and_suggestions_come_and_go()
        {
            StatsPage page = null;
            using var test = new TestBot(b => page = new StatsPage(b));
            T Ask<T>(Func<Choices, Task<T>> view, params string[] choices) => test.On(() => view(Picked(test.Bot, choices))).GetAwaiter().GetResult();

            // A raid of 20 at minute 60 lifts viewers from 10 to 30. An ad at minute 30 changes nothing.
            int first = test.On(() => AddStream(test.Bot.Store, 0, "Coworking", 41, minute => minute < 60 ? 10 : 30, raidAt: 60));
            StreamReport report = Ask(page.Report);
            Assert.Equal(first, report.Id);
            Assert.Equal(10, Value(report, "typicalViewers"));
            test.On(() => test.Bot.Settings.Set("stats.raidAdjusted", false));
            Assert.Equal(20, Value(Ask(page.Report), "typicalViewers"));
            test.On(() => test.Bot.Settings.Set("stats.raidAdjusted", true));
            Assert.Equal(2, Value(report, "raidArrivals"));
            Assert.Equal("not enough streams yet (0 of 5)", report.Headlines[0].Locked.Text);
            Assert.Null(report.Headlines[0].Tag);
            Assert.Equal("not enough later streams yet (0 of 3)", report.Headlines.Single(h => h.Key == "cameBack").Locked.Text);

            test.On(() =>
            {
                for (int i = 1; i < 16; i++) AddStream(test.Bot.Store, i, i % 2 == 0 ? "Coworking" : "Craft", i % 2 == 0 ? 41 : 27, _ => 10);
            });
            Assert.Equal(1, Value(Ask(page.Report, "id", first.ToString()), "cameBack"));
            Comparison comparison = Ask(page.Compare, "metric", "minutesInChat", "by", "type");
            Assert.Equal("clear difference", comparison.Pairs.Single().Verdict);

            Suggestion suggestion = Ask(page.Suggest).Items.Single(s => s.Metric == "minutesInChat" && s.By == "type");
            Assert.Equal("Coworking streams kept people a typical 41 minutes, against 27 for your other streams (8 and 8 streams).", suggestion.Text);
            test.On(() => page.ChangeStream(Body($"{{\"id\":{first},\"exclude\":true}}")));
            Suggestions locked = Ask(page.Suggest);
            Assert.Empty(locked.Items);
            Assert.Equal("not enough streams yet (7 of 8)", locked.Locked.Text);
            test.On(() => page.ChangeStream(Body($"{{\"id\":{first},\"exclude\":false}}")));
            test.On(() => page.Dismiss(Body($"{{\"id\":\"{suggestion.Id}\"}}")));
            Assert.DoesNotContain(Ask(page.Suggest).Items, s => s.Id == suggestion.Id);

            Ask(page.Export, "table", "everything");
            Assert.Equal(3, Directory.GetFiles(Path.Combine(test.Root, "data", "exports")).Length);
            Assert.Empty(test.Said);
        }

        static double? Value(StreamReport report, string key) => report.Headlines.Single(h => h.Key == key).Value;

        static Choices Picked(Bot bot, string[] choices)
        {
            var query = new NameValueCollection();
            for (int i = 0; i < choices.Length; i += 2) query[choices[i]] = choices[i + 1];
            return new Choices(new Request { Query = query, Body = Array.Empty<byte>() }, bot.Options);
        }

        static Request Body(string json) => new() { Query = new NameValueCollection(), Body = Encoding.UTF8.GetBytes(json) };

        // Two hours long. Four people come every time, and two more arrive with the raid.
        static int AddStream(Store store, int index, string type, int minutes, Func<int, int> viewers, int? raidAt = null)
        {
            DateTime start = DateTime.UtcNow.Date.AddDays(index * 3 - 60);
            var stream = new StreamRecord
            {
                StartUtc = start, EndUtc = start.AddHours(2), LengthMinutes = 120, Type = type, Complete = true,
                Weekday = start.DayOfWeek, LocalDate = start.ToString("yyyy-MM-dd"), Totals = new StreamTotals()
            };
            store.Streams.Insert(stream);
            store.Samples.Insert(Enumerable.Range(0, 120).Select(m => new Sample { StreamId = stream.Id, Minute = m, Viewers = viewers(m) }));
            var people = Enumerable.Range(0, 4).Select(i => Person(stream.Id, "tw:" + i, i, minutes)).ToList();
            store.Events.Insert(new StreamEvent { StreamId = stream.Id, Utc = start.AddMinutes(30), Minute = 30, Kind = "ad", Amount = 60 });
            if (raidAt is int raid)
            {
                store.Events.Insert(new StreamEvent { StreamId = stream.Id, Utc = start.AddMinutes(raid), Minute = raid, Kind = "raid_in", Amount = 20 });
                people.Add(Person(stream.Id, "tw:raider1", raid + 1, 41));
                people.Add(Person(stream.Id, "tw:raider2", raid + 2, 41));
            }
            store.Attendance.Insert(people);
            return stream.Id;
        }

        static Attendance Person(int stream, string key, int arrived, int minutes) => new()
        {
            Id = Attendance.IdFor(stream, key), StreamId = stream, Viewer = key, FirstMinute = arrived, LastMinute = arrived + minutes, Minutes = minutes
        };
    }
}
