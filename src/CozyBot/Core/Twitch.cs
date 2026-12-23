using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface;
using Streamer.bot.Plugin.Interface.Model;

namespace CozyBot
{
    public sealed class Person
    {
        public string Id;
        public string Login;
        public string Name;
        public string Game;
    }

    public sealed class ChannelNow
    {
        public string Id;
        public string Title;
        public string Category;
        public string CategoryId;
        public List<string> Tags;
        public DateTime StartedUtc;
        public int Viewers;
    }

    public sealed class AdSchedule
    {
        public DateTime? NextUtc;
        public int LengthSeconds;
        public int SnoozesLeft;
    }

    // Twitch refused a direct call, usually because the login lacks a permission. Status 0: it didn't answer.
    public sealed class TwitchRefusedException : Exception
    {
        public TwitchRefusedException(int status, string message) : base(message) => Status = status;
        public int Status { get; }
    }

    // Lookups and direct Twitch calls. Everything here except Ready and Broadcaster waits on the
    // network, so call it from Loop.Background.
    public sealed class Twitch
    {
        const string Api = "https://api.twitch.tv/helix/";
        readonly Bot bot;

        public Twitch(Bot bot) => this.bot = bot;

        IInlineInvokeProxy Cph => bot.Cph;

        public Person Broadcaster { get; private set; }
        public Person BotAccount { get; private set; }
        public bool Ready => Broadcaster != null;

        HashSet<string> mods = new();
        public bool IsMod(string userId) => mods.Contains(userId);

        public void Start()
        {
            ReadAccounts();
            bot.Started += ReadMods;
            bot.On(EventType.TwitchBroadcasterAuthenticated, e => { ReadAccounts(); ReadMods(); });
            bot.On(EventType.TwitchBotEventSubConnected, e => { ReadAccounts(); ReadMods(); });
            bot.On(EventType.TwitchModeratorAdded, e => ReadMods());
            bot.On(EventType.TwitchModeratorRemoved, e => ReadMods());
        }

        void ReadMods()
        {
            if (!Ready) return;
            bot.Loop.Background(() => Cph.TwitchGetMods(), found =>
            {
                if (found != null) mods = new HashSet<string>(found.Select(m => m.UserId));
            }, e => bot.Log.Warn("Couldn't read the list of mods: " + e.Message));
        }

        void ReadAccounts()
        {
            Broadcaster = Account(Cph.TwitchGetBroadcaster);
            BotAccount = Account(Cph.TwitchGetBot);
        }

        // Streamer.bot throws this when the account isn't signed in.
        static Person Account(Func<TwitchUserInfo> read)
        {
            try { return ToPerson(read()); }
            catch (NullReferenceException) { return null; }
        }

        static Person ToPerson(BaseUserInfo user) => string.IsNullOrEmpty(user?.UserId)
            ? null
            : new Person { Id = user.UserId, Login = user.UserLogin, Name = user.UserName };

        public bool IsOwnAccount(string userId) => userId == Broadcaster?.Id || userId == BotAccount?.Id;

        // Null when there is no such account.
        public Person FindPerson(string login)
        {
            login = CozyBot.Viewers.CleanLogin(login);
            if (login.Length == 0) return null;
            TwitchUserInfoEx user = Cph.TwitchGetExtendedUserInfoByLogin(login);
            Person person = ToPerson(user);
            if (person != null) person.Game = user.Game;
            return person;
        }

        public ChannelNow CurrentStream()
        {
            JToken now = Call("GET", "streams?user_id=" + Broadcaster.Id)["data"].FirstOrDefault();
            return now == null ? null : new ChannelNow
            {
                Id = (string)now["id"],
                Title = (string)now["title"],
                Category = (string)now["game_name"],
                CategoryId = (string)now["game_id"],
                Tags = now["tags"]?.ToObject<List<string>>() ?? new List<string>(),
                StartedUtc = DateTime.Parse((string)now["started_at"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
                Viewers = (int)now["viewer_count"]
            };
        }

        public ChannelNow ChannelInfo()
        {
            JToken now = Call("GET", "channels?broadcaster_id=" + Broadcaster.Id)["data"].First;
            return new ChannelNow
            {
                Title = (string)now["title"],
                Category = (string)now["game_name"],
                CategoryId = (string)now["game_id"],
                Tags = now["tags"].ToObject<List<string>>()
            };
        }

        public int FollowerTotal() =>
            (int)Call("GET", "channels/followers?first=1&broadcaster_id=" + Broadcaster.Id)["total"];

        // Null when they don't follow. Throws TwitchRefusedException when the login can't look this up.
        public DateTime? FollowedSince(string userId)
        {
            JObject reply = Call("GET", $"channels/followers?broadcaster_id={Broadcaster.Id}&user_id={userId}");
            JToken row = reply["data"].FirstOrDefault();
            if (row != null) return DateTime.Parse((string)row["followed_at"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            return null;
        }

        public AdSchedule Ads()
        {
            JToken row = Call("GET", "channels/ads?broadcaster_id=" + Broadcaster.Id)["data"].FirstOrDefault();
            return row == null ? null : ToSchedule(row);
        }

        public AdSchedule SnoozeAd() =>
            ToSchedule(Call("POST", "channels/ads/schedule/snooze?broadcaster_id=" + Broadcaster.Id)["data"].First);

        static AdSchedule ToSchedule(JToken row) => new()
        {
            NextUtc = ReadTime(row["next_ad_at"]),
            LengthSeconds = (int?)row["duration"] ?? 0,
            SnoozesLeft = (int?)row["snooze_count"] ?? 0
        };

        // Twitch documents this field as text but also sends unix seconds and empty values.
        static DateTime? ReadTime(JToken value)
        {
            string text = (string)value;
            if (string.IsNullOrEmpty(text) || text == "0") return null;
            if (long.TryParse(text, out long seconds)) return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        }

        public JObject Call(string method, string path, object body = null)
        {
            string token = Cph.TwitchOAuthToken;
            if (string.IsNullOrEmpty(token)) throw new TwitchRefusedException(401, "Twitch isn’t signed in.");
            var request = WebRequest.CreateHttp(Api + path);
            request.Method = method;
            request.Timeout = request.ReadWriteTimeout = 10000;
            request.Headers["Authorization"] = "Bearer " + token;
            request.Headers["Client-Id"] = Cph.TwitchClientId;
            try
            {
                if (body != null)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(Json.Write(body));
                    request.ContentType = "application/json";
                    using Stream stream = request.GetRequestStream();
                    stream.Write(bytes, 0, bytes.Length);
                }
                else if (method != "GET") request.ContentLength = 0;

                using WebResponse response = request.GetResponse();
                string text = ReadAll(response);
                if (text.Length == 0) return new JObject();
                using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(text)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
                return JObject.Load(reader);
            }
            catch (WebException e) when (e.Response is HttpWebResponse refused)
            {
                int status = (int)refused.StatusCode;
                using (refused) bot.Log.Warn($"Twitch refused {method} {path}: {status} {ReadAll(refused)}");
                throw new TwitchRefusedException(status, status is 401 or 403
                    ? "Twitch denied that. Sign in to Twitch again in Streamer.bot."
                    : "Twitch denied that.");
            }
            catch (WebException e)
            {
                bot.Log.Warn($"Twitch didn't answer {method} {path}: {e.Message}");
                throw new TwitchRefusedException(0, "Twitch didn’t answer. Check your internet connection.");
            }
        }

        static string ReadAll(WebResponse response)
        {
            using var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }
}
