using System;
using System.Collections.Generic;

namespace CozyBot
{
    [Flags]
    public enum Roles
    {
        None = 0,
        Everyone = 1,
        Sub = 2,
        Vip = 4,
        Regular = 8,
        Mod = 16,
        Editor = 32,
        Streamer = 64
    }

    public enum Platform { Twitch, YouTube }

    public sealed class ChatMessage
    {
        public Platform Platform;
        public string Id;
        public string UserId;
        public string Login;
        public string Name;
        public string Text;
        public Roles Roles;
        public bool IsFirstEver;
        public IReadOnlyList<string> Emotes = Array.Empty<string>();
        public Event Source;

        public string ViewerKey => Viewer.KeyFor(Platform, UserId);
        public bool Is(Roles role) => (Roles & role) != 0;
    }
}
