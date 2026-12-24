# File Organizer

Sorts the files in a folder (for example Downloads or Desktop) into tidy sub-folders, with a preview of every move before anything happens.
Part of Windows Utility Hub. One small `.exe`, no administrator rights, no network access.

## What it does
Choose a folder. The list shows each file, where it will go and a status. Three ways to organise:
- **By type**: Images, Videos, Music, Documents, Spreadsheets, Presentations, PDFs, Archives, Installers, Code, Other. The extension table is editable (**Edit type rules**), saved to `%LOCALAPPDATA%\WindowsUtilityHub\FileOrganizer\rules.txt`, with **Reset to defaults**.
- **By date**: `2026\12 December`, from the last-modified date (month names are always English).
- **By type, then date**: `Images\2026\12 December`.

Top level only by default. Tick *Include files in sub-folders* to also move files from folders below.

## Safety
- Files are moved only inside the chosen folder (same drive, so it is a rename). Nothing is deleted, copied or overwritten; a taken name becomes `name (2).ext`, also for clashes inside the same batch and files that appear after the preview.
- Skipped by default: hidden and system files, `desktop.ini`, shortcuts (`.lnk`, `.url`), unfinished downloads (`.crdownload`, `.part`, `.tmp`, `~$` files), files in use, files changed in the last N minutes (default 2), existing folders, and files already in the right folder.
- Refused folders: a drive root, Windows, Program Files, ProgramData, the user profile itself, AppData, the Users folder, start menu and the recycle bin. Desktop, Downloads, Documents and their sub-folders are allowed.
- Confirmation first. **Undo last run** moves every file back (original name and timestamps), and removes the folders the run created only if they are empty. The log is `undo-last.csv` in the same AppData folder; its paths must all lie inside the recorded folder or it is refused.
- Reading and planning run off the UI thread with Cancel. More than 100,000 files is refused.

## Layout
`source/Core` has all logic with no UI (rules, scanner, planner, mover and undo log, folder guard). `source/UI` has the window and the rules editor. `WUH_SAMPLE=1` shows made-up files, for website screenshots.

## Build and test
```powershell
cd source; dotnet build -c Release                 # bin\Release\net48\FileOrganizer.exe
cd ..\tests; dotnet run -c Release [-- <folder>]   # creates and deletes its own temp folders
```

## Download and verify
- Download `FileOrganizer.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/FileOrganizer/releases/latest).
- Check the file before running it: `(Get-FileHash .\FileOrganizer.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/file-organizer

## Licence
[MIT](LICENSE).
