using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // !watchtime, !followage, !stats, !forgetme and !rememberme.
    public sealed class Lifetime : Module
    {
        const string FollowageOff = "followageRefused";
        const int MostRemembered = 1000;
        static readonly TimeSpan ConfirmWithin = TimeSpan.FromSeconds(60);
        static readonly TimeSpan FollowFresh = TimeSpan.FromHours(1);

        readonly History history;
        readonly Dictionary<string, DateTime> confirmUntil = new();
        readonly Dictionary<string, DateTime> followChecked = new();
        volatile bool mayReadFollows;

        public Lifetime(Bot bot, History history) : base(bot) => this.history = history;

        public override void Start()
        {
            Bot.Router.Add("watchtime", "Everyone", "Shows how long someone has been in chat.", Roles.Everyone, 5, 60, WatchTime);
            Bot.Router.Add("followage", "Everyone", "Shows how long someone has followed.", Roles.Everyone, 5, 60, Followage);
            Bot.Router.Add("stats", "Everyone", "Shows someone’s lifetime numbers.", Roles.Everyone, 5, 60, Stats, "mystats");
            // A cooldown would swallow the confirmation, so ForgetMe ignores a repeated question itself.
            Bot.Router.Add("forgetme", "Everyone", "Deletes someone’s own history after they confirm.", Roles.Everyone, 0, 0, ForgetMe).YouTube = true;
            Bot.Router.Add("rememberme", "Everyone", "Starts counting again for someone who used !forgetme.", Roles.Everyone, 0, 60, RememberMe)
                .YouTube = true;
            Bot.Settings.Watch("commands.followage", ShowFollowageNotice);
            Bot.Started += ShowFollowageNotice;
            Bot.Hooks.Forgotten += key => followChecked.Remove(key);
        }

        // Mods can put a name after the command. Null means the person who typed it.
        static string OtherPerson(Call call) =>
            call.Input.Length > 0 && call.Message.Is(Roles.Mod | Roles.Streamer) ? Viewers.CleanLogin(call.Words[0]) : null;

        // False when there is nobody to tell about, and they have been told so. The viewer is null for someone never counted.
        bool FindTarget(Call call, out Viewer viewer, out string name)
        {
            string other = OtherPerson(call);
            if (other == null ? call.Message.Is(Roles.Streamer) : other == Bot.Twitch.Broadcaster?.Login)
            {
                viewer = null;
                name = null;
                call.Reply("watchtimeSelf", "user", Bot.Twitch.Broadcaster?.Name ?? call.Message.Name);
                return false;
            }
            viewer = other == null ? Bot.Viewers.Find(call.Message.ViewerKey) : Bot.Viewers.FindByLogin(other);
            name = other == null ? call.Message.Name : viewer?.Name;
            if (other == null || viewer != null) return true;
            call.Reply("unknownPerson", "input", other);
            return false;
        }

        void WatchTime(Call call)
        {
            if (!FindTarget(call, out Viewer viewer, out string name)) return;
            if (viewer?.OptOut == true) call.Reply("watchtimeOptedOut", "user", name);
            else if (viewer == null || viewer.Minutes < 5) call.Reply("watchtimeNew", "user", name);
            else call.Reply("watchtime", Words.About(viewer, "user", name, "time", Words.Span(TimeSpan.FromMinutes(viewer.Minutes))));
        }

        void Stats(Call call)
        {
            if (!FindTarget(call, out Viewer viewer, out string name)) return;
            if (viewer?.OptOut == true) { call.Reply("watchtimeOptedOut", "user", name); return; }
            if (viewer == null) { call.Reply("watchtimeNew", "user", name); return; }
            if (viewer.FollowedUtc != null || viewer.Platform != Platform.Twitch || IsChecked(viewer) || !FollowageOn)
            {
                TellStats(call, viewer, name);
                return;
            }
            LookUpFollow(viewer, viewer.UserId, name, _ => TellStats(call, viewer, name), e =>
            {
                Refused(e);
                TellStats(call, viewer, name);
            });
        }

        void TellStats(Call call, Viewer viewer, string name)
        {
            if (!Bot.Wording.Get("stats").On) return;
            string[] about = Words.About(viewer, "user", name);
            string line = Bot.Wording.Pick("stats", Platform.Twitch, about);
            if (line != null) { Chat.ReplyText(call.Message, line); return; }
            // Each full line needs numbers this person doesn't have yet.
            string numbers = Words.List(Numbers(viewer));
            if (numbers.Length > 0) call.Reply("statsShort", "user", name, "numbers", numbers);
            else call.Reply("watchtimeNew", "user", name);
        }

        static IEnumerable<string> Numbers(Viewer viewer)
        {
            if (viewer.FollowedUtc is DateTime followed) yield return "following " + Words.Since(followed);
            if (viewer.Streams > 0) yield return Words.Count(viewer.Streams, "stream");
            if (viewer.Minutes >= 5) yield return Words.Span(TimeSpan.FromMinutes(viewer.Minutes)) + " together";
            if (viewer.Messages > 0) yield return Words.Count(viewer.Messages, "message");
            if (viewer.FocusSessions > 0) yield return Words.Count(viewer.FocusSessions, "focus session");
        }

        void Followage(Call call)
        {
            string other = OtherPerson(call);
            Person streamer = Bot.Twitch.Broadcaster;
            if (streamer == null) { call.Reply("refused"); return; }
            if (other == null ? call.Message.Is(Roles.Streamer) : other == streamer.Login)
            {
                call.Reply("followageSelf", "user", streamer.Name);
                return;
            }

            Viewer viewer = other == null ? Bot.Viewers.Find(call.Message.ViewerKey) : Bot.Viewers.FindByLogin(other);
            if (viewer?.Platform == Platform.YouTube) viewer = null;
            string name = other == null ? call.Message.Name : viewer?.Name ?? other;
            if (viewer?.Counted == true && IsChecked(viewer))
            {
                TellFollowage(call, viewer, name, viewer.FollowedUtc);
                return;
            }
            LookUpFollow(viewer, other == null ? call.Message.UserId : viewer?.UserId, name, found =>
            {
                if (found.Known) TellFollowage(call, viewer, found.Name, found.Since);
                else call.Reply("unknownPerson", "input", other);
            }, e =>
            {
                if (!Refused(e) && viewer?.FollowedUtc != null) TellFollowage(call, viewer, name, viewer.FollowedUtc);
                else call.Reply("refused");
            });
        }

        void TellFollowage(Call call, Viewer viewer, string name, DateTime? since)
        {
            if (since == null) { call.Reply("followageNone", "user", name); return; }
            call.Reply("followage", Words.About(viewer, "user", name, "time", Words.Since(since.Value), "streamer", Bot.Twitch.Broadcaster.Name));
        }

        bool FollowageOn => Options.Commands["followage"].On;
        bool IsChecked(Viewer viewer) => followChecked.TryGetValue(viewer.Key, out DateTime when) && DateTime.UtcNow - when < FollowFresh;

        sealed class Found
        {
            public bool Known;
            public string Name;
            public DateTime? Since;
        }

        // A null userId is looked up by name first.
        void LookUpFollow(Viewer viewer, string userId, string name, Action<Found> done, Action<Exception> failed)
        {
            Bot.Loop.Background(() =>
            {
                Person person = userId == null ? Bot.Twitch.FindPerson(name) : new Person { Id = userId, Name = name };
                return person == null ? new Found() : new Found { Known = true, Name = person.Name, Since = FollowedSince(person.Id) };
            }, found =>
            {
                if (found.Known && viewer?.Counted == true)
                {
                    viewer.FollowedUtc = found.Since;
                    Bot.Viewers.Changed(viewer);
                    if (followChecked.Count >= MostRemembered) followChecked.Clear();
                    followChecked[viewer.Key] = DateTime.UtcNow;
                }
                done(found);
            }, failed);
        }

        // Without the permission Twitch can answer with only the total, which looks the same as not following.
        DateTime? FollowedSince(string userId)
        {
            DateTime? since = Bot.Twitch.FollowedSince(userId);
            if (since != null || mayReadFollows) return since;
            JObject anyone = Bot.Twitch.Call("GET", "channels/followers?first=1&broadcaster_id=" + Bot.Twitch.Broadcaster.Id);
            if ((int)anyone["total"] > 0 && !anyone["data"].Any())
                throw new TwitchRefusedException(403, "The login may not read follow dates.");
            mayReadFollows = true;
            return null;
        }

        // True when Twitch won't allow the lookup at all, so the command is switched off.
        bool Refused(Exception e)
        {
            Bot.Log.Warn("Couldn't look up a follow date: " + e.Message);
            if (e is not TwitchRefusedException { Status: 401 or 403 }) return false;
            Store.SetState(FollowageOff, true);
            if (FollowageOn) Bot.Settings.Set("commands.followage.on", false, false);
            return true;
        }

        void ShowFollowageNotice()
        {
            if (!Store.GetState<bool>(FollowageOff)) return;
            if (FollowageOn) Store.SetState(FollowageOff, false);
            Bot.SetNotice(FollowageOff, FollowageOn ? null
                : "!followage is off because Twitch refused to look up follow dates. Connect Twitch again in Streamer.bot, then switch the command back on.");
        }

        void ForgetMe(Call call)
        {
            ChatMessage message = call.Message;
            if (message.Is(Roles.Streamer)) return;
            DateTime now = DateTime.UtcNow;
            foreach (string old in confirmUntil.Where(c => c.Value < now).Select(c => c.Key).ToList()) confirmUntil.Remove(old);

            bool asked = confirmUntil.ContainsKey(message.ViewerKey);
            if (call.Input.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                if (!asked) return;
                confirmUntil.Remove(message.ViewerKey);
                history.Forget(message.ViewerKey);
                call.Reply("forgetmeDone", "user", message.Name);
                Bot.Web.Push("people", null);
            }
            else if (!asked)
            {
                confirmUntil[message.ViewerKey] = now + ConfirmWithin;
                call.Reply("forgetmeAsk", "user", message.Name);
            }
        }

        void RememberMe(Call call)
        {
            ChatMessage message = call.Message;
            if (Bot.Viewers.Find(message.ViewerKey) is not { OptOut: true } viewer) return;
            history.Remember(viewer);
            Bot.Viewers.See(message.ViewerKey, message.Login, message.Name);
            call.Reply("rememberme", "user", message.Name);
        }
    }
}
