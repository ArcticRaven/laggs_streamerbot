using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface.Model;

namespace CozyBot
{
    // Who counts as what: Editors, people trusted to end the stream, accounts to ignore.
    public sealed class People
    {
        static readonly string[] KnownBots =
        {
            "nightbot", "streamelements", "streamlabs", "moobot", "fossabot", "wizebot", "sery_bot", "soundalerts",
            "commanderroot", "kofistreambot", "botrixoficial", "own3d", "tangiabot", "pokemoncommunitygame", "blerp"
        };

        readonly Bot bot;
        Dictionary<string, string> editors;
        Dictionary<string, string> enders;
        HashSet<string> ignored;
        string youTubeBot;

        public People(Bot bot) => this.bot = bot;

        public void Start()
        {
            editors = Load("editors");
            enders = Load("enders");
            ignored = new HashSet<string>(bot.Store.GetState<List<string>>("ignored") ?? KnownBots.ToList());
            ReadYouTubeBot();
            bot.On(EventType.YouTubeBroadcastStarted, e => ReadYouTubeBot());
        }

        // Null when she uses her own channel for it.
        void ReadYouTubeBot()
        {
            try
            {
                string id = bot.Cph.YouTubeGetBot()?.UserId;
                youTubeBot = id == YouTubeOwner()?.UserId ? null : id;
            }
            // Streamer.bot throws this when an account isn't signed in.
            catch (NullReferenceException) { youTubeBot = null; }
        }

        // Null when YouTube isn't signed in.
        public YouTubeUserInfo YouTubeOwner()
        {
            try { return bot.Cph.YouTubeGetBroadcaster(); }
            catch (NullReferenceException) { return null; }
        }

        Dictionary<string, string> Load(string name) => bot.Store.GetState<Dictionary<string, string>>(name) ?? new();

        // Viewer key to name.
        public IReadOnlyDictionary<string, string> Editors => editors;
        public IReadOnlyDictionary<string, string> Enders => enders;
        public IReadOnlyCollection<string> Ignored => ignored;

        public bool SetEditor(string key, string name, bool on) => Change("editors", editors, key, name, on);
        public bool SetEnder(string key, string name, bool on) => Change("enders", enders, key, name, on);
        public bool MayEndStream(ChatMessage message) => message.Is(Roles.Streamer) || enders.ContainsKey(message.ViewerKey);

        bool Change(string list, Dictionary<string, string> people, string key, string name, bool on)
        {
            if (on == people.ContainsKey(key)) return false;
            if (on) people[key] = name; else people.Remove(key);
            bot.Store.SetState(list, people);
            bot.Web.Push("people", null);
            return true;
        }

        public bool SetIgnored(string login, bool on)
        {
            login = Viewers.CleanLogin(login);
            if (!(on ? ignored.Add(login) : ignored.Remove(login))) return false;
            bot.Store.SetState("ignored", ignored.ToList());
            return true;
        }

        public bool IsIgnored(Platform platform, string userId, string login) =>
            ignored.Contains(Viewers.CleanLogin(login)) || (platform == Platform.Twitch
                ? userId == bot.Twitch.BotAccount?.Id && userId != bot.Twitch.Broadcaster?.Id
                : userId == youTubeBot);

        public bool IsRegular(Viewer viewer) => viewer != null && viewer.Streams >= bot.Options.General.RegularStreams;

        // Streamer.bot sends role 1 to 4: viewer, VIP, mod, broadcaster.
        public Roles RolesFor(Platform platform, string userId, int role, bool sub, bool vip, bool mod)
        {
            string key = Viewer.KeyFor(platform, userId);
            Roles roles = Roles.Everyone;
            if (sub) roles |= Roles.Sub;
            if (vip || role == 2) roles |= Roles.Vip;
            if (mod || role == 3) roles |= Roles.Mod;
            if (role == 4 || platform == Platform.Twitch && userId == bot.Twitch.Broadcaster?.Id) roles |= Roles.Streamer;
            if (editors.ContainsKey(key)) roles |= Roles.Editor;
            if (IsRegular(bot.Viewers.Find(key))) roles |= Roles.Regular;
            return roles;
        }
    }
}
