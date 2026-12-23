using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface.Model;
using Xunit;

namespace CozyBot.Tests
{
    public class YouTubeTest
    {
        [Fact]
        public void Support_is_thanked_on_YouTube_and_the_title_follows_Twitch()
        {
            using var test = new TestBot(s => s.Answers["YouTubeSetTitle"] = _ => true, b => new YouTube(b));
            test.On(() => test.Bot.Settings.Set("youTube.mirrorTitle", true));
            test.On(() => test.Bot.Live.SetInfo("Knitting <3", "Art", "1", new List<string>()));
            Assert.Empty(Titles(test));

            test.Fire(EventType.YouTubeBroadcastStarted, "startedAt", DateTime.UtcNow);
            test.On(() => test.Bot.Live.SetInfo("Knitting <3", "Crafts", "2", new List<string>()));
            Assert.Empty(Titles(test));
            test.Fire(EventType.TwitchStreamOnline, "game", "Crafts", "gameId", "2");
            test.On(() => test.Bot.Live.SetInfo(new string('a', 140), "Crafts", "2", new List<string>()));
            test.Settle();
            Assert.Equal(new[] { "Knitting 3", new string('a', 99) + "…" }, Titles(test));

            test.Fire(EventType.YouTubeMembershipGift, "userId", "1", "user", "Ana", "userName", "ana", "count", 1);
            Assert.Contains("1 membership", test.Said.Single());
            Assert.DoesNotContain("memberships", test.Said.Single());
            test.Fire(EventType.YouTubeMemberMileStone, "userId", "1", "user", "Ana", "userName", "ana", "months", 6);
            Assert.Contains("6 months", test.Said.Last());

            test.On(() => test.Bot.Settings.Set("youTube.thank", false));
            test.Fire(EventType.YouTubeSuperChat, "userId", "1", "user", "Ana", "userName", "ana", "amount", "$5.00");
            Assert.Equal(2, test.Said.Count);

            // The bot starts again while only YouTube is on: the same stream goes on.
            test.Fire(EventType.TwitchStreamOffline);
            test.Fire(EventType.YouTubeBroadcastEnded);
            int open = test.On(() => (int)test.Bot.Store.Streams.Insert(new StreamRecord
            {
                YouTubeId = "tea", StartUtc = DateTime.UtcNow, Segments = { new Segment { Title = "Tea", Category = "Art", CategoryId = "1", Type = "" } }
            }));
            test.Streamerbot.Answers["YouTubeGetLatestMonitoredBroadcast"] = _ => new YouTubeBroadcastInfo { Id = "tea", Status = "live" };
            test.On(test.Bot.Live.CatchUp);
            test.Settle();
            Assert.Equal((true, open), (test.Bot.Live.OnYouTube, test.Bot.Live.StreamId));
        }

        static string[] Titles(TestBot test) =>
            test.Streamerbot.Calls.Where(c => c.Name == "YouTubeSetTitle").Select(c => (string)c.Args[0]).ToArray();
    }
}
