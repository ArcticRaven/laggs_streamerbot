using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;
using Xunit;

namespace CozyBot.Tests
{
    public class AudienceTest
    {
        static readonly Action<FakeStreamerBot> Offline = fake =>
            fake.Answers["get_TwitchOAuthToken"] = _ => throw new TwitchRefusedException(401, "no login in tests");

        [Fact]
        public void A_stream_is_recorded_thanked_and_credited_once_and_forgetme_erases_a_person()
        {
            using var test = new TestBot(Offline, b => new Audience(b));
            Store store = test.Bot.Store;
            Viewer Row(string name) => test.On(() => test.Bot.Viewers.Find("tw:id-" + name));

            // A stream that a crash left open and Live has since closed.
            test.On(() =>
            {
                DateTime start = DateTime.UtcNow.AddDays(-1);
                var crashed = new StreamRecord { StartUtc = start, EndUtc = start.AddHours(1), LengthMinutes = 60 };
                store.Streams.Insert(crashed);
                test.Bot.Viewers.See("tw:id-hal", "hal", "Hal");
                store.Attendance.Insert(new Attendance { Id = Attendance.IdFor(crashed.Id, "tw:id-hal"), StreamId = crashed.Id, Viewer = "tw:id-hal", Minutes = 30 });
            });
            test.GoLive();
            Assert.Equal((1, 30), (Row("hal").Streams, test.On(() => store.Streams.FindAll().First().Totals.WatchMinutes)));

            test.Fire(EventType.TwitchViewerCountUpdate, "viewerCount", 12);
            test.Say("Ana", "hello", 1, "firstMessage", true);
            test.Say("Ana", "still here");
            test.Say("Laggieo", "hi all", 4);
            Assert.Single(test.Said);
            Assert.Contains("Ana", test.Said[0]);

            // Bo is in the list for a minute only, so he doesn't count as attending.
            test.Fire(EventType.TwitchPresentViewers, "isLive", true, "users", new List<Dictionary<string, object>>
            {
                Listed("ana"), Listed("bo"), Listed("laggieo"), Listed("cozybot"), Listed("nightbot")
            });
            Assert.Equal(new[] { "tw:id-ana", "tw:id-bo" }, test.On(() => test.Bot.Present.OrderBy(k => k).ToArray()));

            Support(test, EventType.TwitchFollow, "Ana");
            Support(test, EventType.TwitchFollow, "Ana", "isTest", true);
            Support(test, EventType.TwitchCheer, "Ana", "bits", 100);
            Support(test, EventType.TwitchGiftBomb, "Cy", "gifts", 3);
            for (int i = 0; i < 3; i++) Support(test, EventType.TwitchGiftSub, "Cy", "fromGiftBomb", true, "recipientId", "id-r" + i);
            Support(test, EventType.TwitchRaid, "Dee", "viewers", 9);
            Assert.Equal(6, test.Said.Count);
            // The sixth thank-you still fits; the next two are held for one line together.
            Support(test, EventType.TwitchSub, "Eli", "tier", "tier 1");
            Support(test, EventType.TwitchSub, "Fay", "tier", "tier 1");
            Support(test, EventType.TwitchSub, "Gus", "tier", "tier 1");
            Assert.Equal(7, test.Said.Count);

            test.Fire(EventType.TwitchStreamOffline);
            StreamRecord stream = test.On(() => store.Streams.FindAll().Last());
            Assert.Equal((1, 1, 2, 100, 3, 9, 12),
                (stream.Totals.Known, stream.Totals.FirstTime, stream.Totals.Messages, stream.Totals.Bits, stream.Totals.GiftSubs,
                    stream.Totals.RaidViewers, stream.Totals.PeakViewers));
            Viewer ana = Row("ana");
            Assert.Equal((1, 1, 2, 100, 1), (ana.Streams, ana.Streak, ana.Messages, ana.Bits, ana.Minutes));
            Assert.Equal((0, 3), (Row("bo").Streams, Row("cy").GiftsGiven));
            Assert.Null(Row("laggieo"));

            // Back within ten minutes: the same stream, and nobody is counted twice.
            test.GoLive();
            test.Say("Ana", "back again");
            test.Fire(EventType.TwitchStreamOffline);
            Assert.Equal(2, test.On(() => store.Streams.Count()));
            Assert.Equal((1, 3), (Row("ana").Streams, Row("ana").Messages));

            Row("ana").Timeouts = 2;
            test.Say("Ana", "!forgetme yes");
            Assert.False(Row("ana").OptOut);
            test.Say("Ana", "!forgetme");
            test.Say("Ana", "!forgetme yes");
            ana = Row("ana");
            Assert.Equal((true, 0, 2, null), (ana.OptOut, ana.Messages, ana.Timeouts, ana.Name));
            Assert.Equal(0, test.On(() => store.Attendance.Count(a => a.Viewer == "tw:id-ana") + store.Events.Count(e => e.Viewer == "tw:id-ana")));

            test.Say("Bo", "!followage");
            Assert.False(test.Bot.Options.Commands["followage"].On);
            Assert.Contains("followageRefused", test.Bot.Notices.Keys);
        }

        static Dictionary<string, object> Listed(string name) => new()
        {
            ["id"] = "id-" + name, ["userName"] = name, ["display"] = name, ["role"] = 1, ["isSubscribed"] = false
        };

        static void Support(TestBot test, EventType type, string user, params object[] more) =>
            test.Fire(type, new object[] { "userId", "id-" + user.ToLowerInvariant(), "userName", user.ToLowerInvariant(), "user", user }.Concat(more).ToArray());
    }
}
