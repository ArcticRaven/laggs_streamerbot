using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Thank-yous in chat. Over the limit, names are held and thanked together.
    public sealed class Thanks : Module
    {
        const int FollowsAllowed = 5;
        const int NamesLength = 380;
        static readonly TimeSpan FollowWindow = TimeSpan.FromSeconds(20);
        static readonly TimeSpan FollowPause = TimeSpan.FromMinutes(5);
        static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        readonly ThankTray tray;
        readonly Queue<DateTime> sent = new();
        readonly Queue<DateTime> follows = new();
        readonly List<(string Name, bool Follow)> held = new();
        DateTime followsPausedUntil;
        string lastGifter;
        DateTime lastGiftUtc;
        Loop.Timer release;

        public Thanks(Bot bot) : base(bot) => tray = new ThankTray(bot);

        public override void Start()
        {
            Bot.Started += tray.Load;
            Bot.Live.Started += tray.StreamStarted;
            Bot.Hooks.Forgotten += tray.Forget;
            Bot.Hooks.Signaled += name =>
            {
                if (name != "startOver") return;
                tray.Clear();
                held.Clear();
            };
            Bot.On(EventType.TwitchFollow, Follow);
            Bot.On(EventType.TwitchSub, e => Thank(e, "thanksSub", "sub", 1, e.Text("tier")));
            Bot.On(EventType.TwitchPrimePaidUpgrade, e => Thank(e, "thanksSub", "sub", 1, e.Text("upgradeTierString")));
            Bot.On(EventType.TwitchGiftPaidUpgrade, e => Thank(e, "thanksSub", "sub", 1, null));
            Bot.On(EventType.TwitchReSub, e =>
            {
                int months = e.Number("cumulative", 1);
                Thank(e, "thanksResub", "resub", months, e.Text("tier"), "months", months.ToString());
            });
            Bot.On(EventType.TwitchGiftSub, Gift);
            Bot.On(EventType.TwitchGiftBomb, e =>
            {
                int count = e.Number("gifts");
                // Its one gift is thanked by itself, with the name of who got it.
                if (count == 1) return;
                Thank(e, "thanksGiftBomb", "giftbomb", count, e.Text("tier"), "count", count.ToString());
            });
            Bot.On(EventType.TwitchPayItForward, PayItForward);
            Bot.On(EventType.TwitchCheer, Cheer);
            Bot.On(EventType.TwitchRaid, Raid);
            Bot.On(EventType.YouTubeSuperChat, e => AddYouTube(e, "superchat", 0, e.Text("amount")));
            Bot.On(EventType.YouTubeSuperSticker, e => AddYouTube(e, "superchat", 0, e.Text("amount")));
            Bot.On(EventType.YouTubeNewSponsor, e => AddYouTube(e, "member", 1, e.Text("levelName")));
            Bot.On(EventType.YouTubeMemberMileStone, e => AddYouTube(e, "member", e.Number("months"), e.Text("levelName")));
            Bot.On(EventType.YouTubeMembershipGift, e => AddYouTube(e, "member", e.Number("count"), "gifted"));

            Bot.Web.Get("thanks", r => tray.State());
            Bot.Web.Post("thanks/tick", r =>
            {
                tray.Tick((int)r.Data["id"], (bool)r.Data["done"]);
                return tray.State();
            });
        }

        public override void Stop() => tray.Save();

        // The YouTube module does the talking; the tray lists everyone.
        void AddYouTube(Event e, string kind, int amount, string detail)
        {
            if (Bot.People.IsIgnored(Platform.YouTube, e.Text("userId"), e.Text("userName", e.Text("user")))) return;
            tray.Add(kind, KeyOf(e, Platform.YouTube), NameOf(e), amount, detail);
        }

        string Anonymous() => Bot.Wording.Pick("thanksAnonymous", Platform.Twitch) ?? "Someone";

        void Follow(Event e)
        {
            DateTime now = DateTime.UtcNow;
            if (followsPausedUntil > now) return;
            while (follows.Count > 0 && now - follows.Peek() > FollowWindow) follows.Dequeue();
            follows.Enqueue(now);
            if (follows.Count <= FollowsAllowed)
            {
                Thank(e, "thanksFollow", "follow", 0, null);
                return;
            }
            followsPausedUntil = now + FollowPause;
            follows.Clear();
            held.RemoveAll(h => h.Follow);
            if (Options.Nudges.FollowBots) Bot.Popups.NudgeWith("thanksFollowBots");
        }

        void Gift(Event e)
        {
            lastGifter = e.Text("userId");
            lastGiftUtc = e.Utc;
            if (e.Flag("fromGiftBomb") && e.Number("subBombCount") != 1) return;
            string recipient = e.Text("recipientUser", e.Text("recipientUserName"));
            Thank(e, "thanksGift", "gift", 1, recipient, "recipient", recipient);
        }

        // Paying it forward can also arrive as a gift. One thank-you is enough.
        void PayItForward(Event e) => Bot.Loop.After(TimeSpan.FromSeconds(3), () =>
        {
            if (lastGifter == e.Text("userId") && (lastGiftUtc - e.Utc).Duration() < TimeSpan.FromSeconds(10)) return;
            Thank(e, "thanksPayItForward", "gift", 1, null);
        });

        void Cheer(Event e)
        {
            if (e.Flag("fromSharedChat")) return;
            int bits = e.Number("bits");
            if (bits >= Options.Thanks.MinBits) Thank(e, "thanksBits", "cheer", bits, null, "bits", bits.ToString());
            else tray.Add("cheer", KeyOf(e), NameOf(e), bits, null);
        }

        // A raid is always greeted by itself, even when names are being held.
        void Raid(Event e)
        {
            string name = NameOf(e), login = e.Text("userName"), viewers = e.Number("viewers").ToString();
            string[] about = Words.About(ViewerOf(e), "user", name, "login", login, "viewers", viewers);
            tray.Add("raid_in", KeyOf(e), name, e.Number("viewers"), null);
            if (Chat.Say("thanksRaid", Voice.Automatic, about)) sent.Enqueue(DateTime.UtcNow);
            if (Options.Nudges.Raid) Bot.Popups.NudgeWith("thanksRaidNudge", "user", name, "viewers", viewers);
            if (!Options.Thanks.ShoutoutRaiders) return;

            if (!e.IsTest) Bot.Hooks.QueueShoutout(login);
            Bot.Loop.Background(() => Bot.Twitch.FindPerson(login)?.Game, game =>
            {
                if (!string.IsNullOrEmpty(game))
                    Chat.Say("thanksRaidGame", Voice.Automatic, new[] { "game", game }.Concat(about).ToArray());
            }, error => Bot.Log.Warn("Couldn't look up the raider: " + error.Message));
        }

        string NameOf(Event e) => e.IsAnonymous ? Anonymous() : e.Text("user", e.Text("userName"));

        static string KeyOf(Event e, Platform platform = Platform.Twitch) =>
            e.IsTest || e.IsAnonymous ? null : Viewer.KeyFor(platform, e.Text("userId"));

        Viewer ViewerOf(Event e) => KeyOf(e) is string key ? Bot.Viewers.Find(key) : null;

        void Thank(Event e, string key, string kind, int amount, string detail, params string[] values)
        {
            if (Bot.People.IsIgnored(Platform.Twitch, e.Text("userId"), e.Text("userName"))) return;
            string name = NameOf(e);
            tray.Add(kind, KeyOf(e), name, amount, detail);
            if (!Bot.Wording.Get(key).On) return;
            if (!HasRoom())
            {
                Hold(name, kind == "follow");
                return;
            }
            if (Chat.Say(key, Voice.Automatic, Words.About(ViewerOf(e), values.Concat(new[] { "user", name }).ToArray())))
                sent.Enqueue(DateTime.UtcNow);
        }

        bool HasRoom()
        {
            DateTime now = DateTime.UtcNow;
            while (sent.Count > 0 && now - sent.Peek() >= Window) sent.Dequeue();
            return sent.Count < Options.Thanks.MaxPerMinute;
        }

        void Hold(string name, bool follow)
        {
            int at = held.FindIndex(h => h.Name == name);
            if (at < 0) held.Add((name, follow));
            else if (!follow) held[at] = (name, false);
            release ??= Bot.Loop.At(sent.Peek() + Window, Release);
        }

        void Release()
        {
            release = null;
            while (held.Count > 0)
            {
                if (!HasRoom())
                {
                    release = Bot.Loop.At(sent.Peek() + Window, Release);
                    return;
                }
                List<string> names = TakeNames();
                if (Chat.Say("thanksTogether", Voice.Automatic, "names", Words.List(names))) sent.Enqueue(DateTime.UtcNow);
            }
        }

        // As many as fit in one chat line.
        List<string> TakeNames()
        {
            var names = new List<string>();
            int length = 0;
            foreach ((string name, _) in held)
            {
                length += name.Length + 2;
                if (length > NamesLength && names.Count > 0) break;
                names.Add(name);
            }
            held.RemoveRange(0, names.Count);
            return names;
        }
    }
}
