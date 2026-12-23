using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CozyBot
{
    // manifest.json of a release. tools\release.ps1 writes it.
    public sealed class UpdateManifest
    {
        public string Version { get; set; }
        public List<string> Notes { get; set; } = new();
        public string ZipSha256 { get; set; }
        public long ZipSize { get; set; }
        public Dictionary<string, string> Files { get; set; } = new();
        public int MinLoader { get; set; }
        public int ActionsVersion { get; set; }
        public string MinStreamerBot { get; set; }
        public string TestedStreamerBot { get; set; }
        public int DbSchema { get; set; } = 1;
        public bool DbBreaking { get; set; }
        public bool NeedsRestart { get; set; }
    }

    // The message is for her, the detail for the log.
    public sealed class UpdateRefusedException : Exception
    {
        public UpdateRefusedException(string message, string detail) : base(message) => Detail = detail;
        public string Detail { get; }

        public static UpdateRefusedException Unchecked(string detail) =>
            new("The download couldn’t be checked, so it was thrown away. Nothing changed.", detail);
    }

    public static class UpdateFiles
    {
        public const string ManifestName = "manifest.json";
        public const string SignatureName = "manifest.sig";
        public const long MaxZip = 50 * 1024 * 1024;

        static readonly string[] Programs = { "CozyBot.dll", "CozyBotHelper.exe" };
        static readonly string[] Folders = { "panel", "overlay", "defaults", "actions" };
        // tools\release.ps1 reads this line and packs nothing else.
        static readonly string[] Types = { ".html", ".css", ".js", ".svg", ".png", ".gif", ".webp", ".webm", ".ttf", ".json", ".txt", ".sb" };
        static readonly Regex VersionShape = new(@"^\d{1,5}\.\d{1,5}\.\d{1,5}$");

        public static string ZipName(string version) => "cozybot-" + version + ".zip";

        // Null for anything but 1.2.3.
        public static Version ParseVersion(string text) => text != null && VersionShape.IsMatch(text) ? new Version(text) : null;

        public static bool IsNewer(string version, string than) =>
            ParseVersion(version) is Version a && a > (ParseVersion(than) ?? new Version(0, 0, 0));

        public static UpdateManifest ReadManifest(string folder)
        {
            string file = Path.Combine(folder, ManifestName);
            return File.Exists(file) ? Json.Read<UpdateManifest>(File.ReadAllText(file)) : null;
        }

        public static UpdateManifest ReadSigned(string folder, string publicKey)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(folder, ManifestName));
            byte[] signature = File.ReadAllBytes(Path.Combine(folder, SignatureName));
            using RSA key = RSA.Create();
            key.FromXmlString(publicKey);
            if (!key.VerifyData(bytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw UpdateRefusedException.Unchecked("the signature doesn't match the manifest");
            return Json.Read<UpdateManifest>(Encoding.UTF8.GetString(bytes));
        }

        public static void CheckZip(string zip, UpdateManifest manifest)
        {
            long size = new FileInfo(zip).Length;
            if (size > MaxZip || size != manifest.ZipSize) throw UpdateRefusedException.Unchecked("the zip is " + size + " bytes");
            using (FileStream stream = File.OpenRead(zip))
                if (!SameHash(stream, manifest.ZipSha256)) throw UpdateRefusedException.Unchecked("the zip has the wrong fingerprint");

            using ZipArchive archive = ZipFile.OpenRead(zip);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = entry.FullName;
                if (!seen.Add(name) || !IsExpected(name)) throw UpdateRefusedException.Unchecked("unexpected file in the zip: " + name);
                if (!manifest.Files.TryGetValue(name, out string hash)) throw UpdateRefusedException.Unchecked("not in the manifest: " + name);
                using Stream content = entry.Open();
                if (!SameHash(content, hash)) throw UpdateRefusedException.Unchecked("wrong fingerprint: " + name);
            }
            string missing = manifest.Files.Keys.Concat(Programs).FirstOrDefault(f => !seen.Contains(f));
            if (missing != null) throw UpdateRefusedException.Unchecked("missing from the zip: " + missing);
        }

        static bool IsExpected(string name)
        {
            if (Programs.Contains(name)) return true;
            string[] parts = name.Split('/');
            return parts.Length > 1 && Folders.Contains(parts[0]) && parts.All(IsPlainName)
                && Types.Contains(Path.GetExtension(name).ToLowerInvariant());
        }

        // Rules out "..", drive letters, backslashes and names Windows would quietly change.
        static bool IsPlainName(string part) =>
            part.Length > 0 && !part.EndsWith(".", StringComparison.Ordinal) && !part.EndsWith(" ", StringComparison.Ordinal)
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

        static bool SameHash(Stream content, string expected)
        {
            using SHA256 sha = SHA256.Create();
            string hash = BitConverter.ToString(sha.ComputeHash(content)).Replace("-", "");
            return hash.Equals(expected, StringComparison.OrdinalIgnoreCase);
        }

        // Unpacks beside the zip first, so a version folder is either complete or not there.
        public static void Unpack(string staged, UpdateManifest manifest, string target)
        {
            if (Directory.Exists(target))
            {
                if (HasSameFiles(target, manifest)) return;
                throw new UpdateRefusedException(
                    $"The copy of version {manifest.Version} already on this PC is damaged or changed, so nothing was installed. "
                    + $"Delete the {manifest.Version} folder in bot\\versions, then try again.", target + " differs from the download");
            }
            string fresh = Path.Combine(staged, "files");
            ZipFile.ExtractToDirectory(Path.Combine(staged, ZipName(manifest.Version)), fresh);
            File.Copy(Path.Combine(staged, ManifestName), Path.Combine(fresh, ManifestName));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            Directory.Move(fresh, target);
        }

        static bool HasSameFiles(string folder, UpdateManifest manifest)
        {
            foreach (KeyValuePair<string, string> file in manifest.Files)
            {
                string path = Path.Combine(folder, file.Key.Replace('/', '\\'));
                if (!File.Exists(path)) return false;
                using FileStream content = File.OpenRead(path);
                if (!SameHash(content, file.Value)) return false;
            }
            return true;
        }
    }
}
