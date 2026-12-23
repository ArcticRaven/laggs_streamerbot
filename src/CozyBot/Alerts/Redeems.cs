using System;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Channel point rewards, matched by title, that make the bot do something.
    public sealed class Redeems : Module
    {
        public Redeems(Bot bot) : base(bot) { }

        public override void Start()
        {
            Bot.On(EventType.TwitchRewardRedemption, OnRedeem);
            Bot.Web.Get("redeems/rewards", _ =>
            {
                if (!Bot.Twitch.Ready) throw NotConnected();
                return Bot.Loop.Later(() => (Bot.Cph.TwitchGetRewards() ?? throw NotConnected())
                    .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
                    .Select(r => new { r.Title, r.Cost, r.Enabled, r.InputRequired })
                    .ToList());
            });
        }

        static InvalidValueException NotConnected() => new("Connect Twitch in Streamer.bot to list your rewards.");

        void OnRedeem(Event e)
        {
            string reward = e.Text("rewardName").Trim();
            foreach (RedeemRule rule in Options.Redeems)
                if (rule.On && string.Equals(rule.Reward.Trim(), reward, StringComparison.OrdinalIgnoreCase)) Run(rule, e);
        }

        void Run(RedeemRule rule, Event e)
        {
            string user = e.Text("user", e.Text("userName"));
            // What a viewer typed hasn't been through moderation, so only she may see it.
            string input = rule.Action == RedeemAction.Popup ? e.Text("rawInput") : "";
            string text = Wording.Fill(rule.Text, "user", user, "login", e.Text("userName"), "reward", rule.Reward, "input", input);
            if (text.Length == 0) text = Bot.Wording.Pick("alertRedeem", Platform.Twitch, "user", user, "reward", rule.Reward) ?? "";
            // Without any text there is nothing to show, unless the alert has a picture.
            bool worked = true, hasText = text.Length > 0;
            switch (rule.Action)
            {
                case RedeemAction.Message:
                    worked = hasText;
                    if (hasText) Chat.Send(Platform.Twitch, text, Voice.Viewer);
                    break;
                case RedeemAction.Alert:
                    AlertStyle alert = Options.Alerts.Redeem;
                    worked = Bot.Web.OverlayOpen && alert.On && (hasText || alert.Image.Length > 0);
                    Bot.Hooks.ShowAlert("redeem", new AlertInfo { User = user, Text = text, Values = new[] { "reward", rule.Reward } });
                    break;
                case RedeemAction.Popup:
                    worked = hasText && Bot.Popups.Note(text);
                    break;
                case RedeemAction.Break:
                    Bot.Hooks.StartBreak();
                    break;
            }
            if (!worked) Chat.Say("redeemMissed", Voice.Viewer, "user", user);
        }
    }
}
