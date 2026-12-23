using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    public sealed class TextCommand
    {
        [BsonId] public string Name { get; set; }
        public List<string> Variants { get; set; } = new();
        public Roles Roles { get; set; } = Roles.Everyone;
        public int Cooldown { get; set; } = 15;
        public int UserCooldown { get; set; } = 30;
        public bool On { get; set; } = true;
        public List<string> Aliases { get; set; } = new();
        public int Uses { get; set; }
        public DateTime UpdatedUtc { get; set; }

        [BsonIgnore] public bool Answers => On && Variants.Count > 0;

        public TextCommand Copy() => new()
        {
            Name = Name, Variants = Variants.ToList(), Roles = Roles, Cooldown = Cooldown, UserCooldown = UserCooldown,
            On = On, Aliases = Aliases.ToList(), Uses = Uses, UpdatedUtc = UpdatedUtc
        };
    }

    // Commands that answer with a text, made in chat or in the panel.
    public sealed class TextCommands : Module
    {
        const int MaxText = 400;
        const int MaxCooldown = 3600;
        const int MaxName = 25;
        const string Privacy = "I keep counts like visits and watch time, not your chat. Only removed messages and mod notes " +
            "are saved as text. !forgetme deletes your counts.";
        static readonly Regex GoodName = new("^[a-z0-9_]{1,25}$", RegexOptions.Compiled);

        readonly Dictionary<string, TextCommand> commands = new();
        Dictionary<string, TextCommand> names = new();
        CommandUses uses;

        public TextCommands(Bot bot) : base(bot) { }

        ILiteCollection<TextCommand> Table => Store.Of<TextCommand>("commands_custom");

        public override void Start()
        {
            uses = Bot.Modules.OfType<CommandUses>().Single();
            AddReadyMade();
            foreach (TextCommand command in Table.FindAll()) commands[command.Name] = command;
            IndexNames();

            Bot.Router.Custom = Answer;
            Bot.Hooks.CustomTexts = () => commands.Values.SelectMany(c => c.Variants);

            Roles team = Roles.Mod | Roles.Editor;
            Bot.Router.Add("addcom", "Mods and Editors", "Makes a new text command.", team, 0, 0, AddFromChat);
            Bot.Router.Add("editcom", "Mods and Editors", "Changes the first text of a text command.", team, 0, 0, EditFromChat);
            Bot.Router.Add("delcom", "Mods and Editors", "Deletes a text command.", team, 0, 0, DeleteFromChat);

            Bot.Web.Get("commands/custom", r => State());
            Bot.Web.Post("commands/custom", r => SaveFromPanel(r.Data));
            Bot.Web.Post("commands/custom/delete", r => DeleteFromPanel((string)r.Data["name"]));
            Bot.Web.Post("commands/custom/duplicate", r => Duplicate((string)r.Data["name"]));
        }

        void AddReadyMade()
        {
            if (Store.GetState<bool>("readyMadeCommands")) return;
            foreach (string name in new[] { "discord", "socials", "schedule", "youtube" })
                Table.Upsert(new TextCommand { Name = name, On = false, UpdatedUtc = DateTime.UtcNow });
            Table.Upsert(new TextCommand { Name = "privacy", Variants = { Privacy }, UpdatedUtc = DateTime.UtcNow });
            Store.SetState("readyMadeCommands", true);
        }

        void IndexNames()
        {
            names = new Dictionary<string, TextCommand>();
            foreach (TextCommand command in commands.Values)
                foreach (string alias in command.Aliases) names[alias] = command;
            foreach (TextCommand command in commands.Values) names[command.Name] = command;
        }

        public bool Works(string name) => commands.TryGetValue(name, out TextCommand command) && command.Answers;

        public IEnumerable<string> UsableBy(ChatMessage message) => commands.Values
            .Where(c => c.Answers && Router.Allows(c.Roles, message.Roles) && !HeldBack(c, message.Platform) && !Bot.Router.IsTaken(c.Name))
            .Select(c => c.Name);

        // Twitch's simulcast rules forbid sending viewers to a stream running elsewhere at the same time.
        bool HeldBack(TextCommand command, Platform platform) =>
            command.Name == "youtube" && platform == Platform.Twitch && Bot.Live.OnTwitch && Bot.Live.OnYouTube;

        bool Answer(Call call)
        {
            if (!names.TryGetValue(call.Name, out TextCommand command)) return false;
            ChatMessage message = call.Message;
            if (!command.Answers || !Router.Allows(command.Roles, message.Roles) || HeldBack(command, message.Platform)) return true;
            if (!Bot.Router.TakeCooldown("!" + command.Name, command.Cooldown, command.UserCooldown, message)) return true;

            string text = Bot.Wording.PickFrom("!" + command.Name, command.Variants,
                "user", message.Name,
                "target", TargetOf(call),
                "count", (command.Uses + 1).ToString(),
                "uptime", Bot.Live.Stream == null ? null : Words.Span(DateTime.UtcNow - Bot.Live.Stream.StartUtc),
                "title", NullIfEmpty(Bot.Live.Title),
                "game", NullIfEmpty(Bot.Live.Category));
            if (text == null) return true;
            command.Uses++;
            Table.Update(command);
            uses.Count(command.Name);
            Chat.ReplyText(message, text);
            return true;
        }

        static string NullIfEmpty(string text) => text.Length == 0 ? null : text;

        // Only a name is repeated, so nobody can make the bot post a link for them.
        static string TargetOf(Call call)
        {
            string typed = call.Words.FirstOrDefault()?.TrimStart('@') ?? "";
            return typed.Length is > 0 and <= 30 && typed.All(c => char.IsLetterOrDigit(c) || c == '_') ? typed : call.Message.Name;
        }

        static bool ReadNameAndText(Call call, out string name, out string text)
        {
            string[] parts = call.Input.Split(new[] { ' ' }, 2);
            name = CleanName(parts[0]);
            text = parts.Length > 1 ? parts[1].Trim() : "";
            return GoodName.IsMatch(name) && text.Length is > 0 and <= MaxText && !Wording.StartsCommand(text);
        }

        static string CleanName(string typed) => (typed ?? "").Trim().TrimStart('!').ToLowerInvariant();

        void AddFromChat(Call call)
        {
            if (!ReadNameAndText(call, out string name, out string text)) { call.Reply("customHelp"); return; }
            names.TryGetValue(name, out TextCommand existing);
            if (Bot.Router.IsTaken(name) || existing?.Variants.Count > 0) { call.Reply("customTaken", "name", name); return; }
            SaveText(call, existing ?? new TextCommand { Name = name }, text);
        }

        void EditFromChat(Call call)
        {
            if (!ReadNameAndText(call, out string name, out string text)) { call.Reply("customHelp"); return; }
            if (FindForChange(call, name) is TextCommand command) SaveText(call, command, text);
        }

        void DeleteFromChat(Call call)
        {
            if (FindForChange(call, CleanName(call.Input)) is not TextCommand command) return;
            Replace(command.Name, null);
            call.Reply("customRemoved", "name", command.Name);
        }

        TextCommand FindForChange(Call call, string name)
        {
            if (Bot.Router.IsTaken(name)) call.Reply("customBuiltIn", "name", name);
            else if (names.TryGetValue(name, out TextCommand command)) return command;
            else if (GoodName.IsMatch(name)) call.Reply("customMissing", "name", name);
            else call.Reply("customHelp");
            return null;
        }

        void SaveText(Call call, TextCommand command, string text)
        {
            TextCommand changed = command.Copy();
            if (changed.Variants.Count == 0) { changed.Variants.Add(text); changed.On = true; }
            else changed.Variants[0] = text;
            Replace(command.Name, changed);
            call.Reply(changed.On ? "customSaved" : "customSavedOff", "name", changed.Name);
        }

        // Null removes the command. A different name in fresh renames it.
        void Replace(string name, TextCommand fresh)
        {
            if (fresh != null)
            {
                if (commands.TryGetValue(name, out TextCommand current)) fresh.Uses = current.Uses;
                fresh.UpdatedUtc = DateTime.UtcNow;
            }
            commands.Remove(name);
            if (fresh?.Name != name) Table.Delete(name);
            if (fresh != null)
            {
                commands[fresh.Name] = fresh;
                Table.Upsert(fresh);
            }
            IndexNames();
            Bot.Web.Push("customCommands", State());
        }

        object State() => new { Commands = commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal) };

        object SaveFromPanel(JObject data)
        {
            var fresh = data.ToObject<TextCommand>(Json.Serializer);
            string was = CleanName((string)data["was"]);
            TextCommand old = null;
            if (was.Length > 0) old = Find(was);
            Check(fresh, old);
            if (old?.Variants.Count == 0 && fresh.Variants.Count > 0) fresh.On = true;

            TextCommand before = old?.Copy();
            Replace(old?.Name ?? fresh.Name, fresh);
            Bot.Undo.Push("command", () => Replace(fresh.Name, before));
            return State();
        }

        TextCommand Find(string name) => commands.TryGetValue(name ?? "", out TextCommand command)
            ? command
            : throw new InvalidValueException("That command is gone. Someone may have deleted it.");

        void Check(TextCommand fresh, TextCommand old)
        {
            fresh.Name = CleanName(fresh.Name);
            fresh.Aliases = fresh.Aliases.Select(CleanName).Where(a => a.Length > 0 && a != fresh.Name).Distinct().ToList();
            fresh.Variants = fresh.Variants.Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).ToList();
            foreach (string name in fresh.Aliases.Prepend(fresh.Name)) CheckName(name, old);
            if (fresh.Variants.Any(v => v.Length > MaxText)) throw new InvalidValueException($"Keep each text to {MaxText} characters.");
            if (fresh.Variants.Any(Wording.StartsCommand)) throw new InvalidValueException("A message can’t start with / or a dot.");
            if (fresh.Cooldown is < 0 or > MaxCooldown || fresh.UserCooldown is < 0 or > MaxCooldown)
                throw new InvalidValueException($"Use a number from 0 to {MaxCooldown}.");
        }

        void CheckName(string name, TextCommand old)
        {
            if (!GoodName.IsMatch(name)) throw new InvalidValueException("Names are 1 to 25 letters, digits or _.");
            if (Bot.Router.IsTaken(name) || names.TryGetValue(name, out TextCommand owner) && owner != old)
                throw new InvalidValueException("!" + name + " is already in use.");
        }

        object DeleteFromPanel(string name)
        {
            TextCommand old = Find(name);
            Replace(name, null);
            Bot.Undo.Push("command", () => Replace(name, old));
            return State();
        }

        object Duplicate(string name)
        {
            TextCommand copy = Find(name).Copy();
            copy.Name = FreeName(name);
            copy.Aliases.Clear();
            copy.Uses = 0;
            Replace(copy.Name, copy);
            Bot.Undo.Push("command", () => Replace(copy.Name, null));
            return State();
        }

        string FreeName(string name)
        {
            for (int i = 2; ; i++)
            {
                string number = i.ToString();
                string free = name.Substring(0, Math.Min(name.Length, MaxName - number.Length)) + number;
                if (!names.ContainsKey(free) && !Bot.Router.IsTaken(free)) return free;
            }
        }
    }
}
