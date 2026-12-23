using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // The panel's general routes: state, options, wording, undo, mute and the password lock.
    public sealed class PanelApi : Module
    {
        const int MinPassword = 4;
        const int MaxPassword = 200;
        static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(30);
        static readonly Regex CommandName = new("^[a-z0-9_]{1,25}$", RegexOptions.Compiled);

        readonly Connections connections;
        OptionCatalog catalog;
        (string Text, DateTime Utc) lastTest;

        public PanelApi(Bot bot) : base(bot) => connections = new Connections(bot);

        public override void Start()
        {
            connections.Start();
            Bot.Started += () =>
            {
                catalog = new OptionCatalog(Options);
                connections.Ask();
            };
            // Chat commands change options too, so every open panel reads them again.
            Bot.Settings.Watch("", () => Bot.Web.Push("settings", null));

            Bot.Web.Get("state", r => State());
            Bot.Web.Get("settings", r => catalog.Describe(Bot.Settings.Current(), Bot.Settings.Defaults));
            Bot.Web.Post("settings/set", SetOption);
            Bot.Web.Post("settings/reset", ResetOption);
            Bot.Web.Post("stream-types/rename", RenameType);
            Bot.Web.Get("commands", r => Bot.Router.All.Select(Describe));
            Bot.Web.Get("messages", r => new { samples = Samples.Values, items = Bot.Wording.Defaults.Keys.Select(DescribeMessage) });
            Bot.Web.Post("messages/set", SetMessage);
            Bot.Web.Post("messages/reset", ResetMessage);
            Bot.Web.Post("messages/test", TestMessage);
            Bot.Web.Get("undo", r => new { Bot.Undo.Count });
            Bot.Web.Post("undo", r => StepBack());
            Bot.Web.Post("chat/mute", Mute);
            Bot.Web.Post("chat/unmute", r => { Chat.Mute(null); return Chat.State(); });
            Bot.Web.Post("password/set", SetPassword);
            Bot.Web.Post("password/clear", r => ClearPassword());
        }

        object State()
        {
            connections.Ask();
            return new
            {
                Bot.Version,
                live = Bot.Live.State(),
                chat = Chat.State(),
                popups = Bot.Popups.State(),
                Bot.Notices,
                undo = Bot.Undo.Count,
                lights = connections.State()
            };
        }

        static string Text(Request request, string name) =>
            (string)request.Data[name] ?? throw new InvalidValueException("The request is missing " + name + ".");

        object SetOption(Request request)
        {
            string path = Text(request, "path");
            JToken value = request.Data["value"];
            catalog.RequireKnown(path);
            catalog.Check(path, value);
            if (value is JArray list) value = Tidy(list);
            return Change(path, value);
        }

        object ResetOption(Request request)
        {
            string path = Text(request, "path");
            catalog.RequireKnown(path);
            return Change(path, Bot.Settings.Defaults.SelectToken(Quoted(path)));
        }

        // Command names may start with a digit, which a plain JSON path can't hold.
        static string Quoted(string path) => string.Concat(path.Split('.').Select(p => "['" + p + "']"));

        object Change(string path, JToken value)
        {
            if (path.StartsWith("commands.", StringComparison.Ordinal)) value = CheckCommand(path, value);
            if (path == "setups") CheckSetups(value.ToObject<List<StreamSetup>>(Json.Serializer));
            if (!JToken.DeepEquals(Bot.Settings.Get(path), value)) Bot.Settings.Set(path, value, path != "panel.firstSteps");
            JToken now = Bot.Settings.Get(path);
            return new { path, value = now, changed = !JToken.DeepEquals(now, Bot.Settings.Defaults.SelectToken(Quoted(path))) };
        }

        object RenameType(Request request)
        {
            string from = Text(request, "from"), to = Text(request, "to").Trim();
            if (to.Length == 0) throw new InvalidValueException("A type needs a name.");
            if (Options.General.StreamTypes.Any(t => t != from && t.Equals(to, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidValueException("There is already a type called " + to + ".");
            RenameType(from, to);
            Bot.Undo.Push("stream type", () => RenameType(to, from));
            return new { name = to };
        }

        // Everything that points at a type does so by name.
        void RenameType(string from, string to)
        {
            Retype("general.streamTypes", rows => rows);
            Retype("general.typeByCategory", rows => rows.Children<JProperty>().Select(p => p.Value));
            Retype("setups", rows => rows.Select(s => s["type"]));
            Retype("stats.plan", rows => rows.Select(s => s["type"]));
            Bot.Live.RenameType(from, to);
            Bot.Hooks.RenameType(from, to);

            void Retype(string path, Func<JToken, IEnumerable<JToken>> names)
            {
                JToken rows = Bot.Settings.Get(path);
                foreach (JToken name in names(rows).Where(n => (string)n == from).ToList()) name.Replace(to);
                Bot.Settings.Set(path, rows, false);
            }
        }

        static JArray Tidy(JArray list)
        {
            if (list.Any(v => v.Type != JTokenType.String)) return list;
            return new JArray(list.Select(v => ((string)v).Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        JToken CheckCommand(string path, JToken value)
        {
            string[] parts = path.Split('.');
            Command command = Bot.Router.All.First(c => c.Name == parts[1]);
            if (parts[2] == "roles" && (command.RoleLocked || command.Only != null))
                throw new InvalidValueException("Who can use !" + command.Name + " can’t be changed here.");
            return parts[2] == "aliases" ? CheckAliases(command, value) : value;
        }

        JToken CheckAliases(Command command, JToken value)
        {
            List<string> aliases = value.Select(v => ((string)v).TrimStart('!').ToLowerInvariant()).Distinct().ToList();
            foreach (string alias in aliases)
            {
                if (!CommandName.IsMatch(alias)) throw new InvalidValueException("Names are 1 to 25 letters, digits or _.");
                if (alias == command.Name) throw new InvalidValueException("!" + alias + " is already this command’s name.");
                if (OwnerOf(alias, command) is string owner) throw new InvalidValueException("!" + alias + " already belongs to !" + owner + ".");
            }
            return new JArray(aliases);
        }

        string OwnerOf(string name, Command except) => Bot.Router.All.FirstOrDefault(c => c != except &&
            (c.Name == name || Options.Commands[c.Name].Aliases.Contains(name, StringComparer.OrdinalIgnoreCase)))?.Name ?? OwnerAmongHers(name);

        // Her own commands belong to another module, so they are read from the database as plain rows.
        string OwnerAmongHers(string name) => Store.Of<BsonDocument>("commands_custom").FindAll()
            .FirstOrDefault(c => c["_id"].AsString == name || c["Aliases"].IsArray && c["Aliases"].AsArray.Any(a => a.AsString == name))?["_id"].AsString;

        static void CheckSetups(List<StreamSetup> setups)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (StreamSetup setup in setups)
            {
                if (string.IsNullOrWhiteSpace(setup.Name) || setup.Name.Contains(" ")) throw new InvalidValueException("A setup needs a name without spaces.");
                if (!names.Add(setup.Name)) throw new InvalidValueException("Two setups are called " + setup.Name + ".");
                StreamInfo.CheckLimits(setup.Title, setup.Tags);
            }
        }

        object Describe(Command command) => new
        {
            command.Name,
            command.Group,
            command.Help,
            command.RoleLocked,
            byPerson = command.Only != null,
            command.LiveOnly,
            command.YouTube,
            command.Whisper,
            options = Options.Commands[command.Name],
            command.Defaults
        };

        object DescribeMessage(string key)
        {
            MessageDefault start = Bot.Wording.Defaults[key];
            MessageText now = Bot.Wording.Get(key);
            return new
            {
                key, start.Group, start.Name, start.Placeholders, defaults = start.Variants,
                now.On, now.Variants, now.YouTube, changed = Bot.Wording.IsChanged(key),
                defaultUpdated = Bot.Wording.DefaultUpdated(key)
            };
        }

        string KeyIn(Request request)
        {
            string key = Text(request, "key");
            Bot.Wording.Get(key);
            return key;
        }

        object SetMessage(Request request)
        {
            string key = KeyIn(request);
            Bot.Wording.Set(key, request.Data.ToObject<MessageText>(Json.Serializer));
            Bot.Web.Push("messages", new { key });
            return DescribeMessage(key);
        }

        object ResetMessage(Request request)
        {
            string key = KeyIn(request);
            Bot.Wording.Reset(key);
            Bot.Web.Push("messages", new { key });
            return DescribeMessage(key);
        }

        object TestMessage(Request request)
        {
            string text = Samples.Fill(Text(request, "text").Trim());
            string reason = WhyNotSent(Bot.Wording.Defaults[KeyIn(request)].Group, text);
            if (reason == null)
            {
                Chat.Send(Platform.Twitch, text, Voice.Tool);
                lastTest = (text, DateTime.UtcNow);
            }
            return new { text, sent = reason == null, reason };
        }

        string WhyNotSent(string group, string text)
        {
            if (text.Length == 0) throw new InvalidValueException("There is nothing to send yet.");
            if (Wording.StartsCommand(text)) throw new InvalidValueException("A message can't start with / or a dot.");
            if (group is "Pop-ups" or "Alerts") return "This one never goes to chat.";
            if (Bot.Live.IsLive) return "You’re live, so this stayed here.";
            if (!Bot.Twitch.Ready) return "Twitch isn’t connected, so this stayed here.";
            return text == lastTest.Text && DateTime.UtcNow - lastTest.Utc < RepeatWindow ? "That line was just sent. Twitch drops repeats." : null;
        }

        object StepBack()
        {
            string undone = Bot.Undo.Step();
            if (undone == "message") Bot.Web.Push("messages", null);
            return new { undone, Bot.Undo.Count };
        }

        // Without minutes the bot stays quiet until the next stream starts.
        object Mute(Request request)
        {
            int? minutes = (int?)request.Data["minutes"];
            if (minutes < 1 || minutes > 1440) throw new InvalidValueException("Use 1 to 1440 minutes.");
            Chat.Mute(minutes == null ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(minutes.Value));
            return Chat.State();
        }

        // Hashing is slow on purpose, so it happens away from the loop.
        object SetPassword(Request request)
        {
            string typed = Text(request, "password");
            if (typed.Length < MinPassword || typed.Length > MaxPassword)
                throw new InvalidValueException($"Use {MinPassword} to {MaxPassword} characters.");
            return Bot.Loop.Later(() =>
            {
                string hash = Password.Hash(typed);
                Task<object> saved = Bot.Loop.Ask<object>(() =>
                {
                    Bot.Settings.Set("panel.passwordHash", hash, false);
                    if (!Options.Panel.PasswordOn) Bot.Settings.Set("panel.passwordOn", true, false);
                    return new { Options.Panel.PasswordOn };
                });
                return saved.GetAwaiter().GetResult();
            });
        }

        object ClearPassword()
        {
            Bot.Settings.Set("panel.passwordOn", false, false);
            Bot.Settings.Set("panel.passwordHash", "", false);
            return new { Options.Panel.PasswordOn };
        }
    }
}
