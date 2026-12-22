using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace FileOrganizer.Core
{
    public sealed class ScanFile
    {
        public string FullPath;
        public string Name;
        public long Length;
        public DateTime LastWrite;
        public FileAttributes Attributes;
        /// <summary>True when another program has the file open (or Windows would not let us open it).</summary>
        public bool InUse;
        public string Folder => Path.GetDirectoryName(FullPath);
    }

    public sealed class ScanResult
    {
        public string Root;
        public List<ScanFile> Files = new List<ScanFile>();
        public int FolderCount;
        public int Unreadable;
        public bool Cancelled;
        public bool TooMany;
    }

    public static class Scanner
    {
        public const int MaxFiles = 100000;
        private const FileAttributes Offline = (FileAttributes)0x1000 | (FileAttributes)0x40000 | (FileAttributes)0x400000; // offline, recall on open, recall on data access

        /// <summary>
        /// Reads the folder (and sub-folders when asked). Never throws for unreadable items: they are counted.
        /// Stops with Cancelled or TooMany set. Does not change anything on disk.
        /// </summary>
        public static ScanResult Scan(string root, bool includeSubfolders, CancellationToken cancel, Action<int> progress = null, int maxFiles = MaxFiles)
        {
            var result = new ScanResult { Root = Path.GetFullPath(root).TrimEnd('\\') };
            var pending = new Stack<string>();
            pending.Push(result.Root);
            while (pending.Count > 0)
            {
                var dir = new DirectoryInfo(pending.Pop());
                IEnumerable<FileSystemInfo> entries;
                try { entries = dir.EnumerateFileSystemInfos(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { result.Unreadable++; continue; }
                try
                {
                    foreach (var entry in entries)
                    {
                        if (cancel.IsCancellationRequested) { result.Cancelled = true; return result; }
                        if (entry is DirectoryInfo sub)
                        {
                            result.FolderCount++;
                            var a = sub.Attributes;
                            // Never follow junctions or links, and leave hidden or system folders alone.
                            if (includeSubfolders && (a & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0) pending.Push(sub.FullName);
                            continue;
                        }
                        var f = (FileInfo)entry;
                        if (result.Files.Count >= maxFiles) { result.TooMany = true; return result; }
                        var file = new ScanFile { FullPath = f.FullName, Name = f.Name, Length = SafeLength(f), LastWrite = f.LastWriteTime, Attributes = f.Attributes };
                        if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System | Offline)) == 0) file.InUse = IsInUse(file.FullPath);
                        result.Files.Add(file);
                        if (progress != null && result.Files.Count % 250 == 0) progress(result.Files.Count);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { result.Unreadable++; }
            }
            progress?.Invoke(result.Files.Count);
            return result;
        }

        private static long SafeLength(FileInfo f)
        {
            try { return f.Length; } catch (IOException) { return 0; }
        }

        /// <summary>Tries to open the file exclusively for an instant. Cloud-only placeholder files are skipped by the caller so nothing gets downloaded.</summary>
        public static bool IsInUse(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1)) { }
                return false;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }
    }
}
