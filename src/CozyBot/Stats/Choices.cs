using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // What she picked for a view, from the address or from a posted body. Read on the loop.
    sealed class Choices
    {
        readonly Request request;
        readonly JObject data;

        public Choices(Request request, Options options)
        {
            this.request = request;
            data = request.Data;
            Days = options.Stats.Days;
            RaidAdjusted = options.Stats.RaidAdjusted;
            Clock24 = options.Panel.Clock24;
        }

        public int Days { get; }
        public bool RaidAdjusted { get; }
        public bool Clock24 { get; }

        public string Text(string name)
        {
            string text = request.Query[name] ?? (string)data[name];
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        public int? Number(string name)
        {
            if (Text(name) is not string text) return null;
            return int.TryParse(text, out int number) ? number : throw new InvalidValueException("Use a whole number.");
        }

        public int Id() => Number("id") ?? throw new InvalidValueException("Pick one first.");
    }
}
