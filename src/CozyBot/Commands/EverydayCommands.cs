using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    public sealed class EverydayCommands : Module
    {
        const int ClipSeconds = 30;
        const int MaxMarkerNote = 140;
        const int MaxQuestion = 60;
        const int MaxAnswer = 25;
        const int LongestPollSeconds = 1800;
        const int MaxMuteMinutes = 1440;
        // Leaves room for the sentence around the list within 480 and 200 characters.
        const int TwitchListLength = 420;
        const int YouTubeListLength = 160;

        TextCommands texts;
        DateTime pollEndsUtc;

        public EverydayCommands(Bot bot) : base(bot) { }

        public override void Start()
        {
            texts = Bot.Modules.OfType<TextCommands>().Single();
            Router router = Bot.Router;
            router.Add("commands", "Everyone", "Lists the commands this person can use.",
                Roles.Everyone, 15, 60, ListCommands, "help").YouTube = true;
            router.Add("uptime", "Everyone", "Says how long the stream has been on.", Roles.Everyone, 10, 30, Uptime).YouTube = true;
            router.Add("rules", "Everyone", "Shows the chat rules.", Roles.Everyone, 30, 60, c => c.Reply("commandsRules")).YouTube = true;
            router.Add("lurk", "Everyone", "A friendly line for someone who stays quietly.",
                Roles.Everyone, 0, 60, c => Greet(c, "commandsLurk")).YouTube = true;
            router.Add("unlurk", "Everyone", "A friendly line for someone who is back.",
                Roles.Everyone, 0, 60, c => Greet(c, "commandsUnlurk")).YouTube = true;
            router.Add("clip", "Everyone", "Makes a 30 second clip and posts its link.", Roles.Everyone, 30, 120, Clip).LiveOnly = true;

            router.Add("marker", "Mods and Editors", "Adds a stream marker, with a note if you like.",
                Roles.Mod | Roles.Editor, 0, 0, Marker).LiveOnly = true;
            router.Add("poll", "Mods and Editors", "Starts a Twitch poll.", Roles.Mod | Roles.Editor, 0, 0, Poll);
            router.Add("mutebot", "Mods", "Keeps the bot quiet until the next stream, or for some minutes.",
                Roles.Mod, 0, 0, Mute).YouTube = true;
            router.Add("unmutebot", "Mods", "Lets the bot talk again.", Roles.Mod, 0, 0, Unmute).YouTube = true;

            Bot.On(EventType.TwitchPollCreated, e => pollEndsUtc = e.Utc.AddSeconds(e.Number("poll.Duration", LongestPollSeconds)));
            foreach (EventType over in new[] { EventType.TwitchPollCompleted, EventType.TwitchPollTerminated, EventType.TwitchPollArchived })
                Bot.On(over, e => pollEndsUtc = default);
        }

        void ListCommands(Call call)
        {
            ChatMessage message = call.Message;
            int room = message.Platform == Platform.Twitch ? TwitchListLength : YouTubeListLength;
            IEnumerable<string> names = Bot.Router.All.Where(c => IsUsable(c, message)).Select(c => c.Name).Concat(texts.UsableBy(message));
            foreach (string list in Pack(names, room).Take(2)) call.Reply("commandsList", "list", list);
        }

        bool IsUsable(Command command, ChatMessage message) =>
            Options.Commands[command.Name].On
            && (message.Platform == Platform.Twitch || command.YouTube)
            && (!command.LiveOnly || Bot.Live.IsLive)
            && (command.Name != "rules" || HasRules())
            // Everyone may type these two, but only to hear that the list is hers.
            && (command.Name is not ("task" or "done") || message.Is(Roles.Streamer))
            && Bot.Router.MayUse(command, message);

        bool HasRules()
        {
            MessageText rules = Bot.Wording.Get("commandsRules");
            return rules.On && rules.Variants.Count > 0;
        }

        static IEnumerable<string> Pack(IEnumerable<string> names, int room)
        {
            string line = "";
            foreach (string name in names)
            {
                if (line.Length + name.Length + 3 > room)
                {
                    yield return line;
                    line = "";
                }
                line += (line.Length == 0 ? "!" : ", !") + name;
            }
            if (line.Length > 0) yield return line;
        }

        void Uptime(Call call)
        {
            string streamer = Bot.Twitch.Broadcaster?.Name;
            if (Bot.Live.IsLive)
                call.Reply("commandsUptime", "streamer", streamer, "time", Words.Span(DateTime.UtcNow - Bot.Live.Stream.StartUtc));
            else call.Reply("commandsUptimeOffline", "streamer", streamer, "schedule", texts.Works("schedule") ? "!schedule" : null);
        }

        void Greet(Call call, string key)
        {
            ChatMessage message = call.Message;
            Chat.SayOn(message.Platform, key, Voice.Viewer, Words.About(Bot.Viewers.Find(message.ViewerKey), "user", message.Name));
        }

        void Clip(Call call)
        {
            string viewer = call.Message.ViewerKey;
            call.Try(Bot, () => Bot.Cph.CreateClip(null, ClipSeconds)?.Url, url =>
            {
                Bot.Live.Record("clip", viewer, 0, url);
                call.Reply("commandsClip", "url", url);
            });
        }

        void Marker(Call call)
        {
            string note = call.Input.Length > MaxMarkerNote ? call.Input.Substring(0, MaxMarkerNote) : call.Input;
            string viewer = call.Message.ViewerKey;
            call.Try(Bot, () => Bot.Cph.CreateStreamMarker(note) != null, _ =>
            {
                Bot.Live.Record("marker", viewer, 0, note);
                call.Reply("commandsMarker");
            });
        }

        void Poll(Call call)
        {
            List<string> parts = call.Input.Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count is < 3 or > 6 || parts[0].Length > MaxQuestion || parts.Skip(1).Any(p => p.Length > MaxAnswer))
            {
                call.Reply("commandsPollHelp");
                return;
            }
            if (pollEndsUtc > DateTime.UtcNow) { call.Reply("commandsPollRunning"); return; }

            string question = parts[0];
            List<string> answers = parts.Skip(1).ToList();
            int seconds = Options.General.PollSeconds;
            call.Try(Bot, () => Bot.Cph.TwitchPollCreate(question, answers, seconds), _ =>
            {
                pollEndsUtc = DateTime.UtcNow.AddSeconds(seconds);
                call.Reply("commandsPollOpen", "question", question);
            });
        }

        void Mute(Call call)
        {
            call.Reply("commandsMute");
            bool timed = int.TryParse(call.Words.FirstOrDefault()?.TrimEnd('m', 'i', 'n', 's'), out int minutes) && minutes > 0;
            Chat.Mute(timed ? DateTime.UtcNow.AddMinutes(Math.Min(minutes, MaxMuteMinutes)) : DateTime.MaxValue);
        }

        void Unmute(Call call)
        {
            if (!Chat.Muted) return;
            Chat.Mute(null);
            call.Reply("commandsUnmute");
        }
    }
}
