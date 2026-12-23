using System;
using System.Collections.Generic;

namespace CozyBot
{
    public sealed class Hooks
    {
        public Action<string> QueueShoutout { get; set; } = _ => { };

        public Func<IEnumerable<string>> CustomTexts { get; set; } = () => Array.Empty<string>();

        public Action StartBreak { get; set; } = () => { };

        // Alerts: show an alert. kind is a property name of AlertOptions in camelCase.
        public Action<string, AlertInfo> ShowAlert { get; set; } = (_, _) => { };

        // focusWork focusBreak focusPause focusEnd adStart adEnd startOver
        public event Action<string> Signaled;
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
