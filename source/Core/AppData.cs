using System;
using System.IO;

namespace FileOrganizer.Core
{
    public static class AppData
    {
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsUtilityHub", "FileOrganizer");
        public static string RulesPath => Path.Combine(Folder, "rules.txt");
        public static string UndoPath => Path.Combine(Folder, "undo-last.csv");
    }
}
