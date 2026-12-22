using System;
using System.Collections.Generic;
using System.IO;

namespace FileOrganizer.Core
{
    /// <summary>
    /// Made-up files used when the environment variable WUH_SAMPLE is set (for website screenshots, so no real
    /// file names from the PC are shown). Never touches the disk.
    /// </summary>
    public static class Samples
    {
        public const string FolderName = "Downloads";
        public const string FolderPath = @"C:\Sample\Downloads";
        public static readonly DateTime Now = new DateTime(2026, 12, 21, 10, 0, 0);

        public static ScanResult Scan()
        {
            var s = new ScanResult { Root = FolderPath, FolderCount = 2 };
            void Add(string name, long size, DateTime when, FileAttributes a = FileAttributes.Normal, bool inUse = false) =>
                s.Files.Add(new ScanFile { FullPath = FolderPath + "\\" + name, Name = name, Length = size, LastWrite = when, Attributes = a, InUse = inUse });
            Add("holiday-photo.jpg", 3_400_000, new DateTime(2026, 7, 14, 9, 30, 0));
            Add("beach-sunset.png", 2_100_000, new DateTime(2026, 7, 14, 18, 2, 0));
            Add("invoice-2026-11.pdf", 180_000, new DateTime(2026, 11, 30, 16, 45, 0));
            Add("invoice-2026-12.pdf", 176_000, new DateTime(2026, 12, 3, 8, 10, 0));
            Add("budget-2027.xlsx", 64_000, new DateTime(2026, 12, 1, 12, 0, 0));
            Add("team-meeting.pptx", 5_200_000, new DateTime(2026, 10, 9, 14, 20, 0));
            Add("family-video.mp4", 220_000_000, new DateTime(2026, 8, 2, 20, 0, 0));
            Add("podcast-episode-12.mp3", 41_000_000, new DateTime(2026, 9, 18, 7, 30, 0));
            Add("project-backup.zip", 88_000_000, new DateTime(2026, 11, 2, 11, 0, 0));
            Add("setup-tool.exe", 12_000_000, new DateTime(2026, 12, 15, 19, 25, 0));
            Add("notes.txt", 2_100, new DateTime(2026, 12, 18, 9, 5, 0));
            Add("script.py", 3_900, new DateTime(2026, 12, 19, 15, 0, 0));
            Add("mystery-file.dat", 9_000, new DateTime(2026, 6, 6, 6, 6, 0));
            Add("invoice-2026-10.pdf", 175_000, new DateTime(2026, 10, 30, 10, 0, 0));
            Add("movie-trailer.mp4.part", 30_000_000, new DateTime(2026, 12, 21, 9, 59, 0));
            Add("new-download.zip", 4_000_000, new DateTime(2026, 12, 21, 9, 59, 30));
            Add("Work Chat.lnk", 1_100, new DateTime(2026, 5, 1, 10, 0, 0));
            Add("desktop.ini", 282, new DateTime(2026, 1, 3, 10, 0, 0), FileAttributes.Hidden | FileAttributes.System);
            Add("open-report.docx", 28_000, new DateTime(2026, 12, 20, 10, 0, 0), FileAttributes.Normal, true);
            return s;
        }

        /// <summary>One file with the same name is already in PDFs, so it shows the rename.</summary>
        public static FolderNames Reader(string folder)
        {
            var n = new FolderNames();
            if (string.Equals(folder, FolderPath + "\\PDFs", StringComparison.OrdinalIgnoreCase)) n.Files.Add("invoice-2026-11.pdf");
            return n;
        }
    }
}
