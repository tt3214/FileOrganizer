using System;
using FileOrganizer.UI;
using WUH.Shared;

namespace FileOrganizer
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("File Organizer", () => new MainForm(args));
    }
}
