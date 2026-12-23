using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CozyBot
{
    public sealed class MessageDefault
    {
        public string Group { get; set; }
        public string Name { get; set; }
        public string[] Placeholders { get; set; } = Array.Empty<string>();
        public string[] Variants { get; set; } = Array.Empty<string>();
    }

    public sealed class MessageText
    {
        public bool On { get; set; } = true;
        public List<string> Variants { get; set; } = new();
        public List<string> YouTube { get; set; } = new();
        // The default she saw when she changed this.
        public List<string> BasedOn { get; set; }
    }

    // All wording. Defaults ship with the version; data\messages.json holds only her changes.
    public sealed class Wording
    {
        readonly string file;
        readonly Undo undo;
        readonly Random random = new();
        readonly Dictionary<string, int> lastUsed = new();
        readonly Dictionary<string, MessageDefault> defaults;
        Dictionary<string, MessageText> changed = new();

        public Wording(string defaultsFolder, string file, Undo undo)
        {
            this.file = file;
            this.undo = undo;
            defaults = Directory.GetFiles(defaultsFolder, "*.json")
                .SelectMany(f => Json.Read<Dictionary<string, MessageDefault>>(File.ReadAllText(f)))
                .ToDictionary(m => m.Key, m => m.Value);
        }

        public string LoadProblem { get; private set; }
        public IReadOnlyDictionary<string, MessageDefault> Defaults => defaults;
        public bool IsChanged(string key) => changed.ContainsKey(key);

        // A new version changed the default under her own wording.
        public bool DefaultUpdated(string key) =>
            changed.TryGetValue(key, out MessageText text) && text.BasedOn != null && !text.BasedOn.SequenceEqual(defaults[key].Variants);

        public void Load()
        {
            string good = file + ".good";
            foreach (string path in new[] { file, good })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    changed = Json.Read<Dictionary<string, MessageText>>(File.ReadAllText(path))
                        ?? throw new Newtonsoft.Json.JsonException("The file is empty.");
                    if (path == file) File.Copy(file, good, true);
                    return;
                }
                catch (Newtonsoft.Json.JsonException e)
                {
                    LoadProblem = "messages.json couldn't be read, so the last good copy is in use. " + e.Message;
                }
            }
            if (LoadProblem == null || !File.Exists(file)) return;
            File.Copy(file, file + ".damaged", true);
            LoadProblem = "messages.json couldn’t be read, so the default messages are in use. The old file is kept as messages.json.damaged.";
        }

        public MessageText Get(string key)
        {
            if (changed.TryGetValue(key, out MessageText text)) return text;
            return defaults.TryGetValue(key, out MessageDefault d)
                ? new MessageText { Variants = d.Variants.ToList() }
                : throw new InvalidValueException("There is no message called " + key);
        }

        public void Set(string key, MessageText text)
        {
            text.Variants = Clean(text.Variants);
            text.YouTube = Clean(text.YouTube);
            MessageText old = changed.TryGetValue(key, out MessageText was) ? was : null;
            if (!defaults.TryGetValue(key, out MessageDefault d)) throw new InvalidValueException("There is no message called " + key);
            text.BasedOn = d.Variants.ToList();
            Store(key, text.On && text.YouTube.Count == 0 && text.Variants.SequenceEqual(d.Variants) ? null : text);
            undo.Push("message", () => Store(key, old));
        }

        public void Reset(string key) => Set(key, new MessageText { Variants = defaults[key].Variants.ToList() });

        void Store(string key, MessageText text)
        {
            if (text == null) changed.Remove(key);
            else changed[key] = text;
            lastUsed.Remove(key);
            Json.WriteFile(file, changed);
            File.Copy(file, file + ".good", true);
        }

        static List<string> Clean(List<string> variants)
        {
            var kept = (variants ?? new List<string>()).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).ToList();
            if (kept.Any(StartsCommand)) throw new InvalidValueException("A message can't start with / or a dot.");
            return kept;
        }

        public static bool StartsCommand(string text) => text.Length > 0 && (text[0] == '/' || text[0] == '.');

        // Null when the message is off, or no variant can be filled in. values: name, value, name, value...
        public string Pick(string key, Platform platform, params string[] values)
        {
            MessageText text = Get(key);
            if (!text.On) return null;
            List<string> variants = platform == Platform.YouTube && text.YouTube.Count > 0 ? text.YouTube : text.Variants;
            return PickFrom(key, variants, values);
        }

        public string PickFrom(string key, IReadOnlyList<string> variants, params string[] values)
        {
            int count = variants.Count;
            if (count == 0) return null;
            int last = lastUsed.TryGetValue(key, out int used) ? used : -1;
            int start = random.Next(count);
            for (int i = 0; i < count; i++)
            {
                int index = (start + i) % count;
                if (index == last && count > 1) continue;
                string line = Fill(variants[index], values);
                if (line == null) continue;
                lastUsed[key] = index;
                return line;
            }
            // Repeating the last one is better than saying nothing.
            return count > 1 && last >= 0 && last < count ? Fill(variants[last], values) : null;
        }

        // One pass over the template, so placeholders typed by a viewer are never filled in.
        // Null when a placeholder has a null value.
        public static string Fill(string template, params string[] values)
        {
            int open = template.IndexOf('{');
            if (open < 0) return template;
            var line = new StringBuilder(template.Length + 32);
            int from = 0;
            while (open >= 0)
            {
                int close = template.IndexOf('}', open + 1);
                if (close < 0) break;
                string name = template.Substring(open + 1, close - open - 1);
                for (int i = 0; i < values.Length; i += 2)
                {
                    if (values[i] != name) continue;
                    if (values[i + 1] == null) return null;
                    line.Append(template, from, open - from).Append(values[i + 1]);
                    from = close + 1;
                    break;
                }
                open = template.IndexOf('{', open + 1);
            }
            return line.Append(template, from, template.Length - from).ToString();
        }
    }
}
