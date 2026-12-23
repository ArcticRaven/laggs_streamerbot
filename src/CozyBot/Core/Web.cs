using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    public sealed class Request
    {
        public NameValueCollection Query;
        public byte[] Body;
        public JObject Data => Body.Length == 0 ? new JObject() : JObject.Parse(Encoding.UTF8.GetString(Body));
    }

    // Saved in data\exports, because a dock in OBS may not download. The panel is told where.
    public sealed class FileReply
    {
        public string Name;
        public byte[] Bytes;
    }

    // Serves the panel and the overlay on 127.0.0.1 only. Every /api call needs the panel key.
    public sealed class Web
    {
        const int FirstPort = 7676;
        const int PortsTried = 6;
        const int MaxBody = 40 * 1024 * 1024;

        readonly Bot bot;
        readonly Dictionary<string, Func<Request, object>> routes = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<Listener, byte> listeners = new();
        readonly ConcurrentDictionary<string, byte> sessions = new();
        HttpListener server;
        string panelKey;
        string overlayKey;

        sealed class Listener
        {
            public bool Overlay;
            public readonly BlockingCollection<string> Lines = new(200);
        }

        public Web(Bot bot) => this.bot = bot;

        public int Port { get; private set; }
        public string PanelAddress => $"http://127.0.0.1:{Port}/#{panelKey}";
        public string OverlayAddress => new Uri(OverlayPage).AbsoluteUri;
        string OverlayPage => Path.Combine(bot.Root, "bot", "overlay.html");
        public bool OverlayOpen
        {
            get
            {
                foreach (Listener l in listeners.Keys) if (l.Overlay) return true;
                return false;
            }
        }

        // Handlers run on the loop thread. Return a Task<object> (Loop.Later) for slow work.
        // Throw InvalidValueException to refuse a value; its message is shown to her.
        public void Get(string path, Func<Request, object> handle) => routes.Add("GET " + path, handle);
        public void Post(string path, Func<Request, object> handle) => routes.Add("POST " + path, handle);

        public void Start()
        {
            panelKey = Key("panel.key");
            overlayKey = Key("overlay.key");
            for (int i = 0; ; i++)
            {
                Port = FirstPort + i;
                server = new HttpListener();
                server.Prefixes.Add($"http://127.0.0.1:{Port}/");
                server.Prefixes.Add($"http://localhost:{Port}/");
                try { server.Start(); break; }
                catch (HttpListenerException) when (i < PortsTried - 1) { server.Close(); }
            }
            WritePage(Path.Combine("panel", "dock.html"), Path.Combine(bot.Root, "bot", "panel.html"), panelKey);
            WritePage(Path.Combine("overlay", "source.html"), OverlayPage, overlayKey);
            Task.Run(Accept);
        }

        string Key(string name)
        {
            string file = Path.Combine(bot.DataFolder, name);
            if (File.Exists(file)) return File.ReadAllText(file).Trim();
            string key = RandomKey();
            File.WriteAllText(file, key);
            return key;
        }

        static string RandomKey()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        // OBS opens these from disk, so they work before the bot runs and find it on any port.
        void WritePage(string source, string target, string key)
        {
            string page = File.ReadAllText(Path.Combine(bot.VersionFolder, source));
            Json.WriteText(target, page.Replace("__PORT__", Port.ToString()).Replace("__KEY__", key));
        }

        async Task Accept()
        {
            while (server.IsListening)
            {
                HttpListenerContext context;
                try { context = await server.GetContextAsync().ConfigureAwait(false); }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException) { return; }
                _ = Task.Run(() => Answer(context));
            }
        }

        async Task Answer(HttpListenerContext context)
        {
            HttpListenerResponse response = context.Response;
            try
            {
                HttpListenerRequest request = context.Request;
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["X-Content-Type-Options"] = "nosniff";

                string host = request.Headers["Host"];
                string path = request.Url.AbsolutePath;
                // OBS adds its custom CSS to the overlay as an inline style.
                string styles = path.StartsWith("/overlay") ? " 'unsafe-inline'" : "";
                response.Headers["Content-Security-Policy"] = $"default-src 'self'; style-src 'self'{styles}; img-src 'self' blob: data:; media-src 'self' blob:; frame-ancestors 'none'";
                // The dock page is a local file, so its ping counts as coming from another site.
                if (path != "/ping") response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
                if (host != "127.0.0.1:" + Port && host != "localhost:" + Port) response.StatusCode = 403;
                else if (path == "/ping") response.StatusCode = 204;
                else if (path == "/overlay/events")
                {
                    if (Matches(request, overlayKey)) { await Stream(response, true).ConfigureAwait(false); return; }
                    response.StatusCode = 401;
                }
                else if (path.StartsWith("/api/", StringComparison.Ordinal)) await Api(request, response, path.Substring(5)).ConfigureAwait(false);
                else ServeFile(response, path);
            }
            catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException || e is IOException)
            {
                // The browser went away.
            }
            catch (Exception e)
            {
                bot.Log.Error("Panel request failed: " + context.Request.Url.AbsolutePath, e);
                response.StatusCode = 500;
            }
            finally
            {
                try { response.Close(); }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException || e is InvalidOperationException) { }
            }
        }

        static bool Matches(HttpListenerRequest request, string key)
        {
            string sent = request.Headers["Authorization"] ?? "";
            string wanted = "Bearer " + key;
            int difference = sent.Length ^ wanted.Length;
            for (int i = 0; i < sent.Length && i < wanted.Length; i++) difference |= sent[i] ^ wanted[i];
            return difference == 0;
        }

        async Task Api(HttpListenerRequest request, HttpListenerResponse response, string path)
        {
            if (!Matches(request, panelKey)) { response.StatusCode = 401; return; }
            if (path == "unlock") { await Unlock(request, response).ConfigureAwait(false); return; }
            // The restart helper has the key but no password, and saving gives nothing away.
            if (path != "save" && bot.Options.Panel.PasswordOn && !sessions.ContainsKey(request.Headers["X-Session"] ?? ""))
            {
                response.StatusCode = 423;
                return;
            }
            if (path == "events") { await Stream(response, false).ConfigureAwait(false); return; }
            if (!routes.TryGetValue(request.HttpMethod + " " + path, out Func<Request, object> handle)) { response.StatusCode = 404; return; }

            object result;
            try
            {
                var call = new Request { Query = request.QueryString, Body = await ReadBody(request).ConfigureAwait(false) };
                // JSON is written on the loop thread, so a handler may return live data.
                result = await bot.Loop.Ask<object>(() => handle(call) switch
                {
                    Task<object> slow => slow,
                    FileReply file => file,
                    object data => Json.Write(data),
                    null => "null"
                }).ConfigureAwait(false);
                if (result is Task<object> later)
                {
                    result = await later.ConfigureAwait(false);
                    if (result is not FileReply) result = Json.Write(result);
                }
                if (result is FileReply made) result = Json.Write(Save(made));
            }
            catch (Exception e) when (e is InvalidValueException || e is TwitchRefusedException || e is Newtonsoft.Json.JsonException)
            {
                response.StatusCode = 400;
                result = Json.Write(new { error = e.Message });
            }
            catch (IOException e)
            {
                bot.Log.Error("Panel request failed: " + path, e);
                response.StatusCode = 500;
                return;
            }

            Write(response, "application/json; charset=utf-8", Encoding.UTF8.GetBytes((string)result));
        }

        object Save(FileReply file)
        {
            string folder = Path.Combine(bot.DataFolder, "exports");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, file.Name), file.Bytes);
            return new { folder, files = new[] { file.Name } };
        }

        async Task Unlock(HttpListenerRequest request, HttpListenerResponse response)
        {
            await Task.Delay(300).ConfigureAwait(false);
            string typed = (string)JObject.Parse(Encoding.UTF8.GetString(await ReadBody(request).ConfigureAwait(false)))["password"];
            if (!Password.Check(typed, bot.Options.Panel.PasswordHash)) { response.StatusCode = 401; return; }
            string session = RandomKey();
            sessions[session] = 0;
            Write(response, "application/json", Encoding.UTF8.GetBytes(Json.Write(new { session })));
        }

        static async Task<byte[]> ReadBody(HttpListenerRequest request)
        {
            if (!request.HasEntityBody) return Array.Empty<byte>();
            if (request.ContentLength64 > MaxBody) throw new InvalidValueException("That file is too big.");
            using var body = new MemoryStream();
            var buffer = new byte[16384];
            int read;
            while ((read = await request.InputStream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
            {
                body.Write(buffer, 0, read);
                if (body.Length > MaxBody) throw new InvalidValueException("That file is too big.");
            }
            return body.ToArray();
        }

        static void Write(HttpListenerResponse response, string type, byte[] bytes)
        {
            response.ContentType = type;
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
        }

        void ServeFile(HttpListenerResponse response, string path)
        {
            string root, rest;
            if (path.StartsWith("/overlay/", StringComparison.Ordinal)) { root = Path.Combine(bot.VersionFolder, "overlay"); rest = path.Substring(9); }
            else if (path.StartsWith("/images/", StringComparison.Ordinal)) { root = bot.ImagesFolder; rest = path.Substring(8); }
            else { root = Path.Combine(bot.VersionFolder, "panel"); rest = path.Substring(1); }

            if (rest.Length == 0) rest = "index.html";
            string file = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(rest)));
            string type = TypeOf(file);
            if (type == null || !file.StartsWith(Path.GetFullPath(root) + "\\", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            {
                response.StatusCode = 404;
                return;
            }
            Write(response, type, File.ReadAllBytes(file));
        }

        static string TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".webm" => "video/webm",
            ".ttf" => "font/ttf",
            _ => null
        };

        // Tells every open panel that something changed: event name plus its new state.
        public void Push(string name, object data) => PushTo(false, name, data);
        public void PushOverlay(string name, object data) => PushTo(true, name, data);

        void PushTo(bool overlay, string name, object data)
        {
            string line = null;
            foreach (Listener listener in listeners.Keys)
            {
                if (listener.Overlay != overlay) continue;
                line ??= Json.Write(new { name, data });
                // The page may have just gone away.
                try { listener.Lines.TryAdd(line); }
                catch (InvalidOperationException) { }
            }
        }

        // One JSON object per line, with an empty line every 15 seconds so a dead page is noticed.
        async Task Stream(HttpListenerResponse response, bool overlay)
        {
            var listener = new Listener { Overlay = overlay };
            response.ContentType = "application/x-ndjson; charset=utf-8";
            response.SendChunked = true;
            listeners[listener] = 0;
            if (overlay) bot.Loop.Post(() => Push("overlay", new { open = true }));
            try
            {
                await Task.Factory.StartNew(() =>
                {
                    WriteLine(response, "{\"name\":\"hello\"}");
                    while (!listener.Lines.IsCompleted)
                        WriteLine(response, listener.Lines.TryTake(out string line, 15000) ? line : "");
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            }
            finally
            {
                listeners.TryRemove(listener, out _);
                if (overlay) bot.Loop.Post(() => Push("overlay", new { open = OverlayOpen }));
            }
        }

        static void WriteLine(HttpListenerResponse response, string line)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.OutputStream.Flush();
        }

        public void Stop()
        {
            Push("restarting", null);
            foreach (Listener listener in listeners.Keys)
            {
                listeners.TryRemove(listener, out _);
                listener.Lines.CompleteAdding();
            }
            Thread.Sleep(150);
            server?.Close();
        }
    }
}
