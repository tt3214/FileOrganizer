# File Organizer: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-22 |

## Automated tests
`cd tests; dotnet run -c Release`: 101 passed, 0 failed (also run by `tools/Build-Release.ps1`). All file tests use temp folders the test creates and deletes.
- Classification table (about 35 file names incl. upper case, `.tar.gz`, dotfiles, no extension), rules text round trip, custom rules, 10 invalid rule lines, rules file save/load/fallback.
- Date folders for all 12 months, year edges, and identical results under German, Arabic, Thai, Japanese and Persian cultures; destination per mode.
- Folder guard: drive roots, Windows, System32, Program Files (x86), ProgramData, profile, Users folder, AppData, recycle bin, start menu, `..` tricks; Desktop, Downloads, Documents and sub-folders allowed.
- Planner: clashes with existing files, in the same batch, case-only differences; skip rules (hidden, system, desktop.ini, shortcuts, unfinished, recent with 0/2/15 minutes, in use by an open handle, already in place, file named like a needed folder, too-long path); sub-folder option; planning changes nothing on disk.
- Scan: hidden folders skipped, limit stops at the maximum, cancel, missing folder.
- Apply and Undo on real temp folders: by type, type-then-date, date with sub-folders, 600 files in 3 modes. After Undo every file has identical content, modified and created time and the folder snapshot is identical; empty created folders removed, non-empty or pre-existing kept; locked file skipped and reported; source deleted after preview; destination file appearing after preview is not overwritten; cancel mid-run then undo; undo when a file was removed or its old place is taken; second run finds nothing; file count and bytes unchanged.
- Undo log CSV: quotes, commas, unicode, rewrite, and rejection of paths outside the root, damaged or missing logs.

## Real app (release exe, 2026-12-22)
- [x] Starts with sample data; polled `Process.Responding` every 100 ms for 6 s: never "Not responding"; CPU idle afterwards (0 ms in the last 3 s); about 45 MB.
- [x] Light and dark screenshots with sample data reviewed.

## Not tested
- [ ] Clicking through the real window: Choose folder dialog, Organise confirmation, Undo button, rules editor dialog, drag and drop (code exists, not exercised by hand or by tests). The core they call is covered by the automated tests.
- [ ] Very large folders (the 100,000 limit is tested with a small limit only), network drives, OneDrive placeholder files, long paths on disk.
- [ ] A real Downloads folder with files being downloaded.
- [ ] Windows 10. High DPI (150 % and above). Screen readers. Keyboard-only walk-through.
