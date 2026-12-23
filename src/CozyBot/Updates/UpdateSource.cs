using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // What the release page says. The notes here only fill the card; nothing is trusted until the signature is checked.
    public sealed class UpdateRelease
    {
        public string Version { get; set; }
        public List<string> Notes { get; set; } = new();
        public string ZipUrl { get; set; }
        public long ZipSize { get; set; }
        public string ManifestUrl { get; set; }
        public string SignatureUrl { get; set; }
    }

    // defaults\update.json: where releases are and the key they are signed with. GitHub and Gitea answer alike;
    // a Gitea address ends in /api/v1. Everything here waits on the network.
    public sealed class UpdateSource
    {
        const int MaxNotes = 5;
        const int MaxNoteLength = 300;
        const int MaxSmallFile = 1024 * 1024;
        static readonly TimeSpan Stalled = TimeSpan.FromSeconds(30);

        public string Repo { get; set; } = "";
        public string Api { get; set; } = "";
        public string PublicKey { get; set; } = "";

        // An address to its content, or null when there is nothing there.
        internal Func<string, Stream> Open { get; set; }

        public bool IsSetUp => Repo.Length > 0 && PublicKey.Length > 0;

        public static UpdateSource Load(string versionFolder, string version)
        {
            var source = Json.Read<UpdateSource>(File.ReadAllText(Path.Combine(versionFolder, "defaults", "update.json")));
            source.Open = Internet(version);
            return source;
        }

        static Func<string, Stream> Internet(string version)
        {
            // Set here and not on ServicePointManager, which would change every connection Streamer.bot makes.
            var client = new HttpClient(new HttpClientHandler { SslProtocols = SslProtocols.Tls12, UseCookies = false });
            client.Timeout = Stalled;
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "CozyBot/" + version);
            return address =>
            {
                HttpResponseMessage reply = client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                if (reply.StatusCode == HttpStatusCode.NotFound) { reply.Dispose(); return null; }
                reply.EnsureSuccessStatusCode();
                return reply.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
            };
        }

        // Null when there is no complete release.
        public UpdateRelease Latest()
        {
            using Stream stream = Open(Api.TrimEnd('/') + "/repos/" + Repo + "/releases/latest");
            if (stream == null) return null;
            using var text = new MemoryStream();
            Copy(stream, text, MaxSmallFile, null);
            JObject reply = JObject.Parse(Encoding.UTF8.GetString(text.ToArray()));

            string version = ((string)reply["tag_name"] ?? "").TrimStart('v');
            if (UpdateFiles.ParseVersion(version) == null) return null;
            var release = new UpdateRelease
            {
                Version = version,
                Notes = NotesIn((string)reply["body"] ?? ""),
                ZipUrl = Address(reply, UpdateFiles.ZipName(version)),
                ZipSize = (long?)Asset(reply, UpdateFiles.ZipName(version))?["size"] ?? 0,
                ManifestUrl = Address(reply, UpdateFiles.ManifestName),
                SignatureUrl = Address(reply, UpdateFiles.SignatureName)
            };
            return release.ZipUrl == null || release.ManifestUrl == null || release.SignatureUrl == null ? null : release;
        }

        static List<string> NotesIn(string body) => body.Split('\n').Select(l => l.Trim().TrimStart('-', '*', ' '))
            .Where(l => l.Length > 0).Take(MaxNotes).Select(l => l.Length > MaxNoteLength ? l.Substring(0, MaxNoteLength) : l).ToList();

        static JToken Asset(JObject reply, string name) => (reply["assets"] as JArray)?.FirstOrDefault(a => (string)a["name"] == name);

        static string Address(JObject reply, string name)
        {
            string address = (string)Asset(reply, name)?["browser_download_url"];
            return address != null && address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? address : null;
        }

        public void Download(UpdateRelease release, string folder, Action<long> progress)
        {
            Save(release.ManifestUrl, Path.Combine(folder, UpdateFiles.ManifestName), MaxSmallFile, null);
            Save(release.SignatureUrl, Path.Combine(folder, UpdateFiles.SignatureName), MaxSmallFile, null);
            Save(release.ZipUrl, Path.Combine(folder, UpdateFiles.ZipName(release.Version)), UpdateFiles.MaxZip, progress);
        }

        void Save(string address, string file, long limit, Action<long> progress)
        {
            using Stream from = Open(address) ?? throw UpdateRefusedException.Unchecked("nothing at " + address);
            using FileStream to = File.Create(file);
            Copy(from, to, limit, progress);
        }

        static void Copy(Stream from, Stream to, long limit, Action<long> progress)
        {
            var buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                Task<int> read = from.ReadAsync(buffer, 0, buffer.Length);
                if (!read.Wait(Stalled)) throw new TimeoutException("The download stopped halfway.");
                if (read.Result == 0) return;
                total += read.Result;
                if (total > limit) throw UpdateRefusedException.Unchecked("a file is bigger than " + limit + " bytes");
                to.Write(buffer, 0, read.Result);
                progress?.Invoke(total);
            }
        }
    }
}
