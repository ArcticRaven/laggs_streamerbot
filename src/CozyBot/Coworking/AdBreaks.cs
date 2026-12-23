using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Ad messages in chat, the ad nudge, and the next ad on Home.
    public sealed class AdBreaks : Module
    {
        static readonly TimeSpan SameBreak = TimeSpan.FromMinutes(2);

        DateTime? nextUtc;
        int lengthSeconds;
        int snoozesLeft;
        // Learned by reading the schedule, and taken back when Twitch refuses a snooze.
        bool canSnooze;
        bool snoozeRefused;
        DateTime messagedForUtc;
        DateTime nudgedForUtc;
        string nudgeId;
        Loop.Timer endTimer;

        public AdBreaks(Bot bot) : base(bot) { }

        bool SnoozeOffered => canSnooze && snoozesLeft > 0;

        public override void Start()
        {
            Bot.On(EventType.TwitchUpcomingAd, OnUpcoming);
            Bot.On(EventType.TwitchAdRun, OnRun);
            // Twitch needs a moment after going live before it knows the schedule.
            Bot.Live.Started += () => Bot.Loop.After(TimeSpan.FromMinutes(1), ReadSchedule);
            Bot.Live.Ended += () =>
            {
                nextUtc = null;
                DropNudge();
                Push();
            };
            Bot.Web.Get("ads", r => State());
            Bot.Web.Post("ads/snooze", r => Bot.Loop.Later(SnoozeFromPanel));
        }

        object State() => new { known = nextUtc != null, nextUtc, lengthSeconds, snoozesLeft, canSnooze = SnoozeOffered };

        void Push() => Bot.Web.Push("ads", State());

        void ReadSchedule()
        {
            if (!Bot.Live.OnTwitch || !Bot.Twitch.Ready) return;
            Bot.Loop.Background(Bot.Twitch.Ads, schedule =>
            {
                if (schedule == null) return;
                canSnooze = !snoozeRefused;
                Take(schedule);
            }, e => Bot.Log.Warn("Couldn't read the ad schedule: " + e.Message));
        }

        void Take(AdSchedule schedule)
        {
            nextUtc = schedule.NextUtc;
            snoozesLeft = schedule.SnoozesLeft;
            if (schedule.LengthSeconds > 0) lengthSeconds = schedule.LengthSeconds;
            if (!((nextUtc - nudgedForUtc)?.Duration() < SameBreak)) DropNudge();
            Push();
        }

        void OnUpcoming(Event e)
        {
            int minutes = e.Number("minutes");
            // The time may arrive without its zone, so it only counts when it agrees with the minutes.
            DateTime due = e.Utc.AddMinutes(minutes);
            if (e.Time("nextAdAt") is DateTime exact && (exact - due).Duration() < SameBreak) due = exact;
            Take(new AdSchedule { NextUtc = due, LengthSeconds = e.Number("adLength"), SnoozesLeft = e.Number("snoozesLeft") });

            if (Options.Ads.Before && minutes <= Options.Ads.BeforeMinutes && IsNew(ref messagedForUtc, due))
                Chat.Say("adSoon", Voice.Automatic, "minutes", minutes.ToString());
            if (Options.Nudges.Ads && minutes <= Options.Nudges.AdMinutes && IsNew(ref nudgedForUtc, due)) Nudge(minutes);
        }

        // Twitch repeats the event every minute, and a snooze moves the break by five.
        static bool IsNew(ref DateTime handled, DateTime due)
        {
            if ((due - handled).Duration() < SameBreak) return false;
            handled = due;
            return true;
        }

        void Nudge(int minutes)
        {
            if (Bot.Wording.Pick("adNudge", Platform.Twitch, "minutes", minutes.ToString()) is not string text || Bot.Popups.Paused) return;
            nudgeId = SnoozeOffered ? Bot.Popups.Nudge(text, "Snooze 5 min", SnoozeFromCard) : Bot.Popups.Nudge(text);
        }

        void DropNudge() => Bot.Popups.Dismiss(nudgeId);

        void OnRun(Event e)
        {
            int seconds = e.Number("adLength");
            DropNudge();
            nextUtc = null;
            Push();
            Bot.Hooks.Signal("adStart");
            if (Options.Ads.Start) Chat.Say("adStart", Voice.Automatic, "seconds", seconds.ToString());
            endTimer?.Cancel();
            endTimer = Bot.Loop.After(TimeSpan.FromSeconds(seconds), OnOver);
        }

        void OnOver()
        {
            Bot.Hooks.Signal("adEnd");
            if (Options.Ads.After && Bot.Live.OnTwitch) Chat.Say("adOver", Voice.Automatic);
            ReadSchedule();
        }

        void SnoozeFromCard() => Bot.Loop.Background(Bot.Twitch.SnoozeAd, Take, e =>
        {
            Refused(e);
            if (Bot.Wording.Pick("adSnoozeRefused", Platform.Twitch) is string text) Bot.Popups.Answer(text);
        });

        // Runs off the loop.
        object SnoozeFromPanel()
        {
            try
            {
                AdSchedule schedule = Bot.Twitch.SnoozeAd();
                return Bot.Loop.Ask(() => { Take(schedule); return State(); }).GetAwaiter().GetResult();
            }
            catch (Exception e) when (e is TwitchRefusedException || e is WebException)
            {
                Bot.Loop.Post(() => Refused(e));
                throw new InvalidValueException("Twitch didn’t accept the snooze. The ad stays where it was.");
            }
        }

        void Refused(Exception e)
        {
            Bot.Log.Warn("Snooze refused: " + e.Message);
            if (e is TwitchRefusedException { Status: 401 or 403 }) snoozeRefused = true;
            canSnooze = !snoozeRefused;
            Push();
        }
    }
}
