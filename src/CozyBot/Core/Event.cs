using System;
using System.Collections.Generic;
using System.Globalization;

namespace CozyBot
{
    // One Streamer.bot event and its arguments.
    public sealed class Event
    {
        readonly Dictionary<string, object> args;

        public Event(int type, Dictionary<string, object> args)
        {
            Type = type;
            this.args = args;
        }

        public int Type { get; }
        public DateTime Utc { get; } = DateTime.UtcNow;
        public IReadOnlyDictionary<string, object> Args => args;
        public bool IsTest => Flag("isTest");

        // Cheers have no anonymous flag, only Twitch’s stand-in account.
        public bool IsAnonymous => Flag("anonymous") || Text("userName").StartsWith("ananonymous", StringComparison.OrdinalIgnoreCase);

        public bool Has(string name) => args.TryGetValue(name, out object v) && v != null;
        public object Raw(string name) => args.TryGetValue(name, out object v) ? v : null;

        public string Text(string name, string fallback = "")
        {
            object v = Raw(name);
            return v == null ? fallback : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public int Number(string name, int fallback = 0)
        {
            object v = Raw(name);
            if (v is int i) return i;
            return v != null && double.TryParse(Text(name), NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? (int)d : fallback;
        }

        public bool Flag(string name)
        {
            object v = Raw(name);
            return v is bool b ? b : v != null && bool.TryParse(v.ToString(), out bool parsed) && parsed;
        }

        // Streamer.bot sends some times as DateTime and some as text.
        public DateTime? Time(string name)
        {
            object v = Raw(name);
            if (v is DateTime d) return d.ToUniversalTime();
            if (v is DateTimeOffset o) return o.UtcDateTime;
            return v != null && DateTime.TryParse(v.ToString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed) ? parsed : null;
        }
    }
}
