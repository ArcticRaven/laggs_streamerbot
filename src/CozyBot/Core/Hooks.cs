using System;
using System.Collections.Generic;

namespace CozyBot
{
    // What modules offer each other. The owner replaces the empty default in its Start.
    public sealed class Hooks
    {
        // Commands: queue Twitch's own shoutout for this login.
        public Action<string> QueueShoutout { get; set; } = _ => { };

        // Commands: every text of her own commands, so links in them are allowed.
        public Func<IEnumerable<string>> CustomTexts { get; set; } = () => Array.Empty<string>();

        // Coworking: start a break now, for a redeem.
        public Action StartBreak { get; set; } = () => { };

        // Alerts: show an alert. kind is a property name of AlertOptions in camelCase.
        public Action<string, AlertInfo> ShowAlert { get; set; } = (_, _) => { };

        // Small moments other modules react to, live or not:
        // focusWork focusBreak focusPause focusEnd adStart adEnd startOver
        public event Action<string> Signaled;
        // This viewer's history was deleted. Drop whatever else is kept about them.
        public event Action<string> Forgotten;
        public void Forget(string viewerKey) => Forgotten?.Invoke(viewerKey);

        // A stream type has a new name: old, new.
        public event Action<string, string> TypeRenamed;
        public void RenameType(string from, string to) => TypeRenamed?.Invoke(from, to);

        public void Signal(string name) => Signaled?.Invoke(name);
    }

    public sealed class AlertInfo
    {
        public string User = "";
        public string Text;
        public int Amount;
        public string[] Values = Array.Empty<string>();
    }
}
