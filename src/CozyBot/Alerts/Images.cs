using System;
using System.IO;
using System.Linq;
using System.Text;

namespace CozyBot
{
    // The pictures and silent clips in assets\images. Everything here touches the disk, so run it off the loop.
    sealed class Images
    {
        const int MaxBytes = 25 * 1024 * 1024;
        const int MaxNameLength = 60;
        static readonly string[] Extensions = { ".png", ".gif", ".webp", ".webm" };

        readonly string folder;

        public Images(string folder) => this.folder = folder;

        public static bool IsVideo(string name) => name.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);

        public object List() => new DirectoryInfo(folder).GetFiles()
            .Where(f => Extensions.Contains(f.Extension.ToLowerInvariant()))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new { f.Name, bytes = f.Length, url = "/images/" + Uri.EscapeDataString(f.Name), video = IsVideo(f.Name) })
            .ToList();

        public string Add(string name, byte[] file)
        {
            if (file.Length > MaxBytes) throw new InvalidValueException("That file is too big. The limit is 25 MB.");
            string extension = ExtensionOf(file);
            string stem = SafeStem(name), free = stem + extension;
            for (int i = 2; File.Exists(Path.Combine(folder, free)); i++) free = stem + "-" + i + extension;
            using var stream = new FileStream(Path.Combine(folder, free), FileMode.CreateNew);
            stream.Write(file, 0, file.Length);
            return free;
        }

        public void Delete(string name)
        {
            string file = Directory.GetFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
            if (file == null) throw new InvalidValueException("That picture is already gone.");
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new InvalidValueException("Windows wouldn’t delete that picture. It may be open in another program or marked read-only.");
            }
        }

        // What the file really is decides its extension, whatever it was called.
        static string ExtensionOf(byte[] file)
        {
            if (Has(file, 0, "\u0089PNG\r\n\u001a\n")) return ".png";
            if (Has(file, 0, "GIF87a") || Has(file, 0, "GIF89a")) return ".gif";
            if (Has(file, 0, "RIFF") && Has(file, 8, "WEBP")) return ".webp";
            if (!WebM.Is(file)) throw new InvalidValueException("Use a PNG, GIF, WebP or WebM file.");
            if (WebM.HasSound(file)) throw new InvalidValueException("That video has a sound track. Alerts are silent, so save it without sound and try again.");
            return ".webm";
        }

        static bool Has(byte[] file, int at, string start)
        {
            if (file.Length < at + start.Length) return false;
            for (int i = 0; i < start.Length; i++) if (file[at + i] != start[i]) return false;
            return true;
        }

        static string SafeStem(string name)
        {
            var stem = new StringBuilder();
            foreach (char c in Path.GetFileNameWithoutExtension(string.Concat((name ?? "").Split(Path.GetInvalidPathChars()))))
            {
                if (stem.Length == MaxNameLength) break;
                if (char.IsLetterOrDigit(c) || c == '_') stem.Append(c);
                else if (stem.Length > 0 && stem[stem.Length - 1] != '-') stem.Append('-');
            }
            string safe = stem.ToString().Trim('-');
            return safe.Length == 0 || IsDeviceName(safe) ? ("picture-" + safe).TrimEnd('-') : safe;
        }

        // Windows treats con.png as the console, not a file.
        static bool IsDeviceName(string name)
        {
            string upper = name.ToUpperInvariant();
            return upper is "CON" or "PRN" or "AUX" or "NUL"
                || upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && char.IsDigit(upper[3]);
        }
    }
}
