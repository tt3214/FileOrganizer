using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using FileOrganizer.Core;

namespace FileOrganizer.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private static string _root;
        private static readonly DateTime Now = new DateTime(2026, 12, 21, 12, 0, 0);
        private static readonly DateTime Old = new DateTime(2026, 3, 5, 10, 0, 0);

        /// <summary>Optional first argument: a folder to create the test folders in (default: the Windows temp folder).</summary>
        private static int Main(string[] args)
        {
            var baseDir = Path.GetFullPath(args.Length > 0 ? args[0] : Path.GetTempPath());
            Directory.CreateDirectory(baseDir);
            _root = Path.Combine(baseDir, "WUH_TEST_FileOrganizer-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(_root);
            try
            {
                RuleTests();
                DateTests();
                GuardTests();
                PlannerTests();
                ScanTests();
                ApplyUndoTests();
                LogTests();
                SampleTests();
            }
            finally { Directory.Delete(_root, true); }
            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        // ───────────────────────── helpers ─────────────────────────

        private static string NewFolder()
        {
            var p = Path.Combine(_root, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(p);
            return p;
        }

        private static string Make(string dir, string rel, DateTime? when = null, string content = null)
        {
            var p = Path.Combine(dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, content ?? ("content of " + rel));
            File.SetLastWriteTime(p, when ?? Old);
            File.SetCreationTime(p, when ?? Old);
            return p;
        }

        private static ScanResult Scan(string dir, bool sub = false) => Scanner.Scan(dir, sub, CancellationToken.None);
        private static PlanOptions Opt(OrganizeMode mode = OrganizeMode.ByType, int minutes = 2) => new PlanOptions { Mode = mode, SkipRecentMinutes = minutes, Now = Now };
        private static Plan PlanFor(string dir, OrganizeMode mode = OrganizeMode.ByType, bool sub = false, int minutes = 2) => Planner.Build(Scan(dir, sub), Opt(mode, minutes));
        private static PlanItem Item(Plan p, string name) => p.Items.First(i => i.File.Name == name);
        private static string[] AllFiles(string dir) => Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => f.Substring(dir.Length + 1)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        private static string[] AllDirs(string dir) => Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).Select(f => f.Substring(dir.Length + 1)).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        /// <summary>Everything (path, content, modified, created) so we can prove nothing changed.</summary>
        private static string Snapshot(string dir) => string.Join("|", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal)
            .Select(f => f.Substring(dir.Length) + ">" + File.ReadAllText(f) + ">" + File.GetLastWriteTime(f).Ticks + ">" + File.GetCreationTime(f).Ticks))
            + "#" + string.Join("|", Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal));

        private static string FilesPart(string snapshot) => snapshot.Split('#')[0];

        // ───────────────────────── tests ─────────────────────────

        private static void RuleTests()
        {
            var r = TypeRules.Defaults();
            var table = new Dictionary<string, string>
            {
                ["a.jpg"] = "Images", ["A.JPG"] = "Images", ["a.jpeg"] = "Images", ["a.png"] = "Images", ["a.heic"] = "Images", ["a.svg"] = "Images",
                ["a.mp4"] = "Videos", ["a.mkv"] = "Videos", ["a.mov"] = "Videos",
                ["a.mp3"] = "Music", ["a.flac"] = "Music", ["a.wav"] = "Music",
                ["a.docx"] = "Documents", ["a.txt"] = "Documents", ["a.rtf"] = "Documents",
                ["a.xlsx"] = "Spreadsheets", ["a.csv"] = "Spreadsheets",
                ["a.pptx"] = "Presentations", ["a.ppt"] = "Presentations",
                ["a.pdf"] = "PDFs", ["a.PDF"] = "PDFs",
                ["a.zip"] = "Archives", ["a.7z"] = "Archives", ["a.rar"] = "Archives", ["a.tar.gz"] = "Archives", ["a.iso"] = "Archives",
                ["setup.exe"] = "Installers", ["a.msi"] = "Installers",
                ["a.py"] = "Code", ["a.cs"] = "Code", ["a.json"] = "Code", ["a.ps1"] = "Code",
                ["a.unknown"] = "Other", ["noextension"] = "Other", [".gitignore"] = "Other", ["name."] = "Other", ["a.b.c.d"] = "Other",
            };
            foreach (var kv in table)
                Run("Classify " + kv.Key + " -> " + kv.Value, () => Assert(r.FolderFor(kv.Key) == kv.Value, "got " + r.FolderFor(kv.Key)));

            Run("Default rules use exactly the 10 type folders plus Other", () =>
            {
                var names = r.FolderNames();
                Assert(names.Count == 11 && names.Last() == "Other", string.Join(",", names));
            });
            Run("Rules text round-trips", () =>
            {
                Assert(TypeRules.TryParse(r.ToText(), out var again, out var err), err);
                Assert(again.Map.Count == r.Map.Count && r.Map.All(kv => again.Map[kv.Key] == kv.Value));
            });
            Run("Custom rules: change a folder, add an extension, dotted and upper-case extensions, CRLF", () =>
            {
                Assert(TypeRules.TryParse("# comment\n.JPG = Photos\nraw=Photos\n\nabc = My Stuff\r\n", out var c, out var err), err);
                Assert(c.FolderFor("x.jpg") == "Photos" && c.FolderFor("x.RAW") == "Photos" && c.FolderFor("y.abc") == "My Stuff" && c.FolderFor("x.png") == "Other");
            });
            foreach (var bad in new[] { "jpg Images", "jpg =", "= Images", "jpg = A/B", "jpg = A:B", "jpg = CON", "jpg = Name.", "a b = X", "jpg = X\njpg = Y", "jpg = " + new string('x', 61) })
                Run("Bad rules rejected: " + (bad.Length > 30 ? bad.Substring(0, 30) : bad).Replace("\n", "\\n"), () => Assert(!TypeRules.TryParse(bad, out _, out var err) && err.StartsWith("Line "), err));
            Run("Rules file: save, load, missing and broken fall back to defaults", () =>
            {
                var d = NewFolder(); var path = Path.Combine(d, "sub", "rules.txt");
                var c = new TypeRules(); c.Map["xyz"] = "Special";
                Assert(c.Save(path) == null);
                Assert(TypeRules.Load(path).FolderFor("a.xyz") == "Special");
                Assert(TypeRules.Load(Path.Combine(d, "none.txt")).FolderFor("a.jpg") == "Images");
                File.WriteAllText(path, "garbage without equals");
                Assert(TypeRules.Load(path).FolderFor("a.jpg") == "Images");
                File.WriteAllText(path, "");
                Assert(TypeRules.Load(path).FolderFor("a.jpg") == "Images");
            });
        }

        private static void DateTests()
        {
            var names = new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
            Run("Date folder names for all 12 months", () =>
            {
                for (var m = 1; m <= 12; m++)
                    Assert(Planner.DateFolder(new DateTime(2026, m, 15)) == "2026\\" + m.ToString("00") + " " + names[m - 1], Planner.DateFolder(new DateTime(2026, m, 15)));
            });
            Run("Date folder example 2026\\12 December (last second of the year, first day)", () =>
            {
                Assert(Planner.DateFolder(new DateTime(2026, 12, 31, 23, 59, 59)) == "2026\\12 December");
                Assert(Planner.DateFolder(new DateTime(2026, 1, 1, 0, 0, 0)) == "2026\\01 January");
            });
            Run("Date folder is the same under German, Arabic, Thai, Japanese and Persian cultures", () =>
            {
                var saved = Thread.CurrentThread.CurrentCulture;
                try
                {
                    foreach (var c in new[] { "de-DE", "ar-SA", "th-TH", "ja-JP", "fa-IR" })
                    {
                        Thread.CurrentThread.CurrentCulture = new CultureInfo(c);
                        Assert(Planner.DateFolder(new DateTime(2026, 3, 4)) == "2026\\03 March", c + " " + Planner.DateFolder(new DateTime(2026, 3, 4)));
                    }
                }
                finally { Thread.CurrentThread.CurrentCulture = saved; }
            });
            Run("Destination folder per mode", () =>
            {
                var r = TypeRules.Defaults(); var d = new DateTime(2026, 12, 9);
                Assert(Planner.DestinationFolder("a.jpg", d, OrganizeMode.ByType, r) == "Images");
                Assert(Planner.DestinationFolder("a.jpg", d, OrganizeMode.ByDate, r) == "2026\\12 December");
                Assert(Planner.DestinationFolder("a.jpg", d, OrganizeMode.ByTypeThenDate, r) == "Images\\2026\\12 December");
                Assert(Planner.DestinationFolder("a.zzz", d, OrganizeMode.ByTypeThenDate, r) == "Other\\2026\\12 December");
            });
        }

        private static void GuardTests()
        {
            string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
            var profile = Special(Environment.SpecialFolder.UserProfile);
            void Refused(string path) => Assert(FolderGuard.WhyProtected(path) != null, path + " should be refused");
            void Allowed(string path) => Assert(FolderGuard.WhyProtected(path) == null, path + " should be allowed: " + FolderGuard.WhyProtected(path));
            Run("Refuses a drive root", () => { Refused(@"C:\"); Refused(@"C:"); Refused(@"D:\"); Refused(@"D:"); Refused(Path.GetPathRoot(Special(Environment.SpecialFolder.Windows))); });
            Run("Refuses Windows and System32", () => { Refused(Special(Environment.SpecialFolder.Windows)); Refused(Special(Environment.SpecialFolder.System)); Refused(Path.Combine(Special(Environment.SpecialFolder.Windows), "Fonts")); });
            Run("Refuses Program Files, Program Files (x86), ProgramData and below", () =>
            {
                Refused(Special(Environment.SpecialFolder.ProgramFiles)); Refused(Special(Environment.SpecialFolder.ProgramFilesX86));
                Refused(Special(Environment.SpecialFolder.CommonApplicationData));
                Refused(Path.Combine(Special(Environment.SpecialFolder.ProgramFiles), "Some App", "data"));
            });
            Run("Refuses the user profile itself, the Users folder and AppData", () =>
            {
                Refused(profile); Refused(profile + "\\"); Refused(Path.GetDirectoryName(profile));
                Refused(Special(Environment.SpecialFolder.ApplicationData)); Refused(Special(Environment.SpecialFolder.LocalApplicationData));
            });
            Run("Refuses the recycle bin, start menu, and tricks with ..", () =>
            {
                Refused(@"C:\$Recycle.Bin"); Refused(Special(Environment.SpecialFolder.StartMenu));
                Refused(Path.Combine(Special(Environment.SpecialFolder.Windows), "..", "Windows", "System32"));
                Refused(Path.Combine(profile, "Desktop", ".."));
            });
            Run("Allows Desktop, Downloads, Documents and their sub-folders", () =>
            {
                Allowed(Special(Environment.SpecialFolder.DesktopDirectory)); Allowed(Special(Environment.SpecialFolder.MyDocuments));
                Allowed(Path.Combine(profile, "Downloads")); Allowed(Path.Combine(profile, "Downloads", "Old stuff"));
                Allowed(Path.Combine(Special(Environment.SpecialFolder.MyDocuments), "Work", "2026")); Allowed(@"D:\Photos"); Allowed(@"C:\Temp\Mine");
            });
            Run("Invalid folder text is refused", () => { Refused("bad|path"); Refused(""); });
            Run("IsInside resolves .. and is case-insensitive", () =>
            {
                Assert(FolderGuard.IsInside(@"C:\A\B", @"C:\a\b\c\d.txt"));
                Assert(!FolderGuard.IsInside(@"C:\A\B", @"C:\A\B\..\C\d.txt"));
                Assert(!FolderGuard.IsInside(@"C:\A\B", @"C:\A\Bx\d.txt"));
                Assert(!FolderGuard.IsInside(@"C:\A\B", @"C:\A\B"));
            });
        }

        private static void PlannerTests()
        {
            Run("By type: every file gets its folder, top level only", () =>
            {
                var d = NewFolder();
                Make(d, "p.jpg"); Make(d, "doc.pdf"); Make(d, "x.zip"); Make(d, "weird.qqq"); Make(d, "sub\\inner.jpg");
                var p = PlanFor(d);
                Assert(p.Items.Count == 4, "sub-folder files not scanned: " + p.Items.Count);
                Assert(Item(p, "p.jpg").DestFolderRelative == "Images" && Item(p, "doc.pdf").DestFolderRelative == "PDFs" && Item(p, "x.zip").DestFolderRelative == "Archives" && Item(p, "weird.qqq").DestFolderRelative == "Other");
                Assert(p.MoveCount == 4 && p.FolderCount == 4 && p.RenamedCount == 0, string.Join(";", p.Items.Select(i => i.File.Name + ":" + i.Status + ":" + i.DestFolderRelative)));
                Assert(Item(p, "p.jpg").DestPath == Path.Combine(d, "Images", "p.jpg"));
            });
            Run("Planning changes nothing on disk", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); Make(d, "b.pdf"); Make(d, "s\\c.txt");
                var before = Snapshot(d);
                PlanFor(d, OrganizeMode.ByTypeThenDate, true);
                Assert(Snapshot(d) == before);
            });
            Run("By date uses the modified date, type-then-date nests", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg", new DateTime(2026, 12, 3)); Make(d, "b.pdf", new DateTime(2025, 1, 31));
                var p = PlanFor(d, OrganizeMode.ByDate);
                Assert(Item(p, "a.jpg").DestFolderRelative == "2026\\12 December" && Item(p, "b.pdf").DestFolderRelative == "2025\\01 January");
                p = PlanFor(d, OrganizeMode.ByTypeThenDate);
                Assert(Item(p, "a.jpg").DestFolderRelative == "Images\\2026\\12 December" && Item(p, "b.pdf").DestPath == Path.Combine(d, "PDFs", "2025", "01 January", "b.pdf"));
            });
            Run("Clash with a file already in the destination: renamed to (3) when (2) exists too", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg", content: "new"); Make(d, "Images\\a.jpg", content: "old"); Make(d, "Images\\a (2).jpg", content: "old2");
                var it = Item(PlanFor(d), "a.jpg");
                Assert(it.Status == ItemStatus.MoveRenamed && it.DestName == "a (3).jpg" && it.Note.Contains("renamed"), it.DestName);
            });
            Run("Clash in the same batch (sub-folders on): all kept, none overwritten", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); Make(d, "x\\a.jpg"); Make(d, "y\\a.jpg"); Make(d, "y\\a (2).jpg");
                var p = PlanFor(d, sub: true);
                var dests = p.Moves.Select(i => i.DestPath.ToLowerInvariant()).ToList();
                Assert(dests.Count == 4 && dests.Distinct().Count() == 4, string.Join(";", dests));
                Assert(p.RenamedCount == 3 && p.Items.Count(i => i.Status == ItemStatus.Move) == 1);
            });
            Run("Clash differing only in letter case counts as a clash", () =>
            {
                var d = NewFolder(); Make(d, "A.JPG"); Make(d, "x\\a.jpg");
                var p = PlanFor(d, sub: true);
                Assert(p.RenamedCount == 1 && p.Moves.Select(i => i.DestPath.ToLowerInvariant()).Distinct().Count() == 2);
            });
            Run("Numbered names keep the extension and handle no-extension and dotfiles", () =>
            {
                Assert(Planner.Numbered("a.tar.gz", 2) == "a.tar (2).gz" && Planner.Numbered("readme", 2) == "readme (2)" && Planner.Numbered(".env", 3) == ".env (3)");
            });
            Run("Skip: hidden, system, desktop.ini, thumbs.db, shortcuts, unfinished downloads, temp files", () =>
            {
                var d = NewFolder();
                var h = Make(d, "h.jpg"); File.SetAttributes(h, FileAttributes.Hidden);
                var s = Make(d, "s.jpg"); File.SetAttributes(s, FileAttributes.System);
                Make(d, "desktop.ini"); Make(d, "Thumbs.db"); Make(d, "link.lnk"); Make(d, "web.url");
                Make(d, "big.zip.crdownload"); Make(d, "movie.mp4.part"); Make(d, "x.tmp"); Make(d, "~$report.docx"); Make(d, "ok.jpg");
                var p = PlanFor(d);
                Assert(Item(p, "h.jpg").Status == ItemStatus.SkipHidden && Item(p, "s.jpg").Status == ItemStatus.SkipSystem);
                Assert(Item(p, "desktop.ini").Status == ItemStatus.SkipSystem && Item(p, "Thumbs.db").Status == ItemStatus.SkipSystem);
                Assert(Item(p, "link.lnk").Status == ItemStatus.SkipShortcut && Item(p, "web.url").Status == ItemStatus.SkipShortcut);
                foreach (var n in new[] { "big.zip.crdownload", "movie.mp4.part", "x.tmp", "~$report.docx" }) Assert(Item(p, n).Status == ItemStatus.SkipUnfinished, n);
                Assert(p.MoveCount == 1 && Item(p, "ok.jpg").Status == ItemStatus.Move);
                File.SetAttributes(h, FileAttributes.Normal); File.SetAttributes(s, FileAttributes.Normal);
            });
            Run("Skip: recent files (default 2 minutes, adjustable, 0 turns it off)", () =>
            {
                var d = NewFolder(); Make(d, "fresh.jpg", Now.AddSeconds(-30)); Make(d, "edge.jpg", Now.AddMinutes(-2)); Make(d, "ten.jpg", Now.AddMinutes(-10)); Make(d, "future.jpg", Now.AddHours(1));
                var p = PlanFor(d);
                Assert(Item(p, "fresh.jpg").Status == ItemStatus.SkipRecent && Item(p, "future.jpg").Status == ItemStatus.SkipRecent);
                Assert(Item(p, "edge.jpg").Status == ItemStatus.Move && Item(p, "ten.jpg").Status == ItemStatus.Move);
                p = PlanFor(d, minutes: 15);
                Assert(Item(p, "ten.jpg").Status == ItemStatus.SkipRecent && Item(p, "edge.jpg").Status == ItemStatus.SkipRecent);
                p = PlanFor(d, minutes: 0);
                Assert(Item(p, "fresh.jpg").Status == ItemStatus.Move && Item(p, "future.jpg").Status == ItemStatus.Move);
            });
            Run("Skip: file in use (open in another handle), then fine once closed", () =>
            {
                var d = NewFolder(); var locked = Make(d, "locked.jpg"); Make(d, "free.jpg");
                using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var p = PlanFor(d);
                    Assert(Item(p, "locked.jpg").Status == ItemStatus.SkipInUse && Item(p, "locked.jpg").Note.Contains("in use"));
                    Assert(Item(p, "free.jpg").Status == ItemStatus.Move);
                }
                Assert(Item(PlanFor(d), "locked.jpg").Status == ItemStatus.Move);
            });
            Run("Existing folders are never planned or touched, only counted", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); Directory.CreateDirectory(Path.Combine(d, "Images")); Directory.CreateDirectory(Path.Combine(d, "Empty folder"));
                var s = Scan(d);
                Assert(s.Files.Count == 1 && s.FolderCount == 2);
            });
            Run("Sub-folders option: files below are planned, already-placed files are skipped", () =>
            {
                var d = NewFolder(); Make(d, "Images\\ok.jpg"); Make(d, "Images\\wrong.pdf"); Make(d, "deep\\er\\song.mp3"); Make(d, "top.txt");
                var p = PlanFor(d, sub: true);
                Assert(Item(p, "ok.jpg").Status == ItemStatus.SkipInPlace && Item(p, "ok.jpg").Note.Contains("already"));
                Assert(Item(p, "wrong.pdf").DestFolderRelative == "PDFs" && Item(p, "song.mp3").DestFolderRelative == "Music" && Item(p, "top.txt").DestFolderRelative == "Documents");
                Assert(Item(p, "song.mp3").RelativeSource == "deep\\er\\song.mp3");
            });
            Run("A plain file named like a needed folder blocks only the files that need it", () =>
            {
                var d = NewFolder(); Make(d, "Images", content: "i am a file"); Make(d, "a.jpg"); Make(d, "b.pdf");
                var p = PlanFor(d);
                Assert(Item(p, "a.jpg").Status == ItemStatus.SkipBlocked && Item(p, "b.pdf").Status == ItemStatus.Move);
                Assert(Item(p, "Images").DestFolderRelative == "Other");
            });
            Run("Too-long destination path is skipped", () =>
            {
                var d = NewFolder(); var longName = new string('n', 250) + ".jpg";
                var scan = Scan(d);
                scan.Files.Add(new ScanFile { FullPath = Path.Combine(d, longName), Name = longName, LastWrite = Old, Attributes = FileAttributes.Normal });
                var p = Planner.Build(scan, Opt(), x => new FolderNames());
                Assert(Item(p, longName).Status == ItemStatus.SkipTooLong);
            });
            Run("Custom rules change the folder", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg");
                var o = Opt(); TypeRules.TryParse("jpg = Pictures", out var r, out _); o.Rules = r;
                Assert(Planner.Build(Scan(d), o).Items[0].DestFolderRelative == "Pictures");
            });
        }

        private static void ScanTests()
        {
            Run("Scan skips hidden folders when including sub-folders", () =>
            {
                var d = NewFolder(); Make(d, "real\\a.jpg"); Make(d, "hid\\b.jpg");
                File.SetAttributes(Path.Combine(d, "hid"), FileAttributes.Hidden);
                var s = Scan(d, true);
                Assert(s.Files.Count == 1 && s.Files[0].Name == "a.jpg");
                File.SetAttributes(Path.Combine(d, "hid"), FileAttributes.Normal);
            });
            Run("Scan limit: stops and says too many", () =>
            {
                var d = NewFolder(); for (var i = 0; i < 12; i++) Make(d, "f" + i + ".txt");
                var s = Scanner.Scan(d, false, CancellationToken.None, null, 10);
                Assert(s.TooMany && s.Files.Count == 10);
                Assert(!Scanner.Scan(d, false, CancellationToken.None, null, 12).TooMany);
                Assert(Scanner.MaxFiles == 100000);
            });
            Run("Scan cancel stops early", () =>
            {
                var d = NewFolder(); for (var i = 0; i < 20; i++) Make(d, "f" + i + ".txt");
                var cts = new CancellationTokenSource(); cts.Cancel();
                var s = Scanner.Scan(d, false, cts.Token);
                Assert(s.Cancelled && s.Files.Count == 0);
            });
            Run("Scan of a missing folder does not throw", () => Assert(Scan(Path.Combine(_root, "nope")).Unreadable == 1));
        }

        private static string LogPath() => Path.Combine(NewFolder(), "undo-last.csv");

        private static void ApplyUndoTests()
        {
            Run("Apply by type then Undo: every file back, same content and timestamps, created folders gone", () =>
            {
                var d = NewFolder();
                Make(d, "p1.jpg", new DateTime(2025, 6, 1, 8, 15, 30)); Make(d, "p2.PNG", new DateTime(2024, 2, 29)); Make(d, "r.pdf", new DateTime(2026, 11, 30, 23, 59, 59));
                Make(d, "v.mp4"); Make(d, "n.txt"); Make(d, "z.zip"); Make(d, "q.unknown"); Make(d, "noext");
                Make(d, "keep\\inside.jpg");
                var before = Snapshot(d);
                var log = LogPath();
                var plan = PlanFor(d);
                var r = Mover.Apply(plan, log, CancellationToken.None);
                Assert(r.Failed.Count == 0 && r.Moved == 8, r.Moved + " " + string.Join(";", r.Failed));
                Assert(File.Exists(Path.Combine(d, "Images", "p1.jpg")) && File.Exists(Path.Combine(d, "Other", "noext")) && File.Exists(Path.Combine(d, "keep", "inside.jpg")));
                Assert(Directory.GetFiles(d).Length == 0);
                Assert(File.GetLastWriteTime(Path.Combine(d, "Images", "p1.jpg")) == new DateTime(2025, 6, 1, 8, 15, 30));
                var undo = Mover.Undo(UndoLog.Read(log), out var remaining);
                Assert(undo.Complete && undo.Restored == 8 && remaining == null, string.Join(";", undo.Problems));
                Assert(Snapshot(d) == before, "folder differs after undo");
                Assert(AllDirs(d).SequenceEqual(new[] { "keep" }), string.Join(",", AllDirs(d)));
            });
            Run("Apply type-then-date and Undo removes all nested folders it made", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg", new DateTime(2026, 12, 9)); Make(d, "b.jpg", new DateTime(2026, 1, 9)); Make(d, "c.pdf", new DateTime(2026, 12, 20));
                var before = Snapshot(d); var log = LogPath();
                var r = Mover.Apply(PlanFor(d, OrganizeMode.ByTypeThenDate), log, CancellationToken.None);
                Assert(AllFiles(d).SequenceEqual(new[] { "Images\\2026\\01 January\\b.jpg", "Images\\2026\\12 December\\a.jpg", "PDFs\\2026\\12 December\\c.pdf" }), string.Join(",", AllFiles(d)));
                Assert(r.Log.CreatedFolders.Count == 7, r.Log.CreatedFolders.Count + "");
                var u = Mover.Undo(UndoLog.Read(log), out _);
                Assert(u.Complete && u.FoldersRemoved == 7 && Snapshot(d) == before && AllDirs(d).Length == 0);
            });
            Run("Apply by date with sub-folders, then Undo restores nested originals", () =>
            {
                var d = NewFolder(); Make(d, "a.txt", new DateTime(2026, 5, 5)); Make(d, "x\\y\\b.txt", new DateTime(2025, 5, 5)); Make(d, "x\\c.bin", new DateTime(2025, 5, 6));
                var before = Snapshot(d); var log = LogPath();
                var r = Mover.Apply(PlanFor(d, OrganizeMode.ByDate, true), log, CancellationToken.None);
                Assert(r.Moved == 3 && File.Exists(Path.Combine(d, "2025", "05 May", "b.txt")) && Directory.Exists(Path.Combine(d, "x", "y")));
                Assert(Mover.Undo(UndoLog.Read(log), out _).Complete && Snapshot(d) == before);
            });
            Run("Existing folders are kept on Undo, and only empty created ones removed", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); Make(d, "b.pdf"); Directory.CreateDirectory(Path.Combine(d, "Images"));
                var log = LogPath();
                var r = Mover.Apply(PlanFor(d), log, CancellationToken.None);
                Assert(r.Log.CreatedFolders.Count == 1);
                Make(d, "PDFs\\mine.txt"); // the user adds a file to a folder we created
                var u = Mover.Undo(UndoLog.Read(log), out _);
                Assert(u.Complete && u.FoldersRemoved == 0 && Directory.Exists(Path.Combine(d, "Images")) && File.Exists(Path.Combine(d, "PDFs", "mine.txt")));
                Assert(File.Exists(Path.Combine(d, "b.pdf")) && File.Exists(Path.Combine(d, "a.jpg")));
            });
            Run("Name clashes: nothing overwritten, renamed file goes back to its original name on Undo", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg", content: "top"); Make(d, "x\\a.jpg", content: "sub"); Make(d, "Images\\a.jpg", content: "existing");
                var before = Snapshot(d); var log = LogPath();
                var r = Mover.Apply(PlanFor(d, sub: true), log, CancellationToken.None);
                Assert(File.ReadAllText(Path.Combine(d, "Images", "a.jpg")) == "existing");
                Assert(r.Moved == 2 && r.Renamed == 2 && File.Exists(Path.Combine(d, "Images", "a (2).jpg")) && File.Exists(Path.Combine(d, "Images", "a (3).jpg")));
                Assert(Mover.Undo(UndoLog.Read(log), out _).Complete && Snapshot(d) == before);
            });
            Run("A file that appears in the destination after the preview is never overwritten", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg", content: "mine");
                var plan = PlanFor(d);
                Make(d, "Images\\a.jpg", content: "appeared later");
                var r = Mover.Apply(plan, LogPath(), CancellationToken.None);
                Assert(r.Moved == 1 && r.Renamed == 1 && File.ReadAllText(Path.Combine(d, "Images", "a.jpg")) == "appeared later" && File.ReadAllText(Path.Combine(d, "Images", "a (2).jpg")) == "mine");
            });
            Run("A locked file is skipped and reported; the others still move; Undo works", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); var lk = Make(d, "locked.pdf"); Make(d, "c.txt");
                var before = Snapshot(d); var log = LogPath();
                var plan = PlanFor(d); // planned while not locked
                using (new FileStream(lk, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var r = Mover.Apply(plan, log, CancellationToken.None);
                    Assert(r.Moved == 2 && r.Failed.Count == 1 && r.Failed[0].Contains("locked.pdf") && File.Exists(lk), string.Join(";", r.Failed));
                    Assert(File.Exists(Path.Combine(d, "Images", "a.jpg")));
                }
                Assert(Mover.Undo(UndoLog.Read(log), out _).Complete && Snapshot(d) == before);
            });
            Run("A source deleted after the preview is reported, not fatal", () =>
            {
                var d = NewFolder(); var a = Make(d, "a.jpg"); Make(d, "b.jpg");
                var plan = PlanFor(d); File.Delete(a);
                var r = Mover.Apply(plan, LogPath(), CancellationToken.None);
                Assert(r.Moved == 1 && r.Failed.Count == 1 && r.Failed[0].Contains("no longer there"));
            });
            Run("Cancel during apply stops cleanly and the partial run can be undone", () =>
            {
                var d = NewFolder(); for (var i = 0; i < 10; i++) Make(d, "f" + i + ".jpg");
                var before = Snapshot(d); var log = LogPath(); var cts = new CancellationTokenSource();
                var r = Mover.Apply(PlanFor(d), log, cts.Token, (done, total) => { if (done == 4) cts.Cancel(); });
                Assert(r.Cancelled && r.Moved == 4 && Directory.GetFiles(d).Length == 6);
                Assert(Mover.Undo(UndoLog.Read(log), out _).Complete && Snapshot(d) == before);
            });
            Run("Skipped files are never moved", () =>
            {
                var d = NewFolder(); Make(d, "ok.jpg"); Make(d, "fresh.jpg", Now); Make(d, "link.lnk"); Make(d, "x.crdownload"); Make(d, "desktop.ini");
                var h = Make(d, "h.pdf"); File.SetAttributes(h, FileAttributes.Hidden);
                var r = Mover.Apply(PlanFor(d), LogPath(), CancellationToken.None);
                var expected = new[] { "desktop.ini", "fresh.jpg", "h.pdf", "Images\\ok.jpg", "link.lnk", "x.crdownload" }.OrderBy(x => x, StringComparer.Ordinal);
                Assert(r.Moved == 1 && AllFiles(d).SequenceEqual(expected), string.Join(",", AllFiles(d)));
                File.SetAttributes(h, FileAttributes.Normal);
            });
            Run("Nothing is ever deleted: file count and total bytes are unchanged by a run", () =>
            {
                var d = NewFolder(); for (var i = 0; i < 30; i++) Make(d, "f" + i + (i % 3 == 0 ? ".jpg" : i % 3 == 1 ? ".pdf" : ".dat"), content: new string('x', i));
                long Bytes() => Directory.GetFiles(d, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
                var n = AllFiles(d).Length; var b = Bytes();
                Mover.Apply(PlanFor(d), LogPath(), CancellationToken.None);
                Assert(AllFiles(d).Length == n && Bytes() == b);
            });
            Run("Undo when a file was removed or its old spot is taken: reported, nothing overwritten, rest restored", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg", content: "A"); Make(d, "b.jpg", content: "B"); Make(d, "c.pdf", content: "C"); var log = LogPath();
                Mover.Apply(PlanFor(d), log, CancellationToken.None);
                File.Delete(Path.Combine(d, "PDFs", "c.pdf"));             // the user removed it
                Make(d, "a.jpg", content: "NEW A");                        // old place taken
                var u = Mover.Undo(UndoLog.Read(log), out var remaining);
                Assert(!u.Complete && u.Problems.Count == 2 && u.Restored == 1, u.Problems.Count + " " + u.Restored);
                Assert(File.ReadAllText(Path.Combine(d, "a.jpg")) == "NEW A" && File.ReadAllText(Path.Combine(d, "Images", "a.jpg")) == "A" && File.ReadAllText(Path.Combine(d, "b.jpg")) == "B");
                Assert(remaining != null && remaining.Moves.Count == 1, "the file that could not go back stays in the log for a retry");
                Assert(!Directory.Exists(Path.Combine(d, "PDFs")), "empty created folder removed");
            });
            Run("Run twice: the second run finds nothing left to move", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); Make(d, "b.pdf");
                Mover.Apply(PlanFor(d), LogPath(), CancellationToken.None);
                Assert(PlanFor(d).MoveCount == 0);
                var p = PlanFor(d, sub: true);
                Assert(p.MoveCount == 0 && p.Items.All(i => i.Status == ItemStatus.SkipInPlace));
            });
            Run("Larger batch (600 files in sub-folders, 3 modes) applies and undoes exactly", () =>
            {
                foreach (var mode in new[] { OrganizeMode.ByType, OrganizeMode.ByDate, OrganizeMode.ByTypeThenDate })
                {
                    var exts = new[] { "jpg", "pdf", "mp3", "zip", "txt", "xyz" };
                    var d = NewFolder();
                    for (var i = 0; i < 600; i++) Make(d, "s" + (i % 5) + "\\f" + (i / 5 % 40) + "." + exts[i % 6], new DateTime(2020 + i % 6, 1 + i % 12, 1 + i % 28, i % 24, i % 60, 0), "n" + i);
                    var before = Snapshot(d); var log = LogPath();
                    var r = Mover.Apply(PlanFor(d, mode, true), log, CancellationToken.None);
                    Assert(r.Failed.Count == 0 && r.Moved == 600, mode + " moved " + r.Moved);
                    Assert(Mover.Undo(UndoLog.Read(log), out _).Complete);
                    Assert(FilesPart(Snapshot(d)) == FilesPart(before), "files differ for " + mode);
                    Assert(AllDirs(d).SequenceEqual(new[] { "s0", "s1", "s2", "s3", "s4" }), string.Join(",", AllDirs(d)));
                }
            });
        }

        private static void LogTests()
        {
            Run("Undo log CSV: round-trips paths with commas and quotes", () =>
            {
                var d = NewFolder(); var log = Path.Combine(d, "log.csv");
                var l = new UndoLog { Root = d };
                var special = "Images, copy";
                l.CreatedFolders.Add(Path.Combine(d, special));
                l.Moves.Add(new MoveRecord(Path.Combine(d, "a,b 'c'.jpg"), Path.Combine(d, special, "a,b 'c'.jpg")));
                l.Write(log);
                Assert(File.ReadAllText(log).StartsWith("kind,path_a,path_b"));
                var back = UndoLog.Read(log);
                Assert(back != null && back.Root == d && back.Moves[0].From == l.Moves[0].From && back.Moves[0].To == l.Moves[0].To && back.CreatedFolders[0] == l.CreatedFolders[0]);
            });
            Run("Undo log: unicode names, and writing again replaces the old log", () =>
            {
                var d = NewFolder(); var log = Path.Combine(d, "log.csv");
                var l = new UndoLog { Root = d }; l.Moves.Add(new MoveRecord(Path.Combine(d, "été 写真.jpg"), Path.Combine(d, "Images", "été 写真.jpg"))); l.Write(log);
                Assert(UndoLog.Read(log).Moves[0].From.EndsWith("été 写真.jpg"));
                var l2 = new UndoLog { Root = d }; l2.Moves.Add(new MoveRecord(Path.Combine(d, "x.pdf"), Path.Combine(d, "PDFs", "x.pdf"))); l2.Write(log);
                Assert(UndoLog.Read(log).Moves.Count == 1 && UndoLog.Read(log).Moves[0].From.EndsWith("x.pdf") && !File.Exists(log + ".tmp"));
            });
            Run("Undo log that points outside its root, is damaged, or is missing is refused", () =>
            {
                var d = NewFolder(); var log = Path.Combine(d, "log.csv");
                File.WriteAllText(log, "kind,path_a,path_b\n\"root\",\"" + d + "\",\"\"\n\"move\",\"C:\\Windows\\x.dll\",\"" + Path.Combine(d, "x.dll") + "\"\n");
                Assert(UndoLog.Read(log) == null);
                File.WriteAllText(log, "kind,path_a,path_b\n\"root\",\"" + d + "\",\"\"\n\"move\",\"" + Path.Combine(d, "..", "up.txt") + "\",\"" + Path.Combine(d, "x") + "\"\n");
                Assert(UndoLog.Read(log) == null);
                File.WriteAllText(log, "garbage"); Assert(UndoLog.Read(log) == null);
                File.WriteAllText(log, "kind,path_a,path_b\n\"move\",\"a\",\"b\"\n"); Assert(UndoLog.Read(log) == null);
                File.WriteAllText(log, "kind,path_a,path_b\n\"root\",\"" + d + "\n"); Assert(UndoLog.Read(log) == null);
                Assert(UndoLog.Read(Path.Combine(d, "missing.csv")) == null);
            });
            Run("Real run log is a readable CSV with one move line per file", () =>
            {
                var d = NewFolder(); Make(d, "a.jpg"); Make(d, "b.pdf"); var log = LogPath();
                Mover.Apply(PlanFor(d), log, CancellationToken.None);
                var lines = File.ReadAllLines(log);
                Assert(lines[0] == "kind,path_a,path_b" && lines.Count(l => l.StartsWith("\"move\"")) == 2 && lines.Count(l => l.StartsWith("\"folder\"")) == 2 && lines.Count(l => l.StartsWith("\"root\"")) == 1);
            });
        }

        private static void SampleTests()
        {
            Run("Sample data: plans without touching the disk and shows every kind of status", () =>
            {
                var p = Planner.Build(Samples.Scan(), new PlanOptions { Now = Samples.Now }, Samples.Reader);
                var statuses = p.Items.Select(i => i.Status).Distinct().ToList();
                foreach (var st in new[] { ItemStatus.Move, ItemStatus.MoveRenamed, ItemStatus.SkipHidden, ItemStatus.SkipShortcut, ItemStatus.SkipUnfinished, ItemStatus.SkipRecent, ItemStatus.SkipInUse })
                    Assert(statuses.Contains(st), st.ToString());
                Assert(p.Items.All(i => i.File.FullPath.StartsWith(@"C:\Sample\")));
            });
        }

        // ───────────────────────── tiny runner ─────────────────────────

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string detail = "") { if (!condition) throw new Exception("assertion failed " + detail); }
    }
}
