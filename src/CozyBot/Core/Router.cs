using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    public sealed class Command
    {
        public string Name;
        public string Help;
        public string Group;
        public CommandOptions Defaults;
        public Action<Call> Run;
        public bool LiveOnly;
        public bool YouTube;
        public bool Whisper;
        // !mod and !editor: the role can't be changed.
        public bool RoleLocked;
        // Replaces the role check when permission is given person by person.
        public Func<ChatMessage, bool> Only;
    }

    public sealed class Call
    {
        public ChatMessage Message;
        public string Name;
        public string Input;
        public bool Whispered;
        Bot bot;

        internal Call(Bot bot) => this.bot = bot;

        public string[] Words => Input.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        public void Reply(string key, params string[] values)
        {
            if (!Whispered) bot.Chat.Reply(Message, key, values);
            else if (bot.Wording.Pick(key, Platform.Twitch, values) is string text) Whisper(text);
        }

        public void Whisper(string text)
        {
            string login = Message.Login;
            bot.Loop.Background(() => bot.Cph.SendWhisper(login, text, true), sent =>
            {
                if (!sent) bot.Log.Warn("Twitch didn't accept a whisper");
            });
        }
    }

    // Finds the command in a message, then checks switch, role and cooldown. Refusals are silent.
    public sealed class Router
    {
        readonly Bot bot;
        readonly Dictionary<string, Command> commands = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, DateTime> ready = new();
        Dictionary<string, Command> names = new(StringComparer.OrdinalIgnoreCase);

        public Router(Bot bot) => this.bot = bot;

        public IReadOnlyCollection<Command> All => commands.Values;

        // Her own text commands: gets the lower-case name, returns true when it answered or refused.
        public Func<Call, bool> Custom { get; set; }

        public Command Add(string name, string group, string help, Roles roles, int cooldown, int userCooldown, Action<Call> run, params string[] aliases)
        {
            var command = new Command
            {
                Name = name,
                Group = group,
                Help = help,
                Run = run,
                Defaults = new CommandOptions { Roles = roles, Cooldown = cooldown, UserCooldown = userCooldown, Aliases = aliases.ToList() }
            };
            commands.Add(name, command);
            bot.Options.Commands[name] = new CommandOptions
            {
                Roles = roles, Cooldown = cooldown, UserCooldown = userCooldown, Aliases = aliases.ToList()
            };
            return command;
        }

        public void Start()
        {
            bot.Settings.Watch("commands", IndexNames);
            IndexNames();
            bot.Loop.Every(TimeSpan.FromMinutes(10), () =>
            {
                DateTime now = DateTime.UtcNow;
                foreach (string old in ready.Where(r => r.Value < now).Select(r => r.Key).ToList()) ready.Remove(old);
            });
        }

        void IndexNames()
        {
            var fresh = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
            foreach (Command command in commands.Values)
            {
                fresh[command.Name] = command;
                foreach (string alias in bot.Options.Commands[command.Name].Aliases)
                    if (!commands.ContainsKey(alias)) fresh[alias] = command;
            }
            names = fresh;
        }

        public bool IsTaken(string name) => names.ContainsKey(name);

        public bool MayUse(Command command, ChatMessage message) =>
            command.Only?.Invoke(message) ?? Allows(command.RoleLocked ? command.Defaults.Roles : bot.Options.Commands[command.Name].Roles, message.Roles);

        public static bool Allows(Roles needed, Roles has) => (has & (needed | Roles.Streamer)) != 0;

        public void Handle(ChatMessage message, bool whispered = false)
        {
            string text = message.Text;
            if (text.Length < 2 || text[0] != '!') return;
            int space = text.IndexOf(' ');
            var call = new Call(bot)
            {
                Message = message,
                Name = (space < 0 ? text.Substring(1) : text.Substring(1, space - 1)).ToLowerInvariant(),
                Input = space < 0 ? "" : text.Substring(space + 1).Trim(),
                Whispered = whispered
            };

            if (!names.TryGetValue(call.Name, out Command command))
            {
                if (!whispered) Custom?.Invoke(call);
                return;
            }
            if (whispered && !command.Whisper) return;
            if (message.Platform == Platform.YouTube && !command.YouTube) return;
            if (command.LiveOnly && !bot.Live.IsLive) return;

            CommandOptions options = bot.Options.Commands[command.Name];
            if (!options.On || !MayUse(command, message)) return;
            if (!TakeCooldown(command.Name, options.Cooldown, options.UserCooldown, message)) return;
            command.Run(call);
        }

        // False while on cooldown. Laggieo, Mods and Editors never wait.
        public bool TakeCooldown(string name, int seconds, int userSeconds, ChatMessage message)
        {
            if (message.Is(Roles.Streamer | Roles.Mod | Roles.Editor)) return true;
            DateTime now = DateTime.UtcNow;
            string mine = name + "/" + message.ViewerKey;
            if (ready.TryGetValue(name, out DateTime all) && all > now) return false;
            if (ready.TryGetValue(mine, out DateTime one) && one > now) return false;
            if (seconds > 0) ready[name] = now.AddSeconds(seconds);
            if (userSeconds > 0) ready[mine] = now.AddSeconds(userSeconds);
            return true;
        }
    }
}
