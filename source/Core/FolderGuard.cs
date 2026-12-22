using System;
using System.IO;
using System.Linq;

namespace FileOrganizer.Core
{
    /// <summary>Refuses folders where moving files could break Windows or installed programs.</summary>
    public static class FolderGuard
    {
        /// <summary>Returns a plain-English reason when the folder should not be organised, or null when it is fine.</summary>
        public static string WhyProtected(string folder)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch((folder ?? "").Trim(), @"^[A-Za-z]:$")) return "This is the top of a drive. Choose a folder inside it, such as Downloads or Desktop.";
            string full;
            try { full = Path.GetFullPath(folder).TrimEnd('\\'); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return "That is not a valid folder."; }

            var root = (Path.GetPathRoot(Path.GetFullPath(folder)) ?? "").TrimEnd('\\');
            if (full.Length == 0 || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return "This is the top of a drive. Choose a folder inside it, such as Downloads or Desktop.";

            // The folder and everything inside it.
            var systemTrees = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Path.Combine(root + "\\", "$Recycle.Bin"),
                Path.Combine(root + "\\", "System Volume Information"),
                Path.Combine(root + "\\", "Recovery"),
            };
            foreach (var p in systemTrees.Where(p => !string.IsNullOrEmpty(p)).Select(p => p.TrimEnd('\\')))
                if (Same(full, p) || full.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))
                    return "This folder belongs to Windows or to installed programs. Moving files out of it can stop them working. Choose a folder with your own files.";

            // Only the folder itself (your own sub-folders are fine).
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var exactOnly = new[]
            {
                profile,
                string.IsNullOrEmpty(profile) ? null : Path.GetDirectoryName(profile.TrimEnd('\\')), // the Users folder
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                string.IsNullOrEmpty(profile) ? null : Path.Combine(profile, "AppData"),
            };
            foreach (var p in exactOnly.Where(p => !string.IsNullOrEmpty(p)).Select(p => p.TrimEnd('\\')))
                if (Same(full, p))
                    return Same(full, profile?.TrimEnd('\\') ?? "")
                        ? "This is your whole user folder. It holds settings and program data. Choose a folder inside it, such as Downloads, Desktop or Documents."
                        : "This folder holds program settings and other users' folders. Choose a folder with your own files.";
            return null;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when path is a real location below root (after resolving "..").</summary>
        public static bool IsInside(string root, string path)
        {
            try
            {
                var r = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                return Path.GetFullPath(path).StartsWith(r, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return false; }
        }
    }
}
