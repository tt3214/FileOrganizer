using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FileOrganizer.Core
{
    public enum OrganizeMode { ByType = 0, ByDate = 1, ByTypeThenDate = 2 }

    public enum ItemStatus
    {
        Move,            // goes to its folder
        MoveRenamed,     // goes to its folder under a new name because that name is taken
        SkipHidden,
        SkipSystem,
        SkipShortcut,
        SkipUnfinished,  // looks like a download or temporary file that is still being written
        SkipRecent,
        SkipInUse,
        SkipInPlace,
        SkipBlocked,     // a file with the folder's name is in the way
        SkipTooLong,
    }

    public sealed class PlanOptions
    {
        public OrganizeMode Mode = OrganizeMode.ByType;
        public TypeRules Rules = TypeRules.Defaults();
        public int SkipRecentMinutes = 2;
        public DateTime Now = DateTime.Now;
    }

    public sealed class PlanItem
    {
        public ScanFile File;
        public ItemStatus Status;
        public string DestFolderRelative = "";   // like "Images" or "2026\12 December"
        public string DestName = "";
        public string DestPath = "";
        public string RelativeSource = "";
        public bool WillMove => Status == ItemStatus.Move || Status == ItemStatus.MoveRenamed;
        public string Note => Describe(Status);

        public static string Describe(ItemStatus s)
        {
            switch (s)
            {
                case ItemStatus.Move: return "OK";
                case ItemStatus.MoveRenamed: return "Name taken: will be renamed";
                case ItemStatus.SkipHidden: return "Skipped: hidden";
                case ItemStatus.SkipSystem: return "Skipped: system file";
                case ItemStatus.SkipShortcut: return "Skipped: shortcut";
                case ItemStatus.SkipUnfinished: return "Skipped: unfinished download";
                case ItemStatus.SkipRecent: return "Skipped: changed a moment ago";
                case ItemStatus.SkipInUse: return "Skipped: in use";
                case ItemStatus.SkipInPlace: return "Skipped: already in the right folder";
                case ItemStatus.SkipBlocked: return "Skipped: a file has the folder's name";
                case ItemStatus.SkipTooLong: return "Skipped: path too long";
                default: return "";
            }
        }
    }

    public sealed class FolderNames
    {
        public readonly HashSet<string> Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool Contains(string name) => Files.Contains(name) || Folders.Contains(name);
    }

    public sealed class Plan
    {
        public string Root;
        public List<PlanItem> Items = new List<PlanItem>();
        public IEnumerable<PlanItem> Moves => Items.Where(i => i.WillMove);
        public int MoveCount => Items.Count(i => i.WillMove);
        public int RenamedCount => Items.Count(i => i.Status == ItemStatus.MoveRenamed);
        public int SkipCount => Items.Count(i => !i.WillMove);
        public int FolderCount => Items.Where(i => i.WillMove).Select(i => i.DestFolderRelative).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    public static class Planner
    {
        public static readonly string[] MonthNames = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
        private static readonly HashSet<string> Unfinished = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "crdownload", "part", "partial", "tmp", "temp", "download", "opdownload", "filepart" };
        private static readonly HashSet<string> Shortcuts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "lnk", "url" };
        private const int MaxPath = 259;

        /// <summary>"2026\12 December". Always English, whatever the Windows language.</summary>
        public static string DateFolder(DateTime when) => when.Year.ToString("0000", System.Globalization.CultureInfo.InvariantCulture) + "\\" +
            when.Month.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + " " + MonthNames[when.Month - 1];

        public static string DestinationFolder(string fileName, DateTime lastWrite, OrganizeMode mode, TypeRules rules)
        {
            switch (mode)
            {
                case OrganizeMode.ByDate: return DateFolder(lastWrite);
                case OrganizeMode.ByTypeThenDate: return rules.FolderFor(fileName) + "\\" + DateFolder(lastWrite);
                default: return rules.FolderFor(fileName);
            }
        }

        /// <summary>Reads the names inside a folder from disk (empty when the folder does not exist).</summary>
        public static FolderNames ReadFromDisk(string folder)
        {
            var n = new FolderNames();
            try
            {
                if (!Directory.Exists(folder)) return n;
                foreach (var e in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                    (e is DirectoryInfo ? n.Folders : n.Files).Add(e.Name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return n;
        }

        /// <summary>Builds the preview. Touches nothing on disk except reading folder names (pass a different reader to avoid even that).</summary>
        public static Plan Build(ScanResult scan, PlanOptions o, Func<string, FolderNames> reader = null)
        {
            reader = reader ?? ReadFromDisk;
            var cache = new Dictionary<string, FolderNames>(StringComparer.OrdinalIgnoreCase);
            Func<string, FolderNames> names = p => { if (!cache.TryGetValue(p, out var n)) cache[p] = n = reader(p); return n; };
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // destinations already given to a file in this batch
            var plan = new Plan { Root = scan.Root };

            foreach (var f in scan.Files.OrderBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase))
            {
                var item = new PlanItem { File = f, DestName = f.Name, RelativeSource = f.FullPath.Substring(Math.Min(f.FullPath.Length, scan.Root.Length + 1)) };
                plan.Items.Add(item);
                var skip = SkipReason(f, o);
                if (skip != null) { item.Status = skip.Value; continue; }

                item.DestFolderRelative = DestinationFolder(f.Name, f.LastWrite, o.Mode, o.Rules);
                var destDir = Path.Combine(scan.Root, item.DestFolderRelative);
                if (string.Equals(f.Folder, destDir, StringComparison.OrdinalIgnoreCase)) { item.Status = ItemStatus.SkipInPlace; item.DestPath = f.FullPath; continue; }

                // A plain file called "Images" (or "2026") in the way of a folder we need.
                if (FileInTheWay(scan.Root, item.DestFolderRelative, names)) { item.Status = ItemStatus.SkipBlocked; continue; }

                var existing = names(destDir);
                var name = f.Name;
                var status = ItemStatus.Move;
                for (var n = 2; existing.Contains(name) || claimed.Contains(Path.Combine(destDir, name)); n++)
                {
                    name = Numbered(f.Name, n);
                    status = ItemStatus.MoveRenamed;
                }
                var dest = Path.Combine(destDir, name);
                if (dest.Length > MaxPath) { item.Status = ItemStatus.SkipTooLong; continue; }
                claimed.Add(dest);
                item.Status = status;
                item.DestName = name;
                item.DestPath = dest;
            }
            return plan;
        }

        /// <summary>"photo.jpg" with 2 gives "photo (2).jpg".</summary>
        public static string Numbered(string fileName, int n)
        {
            var dot = fileName.LastIndexOf('.');
            return dot <= 0 ? fileName + " (" + n + ")" : fileName.Substring(0, dot) + " (" + n + ")" + fileName.Substring(dot);
        }

        private static bool FileInTheWay(string root, string relative, Func<string, FolderNames> names)
        {
            var current = root;
            foreach (var segment in relative.Split('\\'))
            {
                if (names(current).Files.Contains(segment)) return true;
                current = Path.Combine(current, segment);
            }
            return false;
        }

        private static ItemStatus? SkipReason(ScanFile f, PlanOptions o)
        {
            if ((f.Attributes & FileAttributes.Hidden) != 0) return ItemStatus.SkipHidden;
            if ((f.Attributes & FileAttributes.System) != 0) return ItemStatus.SkipSystem;
            if (f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || f.Name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)) return ItemStatus.SkipSystem;
            var ext = TypeRules.ExtensionOf(f.Name);
            if (Shortcuts.Contains(ext)) return ItemStatus.SkipShortcut;
            if (Unfinished.Contains(ext) || f.Name.StartsWith("~$", StringComparison.Ordinal)) return ItemStatus.SkipUnfinished;
            if (o.SkipRecentMinutes > 0 && o.Now - f.LastWrite < TimeSpan.FromMinutes(o.SkipRecentMinutes)) return ItemStatus.SkipRecent;
            if (f.InUse) return ItemStatus.SkipInUse;
            return null;
        }
    }
}
