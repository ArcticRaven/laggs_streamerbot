using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // What is kept about a person for her and her mods: written notes, and what Twitch reports.
    public sealed class ModRecord : Module
    {
        const int LongestNote = 400;
        const int NotesShown = 5;
        const int WhisperLength = 480;
        const int EntriesShown = 200;

        public ModRecord(Bot bot) : base(bot) { }

        public override void Start()
        {
            Bot.On(EventType.TwitchUserTimedOut, e => Keep(e, "timeout"));
            Bot.On(EventType.TwitchUserUntimedOut, e => Keep(e, "untimeout"));
            Bot.On(EventType.TwitchUserBanned, e => Keep(e, "ban"));
            Bot.On(EventType.TwitchUserUnbanned, e => Keep(e, "unban"));
            Bot.On(EventType.TwitchWarnedUser, e => Keep(e, "warning"));

            Bot.On(EventType.TwitchWhisper, Whispered);
            Bot.On(EventType.TwitchBotWhisper, Whispered);

            Bot.Router.Add("note", "Mods", "Saves a private note about someone. Whisper it to the bot.", Roles.Mod, 0, 0, Note).Whisper = true;
            Bot.Router.Add("notes", "Mods", "Whispers back someone’s notes and totals.", Roles.Mod, 0, 0, Notes).Whisper = true;

            Bot.Web.Get("moderation/person", r => Person(r.Query["viewer"]));
            Bot.Web.Post("moderation/person/note", AddNote);
            Bot.Web.Post("moderation/person/delete", DeleteEntry);
        }

        void Whispered(Event e)
        {
            string userId = e.Text("userId"), login = e.Text("userName");
            if (userId.Length == 0 || Bot.People.IsIgnored(Platform.Twitch, userId, login)) return;
            // Whispers don't say who is a mod.
            Bot.Router.Handle(new ChatMessage
            {
                Platform = Platform.Twitch,
                UserId = userId,
                Login = login,
                Name = e.Text("user", login),
                Text = e.Text("message", e.Text("rawInput")).Trim(),
                Roles = Bot.People.RolesFor(Platform.Twitch, userId, 1, false, false, Bot.Twitch.IsMod(userId)),
                Source = e
            }, true);
        }

        void Keep(Event e, string kind)
        {
            string userId = e.Text("userId"), login = e.Text("userName");
            if (e.IsTest || userId.Length == 0) return;
            string key = Viewer.KeyFor(Platform.Twitch, userId);
            bool warning = kind == "warning";
            Viewer viewer = Bot.Viewers.Find(key) ?? Bot.Viewers.See(key, login, e.Text("user", login));
            Count(viewer, kind, 1);
            Bot.Viewers.Changed(viewer);
            Store.ModNotes.Insert(new ModNote
            {
                Utc = DateTime.UtcNow,
                Viewer = key,
                Login = login,
                Kind = kind,
                By = warning ? e.Text("moderator.userName") : e.Text("createdByDisplayName"),
                Text = kind is "untimeout" or "unban" ? null : e.Text("reason"),
                Seconds = kind == "timeout" ? e.Number("duration") : 0
            });
            Bot.Web.Push("modRecord", new { Viewer = key });
        }

        static void Count(Viewer viewer, string kind, int change)
        {
            if (kind == "timeout") viewer.Timeouts = Math.Max(0, viewer.Timeouts + change);
            else if (kind == "ban") viewer.Bans = Math.Max(0, viewer.Bans + change);
            else if (kind == "warning") viewer.Warnings = Math.Max(0, viewer.Warnings + change);
        }

        // A removed message no longer counts against someone.
        internal static void Uncount(Bot bot, ModEntry entry)
        {
            if (entry.Action is not ("deleted" or "timeout") || bot.Viewers.Find(entry.Viewer) is not Viewer viewer) return;
            viewer.Removed = Math.Max(0, viewer.Removed - 1);
            bot.Viewers.Changed(viewer);
        }

        void Note(Call call)
        {
            if (!call.Whispered) { call.Reply("moderationWhisperOnly", "user", call.Message.Name); return; }
            int space = call.Input.IndexOf(' ');
            string text = space < 0 ? "" : call.Input.Substring(space + 1).Trim();
            if (text.Length == 0) { call.Reply("moderationNoteHelp"); return; }
            if (text.Length > LongestNote) { call.Reply("moderationNoteLong", "length", text.Length.ToString(CultureInfo.InvariantCulture)); return; }
            PersonFinder.Find(Bot, call, call.Input.Substring(0, space), (key, login, name) =>
            {
                // Her panel only opens the record of someone with a viewer row.
                if (Bot.Viewers.Find(key) == null) Bot.Viewers.See(key, login, name);
                Write(key, login, call.Message.Name, text);
                call.Reply("moderationNoteSaved", "target", name);
            });
        }

        void Write(string key, string login, string by, string text)
        {
            Store.ModNotes.Insert(new ModNote { Utc = DateTime.UtcNow, Viewer = key, Login = login, Kind = "note", By = by, Text = text });
            Bot.Web.Push("modRecord", new { Viewer = key });
        }

        void Notes(Call call)
        {
            if (!call.Whispered) { call.Reply("moderationWhisperOnly", "user", call.Message.Name); return; }
            string typed = call.Words.FirstOrDefault() ?? "";
            PersonFinder.Find(Bot, call, typed, (key, _, name) =>
            {
                Viewer viewer = Bot.Viewers.Find(key);
                List<ModNote> notes = Store.ModNotes.Find(n => n.Viewer == key && n.Kind == "note")
                    .OrderByDescending(n => n.Id).Take(NotesShown).ToList();
                string totals = Bot.Wording.Pick("moderationTotals", Platform.Twitch, "target", name,
                    "removed", Text(viewer?.Removed), "timeouts", Text(viewer?.Timeouts),
                    "warnings", Text(viewer?.Warnings), "bans", Text(viewer?.Bans));
                string list = notes.Count == 0
                    ? Bot.Wording.Pick("moderationNoNotes", Platform.Twitch, "target", name)
                    : InShort(notes, WhisperLength - (totals?.Length ?? 0));
                string answer = (totals + " " + list).Trim();
                if (answer.Length > 0) call.Whisper(answer);
            });
        }

        static string Text(int? number) => (number ?? 0).ToString(CultureInfo.InvariantCulture);

        // Every note gets an equal share of the room, and what short ones leave over goes to the long ones.
        static string InShort(List<ModNote> notes, int room)
        {
            List<string> lines = notes.Select(n =>
                Dates.ShortDay(n.Utc) + ", " + n.By + ": " + n.Text).ToList();
            int left = room - 3 * lines.Count, waiting = lines.Count, each = 0;
            foreach (string line in lines.OrderBy(l => l.Length))
            {
                each = left / waiting--;
                left -= Math.Min(line.Length, each);
            }
            return string.Join(" | ", lines.Select(l => l.Length <= each ? l : l.Substring(0, each - 1) + "…"));
        }

        object Person(string key)
        {
            if (string.IsNullOrEmpty(key)) throw new InvalidValueException("Choose a person first.");
            Viewer viewer = Bot.Viewers.Find(key);
            var removed = Store.ModLog.Find(m => m.Viewer == key && m.Action != "refused").OrderByDescending(m => m.Id).Take(EntriesShown).Select(m => new
            {
                Source = "log", m.Id, m.Utc, Kind = m.Action, By = m.Filter, m.Text, Seconds = 0, m.Fine
            });
            var written = Store.ModNotes.Find(n => n.Viewer == key).OrderByDescending(n => n.Id).Take(EntriesShown).Select(n => new
            {
                Source = "note", n.Id, n.Utc, n.Kind, n.By, n.Text, n.Seconds, Fine = false
            });
            return new
            {
                Viewer = key,
                viewer?.Login,
                viewer?.Name,
                Removed = viewer?.Removed ?? 0,
                Timeouts = viewer?.Timeouts ?? 0,
                Warnings = viewer?.Warnings ?? 0,
                Bans = viewer?.Bans ?? 0,
                Entries = removed.Concat(written).OrderByDescending(e => e.Utc).ToList()
            };
        }

        object AddNote(Request request)
        {
            JObject data = request.Data;
            string key = (string)data["viewer"], text = ((string)data["text"] ?? "").Trim();
            Viewer viewer = Bot.Viewers.Find(key ?? "") ?? throw new InvalidValueException("The bot doesn’t know this person.");
            if (text.Length is 0 or > LongestNote) throw new InvalidValueException($"A note can have 1 to {LongestNote} characters.");
            Write(key, viewer.Login, Bot.Twitch.Broadcaster?.Name ?? "You", text);
            return Person(key);
        }

        object DeleteEntry(Request request)
        {
            JObject data = request.Data;
            int id = (int?)data["id"] ?? 0;
            if ((string)data["source"] == "log")
            {
                ModEntry entry = Store.ModLog.FindById(id) ?? throw new InvalidValueException("That entry is gone.");
                Store.ModLog.Delete(id);
                if (!entry.Fine) Uncount(Bot, entry);
                return Person(entry.Viewer);
            }

            ModNote note = Store.ModNotes.FindById(id) ?? throw new InvalidValueException("That entry is gone.");
            Store.ModNotes.Delete(id);
            if (Bot.Viewers.Find(note.Viewer) is Viewer viewer)
            {
                Count(viewer, note.Kind, -1);
                Bot.Viewers.Changed(viewer);
            }
            return Person(note.Viewer);
        }
    }
}
