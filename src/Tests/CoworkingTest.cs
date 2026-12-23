using System;
using System.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface.Model;
using Xunit;

namespace CozyBot.Tests
{
    public class CoworkingTest
    {
        const int Mod = 3;
        const int Her = 4;

        [Fact]
        public void A_coworking_stream_from_first_round_to_emergency_stop()
        {
            FocusTimer focus = null;
            TimedReminders reminders = null;
            bool streaming = true;
            using var test = new TestBot(fake =>
            {
                fake.Answers["ObsIsConnected"] = _ => true;
                fake.Answers["ObsIsStreaming"] = _ => streaming;
                fake.Answers["ObsStopStreaming"] = _ => { streaming = false; return null; };
                fake.Answers["TwitchGetExtendedUserInfoByLogin"] = a => new TwitchUserInfoEx { UserId = "id-" + a[0], UserLogin = (string)a[0], UserName = "Ana" };
            },
                b => focus = new FocusTimer(b), b => new HerTasks(b), b => reminders = new TimedReminders(b), b => new OnceReminders(b),
                b => new AdBreaks(b), b => new Nudges(b), b => new MicCheck(b), b => new MessagesToHer(b), b => new EmergencyStop(b));
            Bot bot = test.Bot;
            bot.Chat.PerWindow = 100;
            string Last() => test.Said.Last();
            FocusState Saved() => test.On(() => bot.Store.GetState<FocusState>(FocusState.Key));
            void EndPhase(int minutesAgo) => test.On(() =>
            {
                FocusState state = bot.Store.GetState<FocusState>(FocusState.Key);
                focus.Rewind(state.PhaseEndsUtc - DateTime.UtcNow + TimeSpan.FromMinutes(minutesAgo));
                focus.PhaseOver();
            });

            // Added while getting ready, so going live keeps it.
            test.Say("Laggieo", "!task find the yarn", Her);
            test.GoLive();
            test.Say("Laggieo", "!tasks", Her);
            Assert.Contains("find the yarn", Last());
            test.Say("Laggieo", "!cleartasks", Her);

            // Only Bo joined and is here. Cleo joined and left the room.
            test.Say("Bo", "!join");
            test.Say("Cleo", "!join");
            test.On(() => bot.Present.Add("tw:id-bo"));
            test.Say("Mo", "!focus 4", Mod);
            Assert.Equal(FocusPhase.None, Saved()?.Phase ?? FocusPhase.None);
            test.Say("Mo", "!focus 45 15 2", Mod);
            Assert.EndsWith(": @Bo", Last());
            test.Say("Mo", "!pause", Mod);
            Assert.True(Saved().Paused);
            test.Say("Mo", "!resume", Mod);

            // Fifty minutes late: the 15 minute break is over too, so round 2 is announced once.
            int before = test.Said.Count;
            EndPhase(50);
            test.Settle();
            Assert.Equal(2, Saved().Round);
            Assert.Equal(before + 2, test.Said.Count);
            Assert.Equal(1, test.On(() => bot.Viewers.Find("tw:id-bo").FocusSessions));
            Assert.Equal(0, test.On(() => bot.Viewers.Find("tw:id-cleo").FocusSessions));

            // A reminder that is due waits for the work phase to end.
            test.On(() =>
            {
                bot.Live.Stream.StartUtc = DateTime.UtcNow.AddHours(-1);
                reminders.Put(new TimedReminder { Name = "Water", Variants = { "Sip some water." }, EveryMinutes = 5 });
            });
            test.Settle();
            Assert.DoesNotContain("Sip some water.", test.Said);
            EndPhase(0);
            test.Settle();
            Assert.Equal(FocusPhase.None, Saved().Phase);
            Assert.Contains("Sip some water.", test.Said);

            test.Say("Laggieo", "!task wind yarn", Her);
            test.Say("Laggieo", "!task sew buttons", Her);
            test.Say("Laggieo", "!done", Her);
            Assert.Contains("1. wind yarn, 2. sew buttons", Last());
            test.Say("Laggieo", "!done 1", Her);
            Assert.Contains("wind yarn", Last());
            test.Say("Bo", "!task mine");
            Assert.Contains("Only Laggieo’s list", Last());
            before = test.Said.Count;
            test.Say("Cleo", "!done");
            Assert.Equal(before, test.Said.Count);

            test.Fire(EventType.TwitchUpcomingAd, "minutes", 2, "adLength", 90, "snoozesLeft", 3);
            test.Fire(EventType.TwitchUpcomingAd, "minutes", 1, "adLength", 90, "snoozesLeft", 3);
            Assert.Single(test.Said, s => s.Contains("2 minutes") && s.ToLowerInvariant().Contains("ad"));
            Assert.Single(test.On(() => bot.Popups.Banners.ToList()), b => b.Text == "Ads in 2 min." && b.Button == null);

            // Nobody but the allowed person may end the stream, and muting doesn't silence the answers.
            test.Say("Mo", "!endstream", Mod);
            test.Say("Mo", "!endstream yes", Mod);
            test.Say("Laggieo", "!endstream allow @ana", Her);
            test.On(() => bot.Chat.Mute(DateTime.MaxValue));
            test.Say("Ana", "!endstream allow @mo");
            test.Say("Ana", "!endstream yes");
            Assert.Contains("within 30 seconds", Last());
            Assert.True(streaming);
            test.Say("Ana", "!endstream yes");
            System.Threading.Thread.Sleep(600);
            test.Settle();
            Assert.False(streaming);
            Assert.Equal("The stream has been stopped.", Last());
            Assert.Single(test.Streamerbot.Calls, c => c.Name == "ObsStopStreaming");
            Assert.Contains(test.On(() => bot.Popups.Banners.ToList()), b => b.Kind == PopupKind.Nudge && b.Text.StartsWith("Ana ended"));
            Assert.Single(test.On(() => bot.Store.Events.Find(e => e.Kind == "emergency_stop").ToList()));
            Assert.Equal(new[] { "tw:id-ana" }, test.On(() => bot.People.Enders.Keys.ToArray()));
        }
    }
}
