using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // !mod changes real Twitch mods, !editor the bot's own list. Both belong to Laggieo alone.
    public sealed class TeamCommands : Module
    {
        public TeamCommands(Bot bot) : base(bot) { }

        public override void Start()
        {
            Bot.Router.Add("mod", "Laggieo", "Adds or removes a Twitch mod.", Roles.Streamer, 0, 0, Mod).RoleLocked = true;
            Bot.Router.Add("editor", "Laggieo", "Adds, removes or lists Editors.", Roles.Streamer, 0, 0, Editor).RoleLocked = true;
        }

        static bool ReadChange(Call call, out bool add, out string name)
        {
            string[] words = call.Words;
            string verb = words.FirstOrDefault()?.ToLowerInvariant();
            add = verb == "add";
            name = words.Length == 2 ? words[1].TrimStart('@') : "";
            return name.Length > 0 && (add || verb == "remove");
        }

        void Mod(Call call)
        {
            if (!ReadChange(call, out bool add, out string typed)) { call.Reply("commandsModHelp"); return; }
            call.WithPerson(Bot, typed, person => call.Try(Bot,
                () => add ? Bot.Cph.TwitchAddModerator(person.Login) : Bot.Cph.TwitchRemoveModerator(person.Login),
                _ => call.Reply(add ? "commandsModAdded" : "commandsModRemoved", "target", person.Name),
                "commandsModRefused"));
        }

        void Editor(Call call)
        {
            if (call.Input.Equals("list", StringComparison.OrdinalIgnoreCase)) { ListEditors(call); return; }
            if (!ReadChange(call, out bool add, out string typed)) { call.Reply("commandsEditorHelp"); return; }

            // An Editor whose account was renamed or closed can still be taken off.
            KeyValuePair<string, string> known = Bot.People.Editors.FirstOrDefault(p => p.Value.Equals(typed, StringComparison.OrdinalIgnoreCase));
            if (!add && known.Key != null) SetEditor(call, known.Key, known.Value, false);
            else call.WithPerson(Bot, typed, person => SetEditor(call, Viewer.KeyFor(Platform.Twitch, person.Id), person.Name, add));
        }

        void SetEditor(Call call, string key, string name, bool on)
        {
            bool changed = Bot.People.SetEditor(key, name, on);
            call.Reply(on
                ? changed ? "commandsEditorAdded" : "commandsEditorAlready"
                : changed ? "commandsEditorRemoved" : "commandsEditorNot", "target", name);
        }

        void ListEditors(Call call)
        {
            if (Bot.People.Editors.Count == 0) call.Reply("commandsEditorNone");
            else call.Reply("commandsEditorList", "names", string.Join(", ", Bot.People.Editors.Values));
        }
    }
}
