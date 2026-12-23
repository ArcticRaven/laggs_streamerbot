using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Silent alerts on the OBS overlay, one at a time.
    public sealed class Alerts : Module
    {
        const int MaxWaiting = 10;

        // Gives the overlay room to load a picture and fade out before the next card.
        static readonly TimeSpan Gap = TimeSpan.FromSeconds(1);

        // Kinds whose events carry a number that her minimum can be compared with.
        static readonly HashSet<string> Counted = new() { "resub", "giftBomb", "bits", "raid" };

        static readonly string[] Samples =
        {
            "user", "Maple", "login", "maple", "recipient", "Juniper", "months", "7", "count", "5", "bits", "100", "viewers", "12",
            "reward", "Spotlight", "followtime", "2 years 1 month", "watchtime", "3 days 4 hours", "streams", "24",
            "messages", "310", "focus", "9", "since", "4 May 2025"
        };

        readonly Queue<Card> waiting = new();
        readonly Images images;
        AlertStyle mergedStyle;
        int merged;
        bool showing;

        sealed class Card
        {
            public string Kind;
            public int Seconds;
            public string Position;
            public List<object> Layers = new();
        }

        public Alerts(Bot bot) : base(bot) => images = new Images(bot.ImagesFolder);

        public override void Start()
        {
            Bot.On(EventType.TwitchFollow, e => Show("follow", About(e, 0)));
            Bot.On(EventType.TwitchSub, e => Show("sub", About(e, 0)));
            Bot.On(EventType.TwitchReSub, e => Show("resub", About(e, e.Number("cumulative"), "months", e.Text("cumulative"))));
            Bot.On(EventType.TwitchGiftSub, e =>
            {
                if (!e.Flag("fromGiftBomb") || e.Number("subBombCount") == 1) Show("gift", About(e, 0, "recipient", e.Text("recipientUser")));
            });
            Bot.On(EventType.TwitchGiftBomb, e =>
            {
                // Its one gift has an alert of its own.
                if (e.Number("gifts") != 1) Show("giftBomb", About(e, e.Number("gifts"), "count", e.Text("gifts")));
            });
            Bot.On(EventType.TwitchCheer, e =>
            {
                if (!e.Flag("fromSharedChat")) Show("bits", About(e, e.Number("bits"), "bits", e.Text("bits")));
            });
            Bot.On(EventType.TwitchRaid, e => Show("raid", About(e, e.Number("viewers"), "viewers", e.Text("viewers"))));
            Bot.Hooks.ShowAlert = Show;

            Bot.Web.Get("alerts", _ => State());
            Bot.Web.Post("alerts/test", r => Test((string)r.Data["type"]));
            Bot.Web.Get("alerts/fonts", _ => Bot.Loop.Later(InstalledFonts));
            Bot.Web.Get("alerts/images", _ => Bot.Loop.Later(images.List));
            Bot.Web.Post("alerts/images", r => Bot.Loop.Later(() => new { name = images.Add(r.Query["name"], r.Body), images = images.List() }));
            Bot.Web.Post("alerts/images/delete", r => DeleteImage((string)r.Data["name"]));
        }

        static string[] InstalledFonts()
        {
            using var fonts = new System.Drawing.Text.InstalledFontCollection();
            return fonts.Families.Select(f => f.Name).Where(n => n.Length > 0).ToArray();
        }

        object State() => new { address = Bot.Web.OverlayAddress, open = Bot.Web.OverlayOpen };

        AlertInfo About(Event e, int amount, params string[] values)
        {
            string user = e.IsAnonymous ? Bot.Wording.Pick("thanksAnonymous", Platform.Twitch) ?? "Someone" : e.Text("user", e.Text("userName"));
            Viewer viewer = Bot.Viewers.Find(Viewer.KeyFor(Platform.Twitch, e.Text("userId")));
            return new AlertInfo { User = user, Amount = amount, Values = Words.About(viewer, values.Concat(new[] { "login", e.Text("userName") }).ToArray()) };
        }

        AlertStyle StyleOf(string kind) => kind switch
        {
            "follow" => Options.Alerts.Follow,
            "sub" => Options.Alerts.Sub,
            "resub" => Options.Alerts.Resub,
            "gift" => Options.Alerts.Gift,
            "giftBomb" => Options.Alerts.GiftBomb,
            "bits" => Options.Alerts.Bits,
            "raid" => Options.Alerts.Raid,
            "redeem" => Options.Alerts.Redeem,
            _ => throw new InvalidValueException("There is no alert called " + kind)
        };

        void Show(string kind, AlertInfo info)
        {
            AlertStyle style = StyleOf(kind);
            if (!style.On || !Bot.Web.OverlayOpen || Counted.Contains(kind) && info.Amount < style.Minimum) return;
            Add(kind, style, info.Text ?? Text(kind, new[] { "user", info.User }.Concat(info.Values).ToArray()));
        }

        object Test(string kind)
        {
            AlertStyle style = StyleOf(kind);
            if (!Bot.Web.OverlayOpen) throw new InvalidValueException("OBS doesn’t have the alert overlay open, so there is nowhere to show this.");
            string text = Text(kind, Samples);
            if (string.IsNullOrEmpty(text) && style.Image.Length == 0)
                throw new InvalidValueException("This alert has no text and no picture, so there is nothing to show.");
            Add(kind, style, text);
            return State();
        }

        string Text(string kind, string[] values) =>
            Bot.Wording.Pick("alert" + char.ToUpperInvariant(kind[0]) + kind.Substring(1), Platform.Twitch, values);

        void Add(string kind, AlertStyle style, string text)
        {
            if (string.IsNullOrEmpty(text) && style.Image.Length == 0) return;
            if (merged > 0 || waiting.Count >= MaxWaiting)
            {
                merged++;
                mergedStyle = style;
                return;
            }
            waiting.Enqueue(Draw(kind, style, style.Image, text));
            if (!showing) ShowNext();
        }

        static Card Draw(string kind, AlertStyle style, string image, string text)
        {
            var card = new Card { Kind = kind, Seconds = style.Seconds, Position = style.Position };
            if (image.Length > 0)
                card.Layers.Add(new { type = "image", src = "/images/" + Uri.EscapeDataString(image), video = Images.IsVideo(image) });
            if (!string.IsNullOrEmpty(text))
                card.Layers.Add(new { type = "text", text, style.Font, size = style.TextSize, style.Color });
            return card;
        }

        internal void ShowNext()
        {
            Card card = waiting.Count > 0 ? waiting.Dequeue() : MergedCard();
            showing = card != null;
            if (!showing) return;
            Bot.Web.PushOverlay("alert", card);
            Bot.Loop.After(TimeSpan.FromSeconds(card.Seconds) + Gap, ShowNext);
        }

        Card MergedCard()
        {
            if (merged == 0) return null;
            string text = Text("more", new[] { "count", merged.ToString() });
            merged = 0;
            return text == null ? null : Draw("more", mergedStyle, "", text);
        }

        object DeleteImage(string name)
        {
            foreach (string kind in new[] { "follow", "sub", "resub", "gift", "giftBomb", "bits", "raid", "redeem" })
                if (string.Equals(StyleOf(kind).Image, name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidValueException("An alert is using that picture. Pick another one there first.");
            return Bot.Loop.Later(() =>
            {
                images.Delete(name);
                return images.List();
            });
        }
    }
}
