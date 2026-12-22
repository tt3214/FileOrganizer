using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace FileOrganizer.Core
{
    public sealed class MoveRecord
    {
        public string From, To;
        public MoveRecord(string from, string to) { From = from; To = to; }
    }

    /// <summary>What a run did, saved as a CSV so the run can be undone later (even after the app was closed).</summary>
    public sealed class UndoLog
    {
        public string Root;
        public List<string> CreatedFolders = new List<string>();
        public List<MoveRecord> Moves = new List<MoveRecord>();

        public void Write(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("kind,path_a,path_b");
            sb.AppendLine(Line("root", Root, ""));
            foreach (var f in CreatedFolders) sb.AppendLine(Line("folder", f, ""));
            foreach (var m in Moves) sb.AppendLine(Line("move", m.From, m.To));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Null when there is no usable log. Every path must be inside the root, so an edited file cannot reach elsewhere.</summary>
        public static UndoLog Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var log = new UndoLog();
                foreach (var line in File.ReadAllLines(path, Encoding.UTF8).Skip(1))
                {
                    if (line.Trim().Length == 0) continue;
                    var c = ParseLine(line);
                    if (c == null || c.Count != 3) return null;
                    switch (c[0])
                    {
                        case "root": log.Root = c[1]; break;
                        case "folder": log.CreatedFolders.Add(c[1]); break;
                        case "move": log.Moves.Add(new MoveRecord(c[1], c[2])); break;
                        default: return null;
                    }
                }
                if (string.IsNullOrEmpty(log.Root) || !Path.IsPathRooted(log.Root)) return null;
                if (log.CreatedFolders.Any(f => !FolderGuard.IsInside(log.Root, f))) return null;
                if (log.Moves.Any(m => !FolderGuard.IsInside(log.Root, m.From) || !FolderGuard.IsInside(log.Root, m.To))) return null;
                return log.Moves.Count == 0 ? null : log;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        private static string Line(params string[] f) => string.Join(",", f.Select(Quote));
        private static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        private static List<string> ParseLine(string line)
        {
            var fields = new List<string>();
            var i = 0;
            while (i <= line.Length)
            {
                var sb = new StringBuilder();
                if (i < line.Length && line[i] == '"')
                {
                    i++;
                    while (true)
                    {
                        if (i >= line.Length) return null;
                        if (line[i] == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i += 2; continue; } i++; break; }
                        sb.Append(line[i++]);
                    }
                }
                else while (i < line.Length && line[i] != ',') sb.Append(line[i++]);
                fields.Add(sb.ToString());
                if (i >= line.Length) break;
                if (line[i] != ',') return null;
                i++;
                if (i == line.Length) { fields.Add(""); break; }
            }
            return fields;
        }
    }

    public sealed class ApplyResult
    {
        public UndoLog Log = new UndoLog();
        public List<string> Failed = new List<string>();   // plain-English lines
        public bool Cancelled;
        public string LogError;
        public int Renamed;
        public int Moved => Log.Moves.Count;
    }

    public sealed class UndoResult
    {
        public int Restored;
        public List<string> Problems = new List<string>();
        public int FoldersRemoved;
        public bool Complete => Problems.Count == 0;
    }

    /// <summary>
    /// Moves files into sub-folders of the chosen folder (same drive, so each move is just a rename).
    /// Never overwrites, never deletes a file, keeps the modified date. A file that cannot be moved is skipped and reported.
    /// </summary>
    public static class Mover
    {
        public static ApplyResult Apply(Plan plan, string logPath, CancellationToken cancel, Action<int, int> progress = null)
        {
            var result = new ApplyResult { Log = new UndoLog { Root = plan.Root } };
            var moves = plan.Moves.ToList();
            try
            {
                for (var i = 0; i < moves.Count; i++)
                {
                    if (cancel.IsCancellationRequested) { result.Cancelled = true; break; }
                    var item = moves[i];
                    MoveOne(plan.Root, item, result);
                    progress?.Invoke(i + 1, moves.Count);
                }
            }
            finally
            {
                if (result.Log.Moves.Count > 0)
                {
                    try { result.Log.Write(logPath); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    { result.LogError = "The undo list could not be saved, so this run cannot be undone from the app."; }
                }
            }
            return result;
        }

        private static void MoveOne(string root, PlanItem item, ApplyResult result)
        {
            var from = item.File.FullPath;
            var shown = item.File.Name;
            try
            {
                if (!File.Exists(from)) { result.Failed.Add("\"" + shown + "\" is no longer there."); return; }
                var destDir = Path.GetDirectoryName(item.DestPath);
                if (!FolderGuard.IsInside(root, destDir) && !string.Equals(destDir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                { result.Failed.Add("\"" + shown + "\" was not moved: its folder is outside the chosen folder."); return; }
                EnsureFolder(root, destDir, result.Log.CreatedFolders);

                // The preview may be a little old: pick a free name now rather than ever overwriting.
                var dest = item.DestPath;
                var renamed = item.Status == ItemStatus.MoveRenamed;
                for (var n = 2; File.Exists(dest) || Directory.Exists(dest); n++)
                {
                    dest = Path.Combine(destDir, Planner.Numbered(item.File.Name, n));
                    renamed = true;
                }
                File.Move(from, dest);
                result.Log.Moves.Add(new MoveRecord(from, dest));
                if (renamed) result.Renamed++;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PathTooLongException || ex is NotSupportedException)
            {
                result.Failed.Add("\"" + shown + "\" was left where it is. " +
                    (ex is UnauthorizedAccessException ? "Windows did not allow it; it may be read-only or protected." : "It may be open in another program."));
            }
        }

        private static void EnsureFolder(string root, string folder, List<string> created)
        {
            var missing = new Stack<string>();
            var cur = folder.TrimEnd('\\');
            var rootTrim = root.TrimEnd('\\');
            while (cur.Length > rootTrim.Length && !Directory.Exists(cur))
            {
                missing.Push(cur);
                cur = Path.GetDirectoryName(cur);
            }
            while (missing.Count > 0)
            {
                var d = missing.Pop();
                Directory.CreateDirectory(d);
                created.Add(d);
            }
        }

        /// <summary>
        /// Puts every file back where it was, then removes the folders the run created if they are empty.
        /// Anything that cannot be restored is reported and kept in <paramref name="remaining"/> (null when everything was restored).
        /// </summary>
        public static UndoResult Undo(UndoLog log, out UndoLog remaining, CancellationToken cancel = default(CancellationToken))
        {
            var result = new UndoResult();
            remaining = new UndoLog { Root = log.Root };
            for (var i = log.Moves.Count - 1; i >= 0; i--)
            {
                var m = log.Moves[i];
                if (cancel.IsCancellationRequested) { remaining.Moves.Insert(0, m); continue; }
                try
                {
                    if (!File.Exists(m.To)) { result.Problems.Add("\"" + Path.GetFileName(m.To) + "\" is no longer where it was put, so it was not restored."); continue; }
                    if (File.Exists(m.From) || Directory.Exists(m.From))
                    {
                        result.Problems.Add("\"" + Path.GetFileName(m.From) + "\" could not go back: something with that name is already in the old place. The file is still in " + Path.GetDirectoryName(m.To) + ".");
                        remaining.Moves.Insert(0, m);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(m.From));
                    File.Move(m.To, m.From);
                    result.Restored++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    result.Problems.Add("\"" + Path.GetFileName(m.To) + "\" could not be moved back. It may be open in another program.");
                    remaining.Moves.Insert(0, m);
                }
            }
            // Deepest folders first; only ones that are empty are removed.
            foreach (var d in log.CreatedFolders.OrderByDescending(f => f.Length))
            {
                try
                {
                    if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) { Directory.Delete(d); result.FoldersRemoved++; }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            remaining.CreatedFolders = log.CreatedFolders.Where(Directory.Exists).ToList();
            if (remaining.Moves.Count == 0) remaining = null;
            return result;
        }
    }
}
