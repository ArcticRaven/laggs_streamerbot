using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface.Model;

namespace CozyBot
{
    // Tries everything that needs her accounts and says what to do about the rest. It only reads.
    public sealed class SetupCheck : Module
    {
        const string SignInAgain = "Sign in to Twitch again in Streamer.bot and allow all permissions.";
        static readonly TimeSpan PresentIsRecent = TimeSpan.FromMinutes(3);

        DateTime presentUtc;

        public SetupCheck(Bot bot) : base(bot) { }

        // State: good, warn or off, like the lights on Home.
        public sealed class Line
        {
            public string Id;
            public string Name;
            public string State;
            public string Text;
        }

        public override void Start()
        {
            Bot.On(EventType.TwitchPresentViewers, e => presentUtc = e.Utc);
            Bot.Web.Post("setup/check", r =>
            {
                Func<List<Line>> run = Prepare();
                return Bot.Loop.Later(() => run());
            });
        }

        // Reads what belongs to the loop first. The returned part waits on Twitch and OBS.
        internal Func<List<Line>> Prepare()
        {
            bool present = DateTime.UtcNow - presentUtc < PresentIsRecent, overlay = Bot.Web.OverlayOpen;
            Person botAccount = Bot.Twitch.BotAccount;
            string broadcaster = Bot.Twitch.Broadcaster?.Name, ownId = Bot.Twitch.Broadcaster?.Id;
            return () =>
            {
                var lines = new List<Line> { SignedIn(broadcaster) };
                if (broadcaster != null)
                {
                    List<TwitchUserInfo> mods = null;
                    lines.Add(Try("mods", "Reading your mods", () => Mods(mods = Bot.Cph.TwitchGetMods()?.Where(m => m.UserId != ownId).ToList())));
                    lines.Add(BotAccount(botAccount, mods));
                    var allowed = new Lazy<List<string>>(Permissions);
                    lines.Add(Try("deleting", "Deleting messages", () => allowed.Value.Contains("moderator:manage:chat_messages")
                        ? ("good", "Ready.")
                        : ("warn", "Missing permission. " + SignInAgain)));
                    lines.Add(Try("shoutouts", "Shoutouts", () => allowed.Value.Contains("moderator:manage:shoutouts")
                        ? ("good", "Ready.")
                        : ("warn", "Missing permission. " + SignInAgain)));
                    lines.Add(Try("followage", "How long people have followed", Followage));
                    lines.Add(Try("ads", "Ad schedule", Ads));
                    lines.Add(Try("blockedTerms", "Twitch’s blocked terms", BlockedTerms));
                }
                lines.Add(Present(present));
                lines.Add(Try("obs", "OBS", Obs));
                lines.Add(Overlay(overlay));
                return lines;
            };
        }

        // Each thing is tried alone, so one that fails in an unexpected way still leaves the others.
        Line Try(string id, string name, Func<(string State, string Text)> check)
        {
            string state, text;
            try { (state, text) = check(); }
            catch (Exception e)
            {
                Bot.Log.Warn("Setup check " + id + ": " + e.Message);
                (state, text) = e is TwitchRefusedException { Status: 401 or 403 }
                    ? ("warn", "Twitch denied access. " + SignInAgain + "")
                    : ("warn", "No response. Try again in a minute.");
            }
            return new Line { Id = id, Name = name, State = state, Text = text };
        }

        static Line SignedIn(string broadcaster) => new()
        {
            Id = "twitch", Name = "Twitch",
            State = broadcaster != null ? "good" : "warn",
            Text = broadcaster != null
                ? "Signed in as " + broadcaster + "."
                : "Not signed in. In Streamer.bot, open Platforms, Twitch, Accounts."
        };

        static Line BotAccount(Person account, List<TwitchUserInfo> mods)
        {
            var line = new Line { Id = "botAccount", Name = "Bot account", State = "warn" };
            if (account == null)
            {
                line.State = "off";
                line.Text = "Not added. The bot chats from your account.";
            }
            else if (mods == null) line.Text = account.Name + " is signed in. Couldn’t check if it’s a mod.";
            else if (mods.Any(m => m.UserId == account.Id))
            {
                line.State = "good";
                line.Text = account.Name + " is signed in and is a mod.";
            }
            else line.Text = $"{account.Name} isn’t a mod yet. Type /mod {account.Login} in your chat.";
            return line;
        }

        static (string, string) Mods(List<TwitchUserInfo> mods)
        {
            if (mods == null) return ("warn", "Couldn’t load your mods. " + SignInAgain);
            return mods.Count == 0
                ? ("warn", "No mods found.")
                : ("good", mods.Count == 1 ? "One mod found." : mods.Count + " mods found.");
        }

        // Deleting and shoutouts can't be tried without doing them, so this asks Twitch what the sign-in allows.
        List<string> Permissions()
        {
            var request = WebRequest.CreateHttp("https://id.twitch.tv/oauth2/validate");
            request.Timeout = request.ReadWriteTimeout = 10000;
            request.Headers["Authorization"] = "OAuth " + Bot.Cph.TwitchOAuthToken;
            try
            {
                using WebResponse response = request.GetResponse();
                using var reader = new StreamReader(response.GetResponseStream());
                return JObject.Parse(reader.ReadToEnd())["scopes"].ToObject<List<string>>();
            }
            catch (WebException e) when (e.Response is HttpWebResponse { StatusCode: HttpStatusCode.Unauthorized })
            {
                throw new TwitchRefusedException(401, e.Message);
            }
        }

        // Without the permission Twitch still answers, with the total and an empty list.
        (string, string) Followage()
        {
            var reply = Bot.Twitch.Call("GET", "channels/followers?first=1&broadcaster_id=" + Bot.Twitch.Broadcaster.Id);
            return (int)reply["total"] > 0 && !reply["data"].Any()
                ? ("warn", "Missing permission for !followage. " + SignInAgain)
                : ("good", "Ready.");
        }

        (string, string) Ads()
        {
            AdSchedule ads = Bot.Twitch.Ads();
            return ads?.NextUtc == null
                ? ("good", "Ready. No ads scheduled.")
                : ("good", "Ready.");
        }

        (string, string) BlockedTerms()
        {
            List<string> terms = Bot.Cph.TwitchGetBlockedTerms();
            return terms == null
                ? ("warn", "Couldn’t load your blocked terms. " + SignInAgain)
                : ("good", terms.Count == 1 ? "One blocked term found." : terms.Count + " blocked terms found.");
        }

        static Line Present(bool arriving) => new()
        {
            Id = "present", Name = "Who is in chat",
            State = arriving ? "good" : "warn",
            Text = arriving
                ? "Ready."
                : "Not received yet. In Streamer.bot’s Twitch settings, set Present Viewers to Live Update, 1 minute."
        };

        (string, string) Obs() => Bot.Cph.ObsIsConnected()
            ? ("good", "Connected.")
            : ("warn", "Not connected. Set it up in Streamer.bot under Stream Apps.");

        static Line Overlay(bool open) => new()
        {
            Id = "overlay", Name = "Alert overlay",
            State = open ? "good" : "warn",
            Text = open ? "Connected." : "Not open in OBS. Copy the address from the Alerts page."
        };
    }
}
