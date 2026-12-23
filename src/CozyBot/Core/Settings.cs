using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    public sealed class InvalidValueException : Exception
    {
        public InvalidValueException(string message) : base(message) { }
    }

    // Reads and changes Options by path and keeps settings.json to what differs from the defaults.
    public sealed class Settings
    {
        readonly string file;
        readonly Undo undo;
        readonly Dictionary<string, List<Action>> watchers = new(StringComparer.OrdinalIgnoreCase);
        JObject changes = new();
        JObject defaults;

        public Settings(string file, Undo undo)
        {
            this.file = file;
            this.undo = undo;
        }

        public Options Options { get; } = new();
        public string LoadProblem { get; private set; }

        // Call after every command has registered its defaults.
        public void Load()
        {
            defaults = JObject.FromObject(Options, Json.Serializer);
            string good = file + ".good";
            JObject usable = null;
            foreach (string path in new[] { file, good })
            {
                if (!File.Exists(path)) continue;
                JObject read = null;
                try
                {
                    read = Json.ReadFile(path);
                    ApplyAll(read);
                    changes = read;
                    if (path == file) File.Copy(file, good, true);
                    return;
                }
                catch (Exception e) when (e is Newtonsoft.Json.JsonException || e is InvalidValueException || e is ArgumentException)
                {
                    LoadProblem = "settings.json couldn't be read, so the last good copy is in use. " + e.Message;
                    ApplyAll(defaults);
                    usable ??= read;
                }
            }
            if (usable != null)
            {
                changes = usable;
                ApplyAll(usable, true);
                LoadProblem = "Some values in settings.json don’t fit this version, so those options use their defaults. Everything else is as you left it.";
            }
            else if (LoadProblem != null)
            {
                File.Copy(File.Exists(file) ? file : good, Path.Combine(Path.GetDirectoryName(file), "settings-damaged.json"), true);
                LoadProblem = "settings.json couldn’t be read, so the default settings are in use. The old file is kept as settings-damaged.json.";
            }
        }

        public JObject Defaults => defaults;
        public JObject Current() => JObject.FromObject(Options, Json.Serializer);

        public void Watch(string prefix, Action changed)
        {
            if (!watchers.TryGetValue(prefix, out List<Action> list)) watchers[prefix] = list = new List<Action>();
            list.Add(changed);
        }

        public void Set(string path, JToken value, bool undoable = true)
        {
            JToken old = Get(path).DeepClone();
            Apply(path, value);
            Remember(path);
            if (undoable) undo.Push("settings", () => { Apply(path, old); Remember(path); });
        }

        JToken DefaultFor(string path)
        {
            JToken value = defaults;
            foreach (string part in path.Split('.')) value = (value as JObject)?[part];
            return value ?? throw new InvalidValueException("There is no default for " + path);
        }

        public JToken Get(string path)
        {
            Resolve(path, out object owner, out PropertyInfo property, out IDictionary map, out string key);
            object value = map != null ? map[key] : property.GetValue(owner);
            return value == null ? JValue.CreateNull() : JToken.FromObject(value, Json.Serializer);
        }

        void ApplyAll(JObject source, bool skipBad = false)
        {
            foreach (JProperty leaf in Leaves(source, ""))
            {
                if (!Exists(leaf.Name)) continue;
                try { Apply(leaf.Name, leaf.Value, false); }
                catch (InvalidValueException) when (skipBad) { }
            }
        }

        // Settings from a newer version stay in the file but are ignored here.
        bool Exists(string path)
        {
            try { Resolve(path, out _, out _, out _, out _); return true; }
            catch (InvalidValueException) { return false; }
        }

        IEnumerable<JProperty> Leaves(JObject node, string prefix)
        {
            foreach (JProperty p in node.Properties())
            {
                string path = prefix + p.Name;
                if (p.Value is JObject child && !IsMap(path))
                {
                    foreach (JProperty leaf in Leaves(child, path + ".")) yield return leaf;
                }
                else yield return new JProperty(path, p.Value);
            }
        }

        static bool IsMap(string path) => path.Equals("general.typeByCategory", StringComparison.OrdinalIgnoreCase);

        void Apply(string path, JToken value, bool notify = true)
        {
            Resolve(path, out object owner, out PropertyInfo property, out IDictionary map, out string key);
            Type type = property?.PropertyType ?? map.GetType().GetGenericArguments()[1];
            object parsed;
            try { parsed = value.ToObject(type, Json.Serializer); }
            catch (Exception e) when (e is Newtonsoft.Json.JsonException || e is ArgumentException || e is FormatException || e is OverflowException)
            {
                throw new InvalidValueException("That value doesn't fit here.");
            }
            if (parsed == null && type != typeof(string)) throw new InvalidValueException("This needs a value.");

            RangeAttribute range = property?.GetCustomAttribute<RangeAttribute>();
            if (range != null)
            {
                double number = Convert.ToDouble(parsed);
                if (number < range.Min || number > range.Max)
                    throw new InvalidValueException($"Use a number from {range.Min} to {range.Max}.");
            }

            if (map != null) map[key] = parsed;
            else property.SetValue(owner, parsed);
            if (notify) Notify(path);
        }

        void Notify(string path)
        {
            foreach (KeyValuePair<string, List<Action>> watcher in watchers)
                if (path.StartsWith(watcher.Key, StringComparison.OrdinalIgnoreCase))
                    foreach (Action changed in watcher.Value) changed();
        }

        void Resolve(string path, out object owner, out PropertyInfo property, out IDictionary map, out string key)
        {
            owner = Options;
            property = null;
            map = null;
            key = null;
            string[] parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                bool last = i == parts.Length - 1;
                if (owner is IDictionary dictionary)
                {
                    if (!dictionary.Contains(parts[i])) throw new InvalidValueException("Unknown option " + path);
                    if (last) { map = dictionary; key = parts[i]; return; }
                    owner = dictionary[parts[i]];
                    continue;
                }
                property = owner.GetType().GetProperty(parts[i], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                    ?? throw new InvalidValueException("Unknown option " + path);
                if (last) return;
                owner = property.GetValue(owner);
                property = null;
            }
        }

        void Remember(string path)
        {
            JToken value = Get(path);
            string[] parts = path.Split('.');
            JObject node = changes;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (node[parts[i]] is not JObject next) node[parts[i]] = next = new JObject();
                node = next;
            }
            string name = parts[parts.Length - 1];
            if (JToken.DeepEquals(value, DefaultFor(path))) node.Remove(name);
            else node[name] = value;
            Json.WriteFile(file, changes);
            File.Copy(file, file + ".good", true);
        }
    }
}
