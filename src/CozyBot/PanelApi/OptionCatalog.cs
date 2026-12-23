using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // Every option the panel may read or change, by path, with the limits its fields show.
    // Options inside a list are named with a star: "scenes.*.minutes".
    sealed class OptionCatalog
    {
        public sealed class Limit
        {
            public double Min;
            public double Max;
        }

        // Changed only through the password routes. The hash is never sent to the panel at all.
        const string PasswordHash = "panel.passwordHash";
        const string PasswordOn = "panel.passwordOn";

        readonly HashSet<string> paths = new();
        readonly Dictionary<string, Limit> limits = new();
        readonly Dictionary<string, string[]> choices = new();

        public OptionCatalog(Options options)
        {
            AddAll(options, options.GetType(), "");
            paths.Remove(PasswordHash);
        }

        void AddAll(object owner, Type type, string prefix)
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                string path = prefix + CamelCase(property.Name);
                object value = owner == null ? null : property.GetValue(owner);
                if (value is Dictionary<string, CommandOptions> commands)
                {
                    foreach (KeyValuePair<string, CommandOptions> command in commands)
                        AddAll(command.Value, typeof(CommandOptions), path + "." + command.Key + ".");
                }
                else if (IsGroup(property.PropertyType)) AddAll(value, property.PropertyType, path + ".");
                else Add(property, path);
            }
        }

        void Add(PropertyInfo property, string path)
        {
            paths.Add(path);
            Type type = property.PropertyType;
            if (property.GetCustomAttribute<RangeAttribute>() is RangeAttribute range)
                limits[path] = new Limit { Min = range.Min, Max = range.Max };
            if (type == typeof(Roles)) choices[path] = NamesOf(type).Where(n => n != "none").ToArray();
            else if (type.IsEnum) choices[path] = NamesOf(type);
            else if (type.IsGenericType && IsGroup(type.GetGenericArguments()[0]))
                AddAll(null, type.GetGenericArguments()[0], path + ".*.");
        }

        static bool IsGroup(Type type) => type.IsClass && type != typeof(string) && !typeof(IEnumerable).IsAssignableFrom(type);
        static string[] NamesOf(Type type) => Enum.GetNames(type).Select(CamelCase).ToArray();
        static string CamelCase(string name) => name == "YouTube" ? "youTube" : char.ToLowerInvariant(name[0]) + name.Substring(1);

        public void RequireKnown(string path)
        {
            if (path == PasswordOn) throw new InvalidValueException("Use the password lock to change this.");
            if (path.Contains("*") || !paths.Contains(path)) throw new InvalidValueException("There is no option called " + path + ".");
        }

        public void Check(string path, JToken value)
        {
            if (value == null || value.Type == JTokenType.Null) throw new InvalidValueException("This needs a value.");
            CheckOne(path, value);
            if (value is not JArray items) return;
            foreach (JObject item in items.OfType<JObject>())
                foreach (JProperty part in item.Properties()) CheckOne(path + ".*." + part.Name, part.Value);
        }

        void CheckOne(string path, JToken value)
        {
            if (choices.TryGetValue(path, out string[] names))
                foreach (JToken choice in value is JArray several ? several : new JArray(value))
                    if (!names.Contains((string)choice)) throw new InvalidValueException("Pick one of the choices.");
            if (!limits.TryGetValue(path, out Limit limit)) return;
            if (value.Type != JTokenType.Integer && value.Type != JTokenType.Float) throw new InvalidValueException("Use a number.");
            if ((double)value < limit.Min || (double)value > limit.Max)
                throw new InvalidValueException($"Use a number from {limit.Min} to {limit.Max}.");
        }

        public object Describe(JObject current, JObject defaults) => new
        {
            values = WithoutHash(current),
            defaults = WithoutHash(defaults),
            changed = paths.Where(p => !p.Contains("*") && !JToken.DeepEquals(At(current, p), At(defaults, p))),
            limits,
            choices
        };

        static JObject WithoutHash(JObject options)
        {
            var copy = (JObject)options.DeepClone();
            ((JObject)copy["panel"]).Remove("passwordHash");
            return copy;
        }

        static JToken At(JObject options, string path)
        {
            JToken value = options;
            foreach (string part in path.Split('.')) value = value[part];
            return value;
        }
    }
}
