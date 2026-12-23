using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace CozyBot
{
    public static class Json
    {
        static readonly UTF8Encoding Utf8 = new(false);

        // Dictionary keys (command names, categories) keep their spelling; only property names change.
        public static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
            Converters = { new RolesConverter(), new StringEnumConverter(new CamelCaseNamingStrategy()) },
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            DateTimeZoneHandling = DateTimeZoneHandling.Utc,
            CheckAdditionalContent = true
        });

        public static string Write(object value, bool indented = false)
        {
            var text = new StringWriter();
            using (var writer = new JsonTextWriter(text) { Formatting = indented ? Formatting.Indented : Formatting.None })
                Serializer.Serialize(writer, value);
            return text.ToString();
        }

        public static T Read<T>(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text));
            return Serializer.Deserialize<T>(reader);
        }

        public static JObject ReadFile(string path)
        {
            using var reader = new JsonTextReader(new StreamReader(path, Utf8)) { DateParseHandling = DateParseHandling.None };
            JObject read = JObject.Load(reader);
            // Throws when something follows the closing brace.
            while (reader.Read()) { }
            return read;
        }

        // Writes beside the file and swaps it in, so a crash or power cut can't leave half a file.
        public static void WriteFile(string path, object value) => WriteText(path, Write(value, true));

        public static void WriteText(string path, string text)
        {
            string fresh = path + ".new";
            byte[] bytes = Utf8.GetBytes(text);
            using (var stream = new FileStream(fresh, FileMode.Create))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(fresh, path, null);
            else File.Move(fresh, path);
        }

        // Roles travel as ["sub","mod"].
        sealed class RolesConverter : JsonConverter<Roles>
        {
            public override void WriteJson(JsonWriter writer, Roles value, JsonSerializer serializer)
            {
                writer.WriteStartArray();
                foreach (Roles role in Enum.GetValues(typeof(Roles)))
                    if (role != Roles.None && (value & role) != 0) writer.WriteValue(role.ToString().ToLowerInvariant());
                writer.WriteEndArray();
            }

            public override Roles ReadJson(JsonReader reader, Type type, Roles existing, bool hasExisting, JsonSerializer serializer)
            {
                Roles roles = Roles.None;
                foreach (JToken name in JArray.Load(reader))
                    roles |= (Roles)Enum.Parse(typeof(Roles), (string)name, true);
                return roles;
            }
        }
    }
}
