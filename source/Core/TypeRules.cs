using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FileOrganizer.Core
{
    /// <summary>Which sub-folder each file type goes into. Editable, and saved as a plain text file ("jpg = Images").</summary>
    public sealed class TypeRules
    {
        public const string OtherFolder = "Other";
        public const int MaxFolderName = 60;

        /// <summary>Extension (lower case, no dot) to folder name.</summary>
        public readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[][] DefaultGroups =
        {
            new[] { "Images", "jpg jpeg jpe png gif bmp webp heic heif tif tiff svg ico raw cr2 nef arw dng psd" },
            new[] { "Videos", "mp4 mkv avi mov wmv flv webm m4v mpg mpeg 3gp" },
            new[] { "Music", "mp3 wav flac aac ogg m4a wma opus mid midi" },
            new[] { "Documents", "doc docx txt rtf odt md log epub" },
            new[] { "Spreadsheets", "xls xlsx xlsm csv ods tsv" },
            new[] { "Presentations", "ppt pptx pps ppsx odp key" },
            new[] { "PDFs", "pdf" },
            new[] { "Archives", "zip rar 7z tar gz tgz bz2 xz iso cab" },
            new[] { "Installers", "exe msi msix msixbundle appx appxbundle apk" },
            new[] { "Code", "cs js ts py java c cpp h hpp html htm css json xml yml yaml ps1 bat cmd sh sql php rb go rs" },
        };

        public static TypeRules Defaults()
        {
            var r = new TypeRules();
            foreach (var g in DefaultGroups)
                foreach (var ext in g[1].Split(' ')) r.Map[ext] = g[0];
            return r;
        }

        /// <summary>The extension in lower case without the dot ("" when there is none). Handles names like ".gitignore" and "a.tar.gz".</summary>
        public static string ExtensionOf(string fileName)
        {
            var dot = fileName.LastIndexOf('.');
            return dot < 0 || dot == fileName.Length - 1 ? "" : fileName.Substring(dot + 1).ToLowerInvariant();
        }

        public string FolderFor(string fileName)
        {
            var ext = ExtensionOf(fileName);
            return ext.Length > 0 && Map.TryGetValue(ext, out var folder) ? folder : OtherFolder;
        }

        /// <summary>Folder names used by these rules, in a stable order, with "Other" last.</summary>
        public List<string> FolderNames() => Map.Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Concat(new[] { OtherFolder }).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // ── text format ──

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# One rule per line:  extension = folder name");
            sb.AppendLine("# Files with any other extension go to the folder \"" + OtherFolder + "\".");
            foreach (var folder in Map.Values.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine();
                foreach (var kv in Map.Where(k => string.Equals(k.Value, folder, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k.Key, StringComparer.Ordinal))
                    sb.AppendLine(kv.Key + " = " + kv.Value);
            }
            return sb.ToString();
        }

        /// <summary>Parses the text. On a mistake returns false with a plain-English message that names the line.</summary>
        public static bool TryParse(string text, out TypeRules rules, out string error)
        {
            rules = new TypeRules();
            error = null;
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) { error = "Line " + (i + 1) + ": write it as  extension = folder  (for example  jpg = Images)."; return false; }
                var ext = line.Substring(0, eq).Trim().TrimStart('.').ToLowerInvariant();
                var folder = line.Substring(eq + 1).Trim();
                if (ext.Length == 0 || ext.IndexOfAny(new[] { ' ', '\\', '/', '*', '?', ':', '"', '<', '>', '|', '.' }) >= 0)
                { error = "Line " + (i + 1) + ": \"" + line.Substring(0, eq).Trim() + "\" is not a valid extension. Use letters and digits only, like jpg."; return false; }
                var why = ValidateFolderName(folder);
                if (why != null) { error = "Line " + (i + 1) + ": " + why; return false; }
                if (rules.Map.ContainsKey(ext)) { error = "Line " + (i + 1) + ": the extension \"" + ext + "\" is listed twice."; return false; }
                rules.Map[ext] = folder;
            }
            return true;
        }

        private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        /// <summary>Null when the name is fine as a single folder name.</summary>
        public static string ValidateFolderName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "the folder name is empty.";
            if (name.Length > MaxFolderName) return "the folder name \"" + name + "\" is too long (" + MaxFolderName + " characters at most).";
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "the folder name \"" + name + "\" has a character Windows does not allow (\\ / : * ? \" < > |).";
            if (name.EndsWith(".") || name.EndsWith(" ") || name.StartsWith(" ")) return "the folder name \"" + name + "\" must not start with a space or end with a space or dot.";
            if (Reserved.Contains(name.Split('.')[0].ToUpperInvariant())) return "\"" + name + "\" is a name Windows reserves.";
            return null;
        }

        // ── saved file ──

        public static TypeRules Load(string path)
        {
            try
            {
                if (File.Exists(path) && TryParse(File.ReadAllText(path, Encoding.UTF8), out var r, out _) && r.Map.Count > 0) return r;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return Defaults();
        }

        /// <summary>Returns null when saved, or a plain-English problem.</summary>
        public string Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, ToText(), new UTF8Encoding(false));
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { return "The rules could not be saved. Check that you can write to your AppData folder."; }
        }
    }
}
