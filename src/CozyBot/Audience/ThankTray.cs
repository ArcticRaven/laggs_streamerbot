using System;
using System.Collections.Generic;

namespace CozyBot
{
    // Everyone who supported this stream, for her to tick off once she has thanked them out loud.
    public sealed class ThankTray
    {
        const int Limit = 500;
        const string StateName = "thankTray";

        readonly Bot bot;
        Content content = new();
        bool saving;

        sealed class Content
        {
            public int StreamId;
            public int LastId;
            public List<Item> Items = new();
        }

        // Kind is the event kind: follow sub resub gift giftbomb cheer raid_in member superchat
        sealed class Item
        {
            public int Id;
            public DateTime Utc;
            public string Kind;
            public string Viewer;
            public string Name;
            public int Amount;
            public string Detail;
            public bool Done;
        }

        public ThankTray(Bot bot) => this.bot = bot;

        public void Load() => content = bot.Store.GetState<Content>(StateName) ?? new Content();

        public void StreamStarted()
        {
            if (content.StreamId == bot.Live.StreamId) return;
            content = new Content { StreamId = bot.Live.StreamId };
            Changed();
        }

        public void Add(string kind, string viewer, string name, int amount, string detail)
        {
            if (!bot.Live.IsLive) return;
            content.Items.Add(new Item
            {
                Id = ++content.LastId, Utc = DateTime.UtcNow, Kind = kind, Viewer = viewer, Name = name, Amount = amount, Detail = detail
            });
            if (content.Items.Count > Limit) content.Items.RemoveAt(0);
            Changed();
        }

        public void Tick(int id, bool done)
        {
            Item item = content.Items.Find(i => i.Id == id) ?? throw new InvalidValueException("That one isn't on the list any more.");
            item.Done = done;
            Changed();
        }

        public void Forget(string viewer)
        {
            if (content.Items.RemoveAll(i => i.Viewer == viewer) > 0) Changed();
        }

        public void Clear()
        {
            content = new Content { StreamId = bot.Live.StreamId };
            Changed();
        }

        public object State() => new { content.Items };

        void Changed()
        {
            bot.Web.Push("thanks", State());
            if (saving) return;
            saving = true;
            bot.Loop.After(TimeSpan.FromSeconds(5), Save);
        }

        public void Save()
        {
            if (!saving) return;
            saving = false;
            bot.Store.SetState(StateName, content);
        }
    }
}
