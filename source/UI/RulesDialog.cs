using System;
using System.Drawing;
using System.Windows.Forms;
using FileOrganizer.Core;
using WUH.Shared;

namespace FileOrganizer.UI
{
    /// <summary>Edits the extension to folder table as plain text lines ("jpg = Images"), saved to rules.txt.</summary>
    public sealed class RulesDialog : Form
    {
        private readonly TextBox _text;
        private readonly Label _error;
        private readonly string _savePath;
        private readonly Theme _theme;

        /// <summary>The rules that were saved, or null when cancelled.</summary>
        public TypeRules Result { get; private set; }

        public RulesDialog(Theme theme, float scale, Icon icon, TypeRules current, string savePath)
        {
            _savePath = savePath;
            _theme = theme;
            Func<int, int> s = px => (int)Math.Round(px * scale);
            Text = "Edit type rules";
            Icon = icon;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = theme.Background;
            ForeColor = theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(s(560), s(520));

            var intro = new Label
            {
                Text = "Each line says which folder a file type goes into: extension = folder. Files with any other extension go to \"Other\". Lines starting with # are notes.",
                Location = new Point(s(16), s(14)), Size = new Size(s(528), s(46)), ForeColor = theme.MutedText, UseMnemonic = false,
            };
            _text = new TextBox
            {
                Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, WordWrap = false,
                Font = new Font("Consolas", 10f), Location = new Point(s(16), s(64)), Size = new Size(s(528), s(340)),
                BackColor = theme.InputBackground, ForeColor = theme.Text, BorderStyle = BorderStyle.FixedSingle,
                Text = current.ToText().Replace("\r\n", "\n").Replace("\n", "\r\n"), AccessibleName = "Type rules, one per line",
            };
            _error = new Label { Location = new Point(s(16), s(412)), Size = new Size(s(528), s(44)), ForeColor = theme.Error, UseMnemonic = false };

            var save = Button(theme, s, "Save", true, 90, 16 + 528 - 90);
            var cancel = Button(theme, s, "Cancel", false, 90, 16 + 528 - 90 - 98);
            var reset = Button(theme, s, "Reset to defaults", false, 150, 16);
            save.Click += (o, e) => Save();
            cancel.Click += (o, e) => { DialogResult = DialogResult.Cancel; Close(); };
            reset.Click += (o, e) => { _text.Text = TypeRules.Defaults().ToText().Replace("\r\n", "\n").Replace("\n", "\r\n"); _error.ForeColor = theme.MutedText; _error.Text = "Defaults loaded. Select Save to keep them."; };
            Controls.AddRange(new Control[] { intro, _text, _error, save, cancel, reset });
            AcceptButton = null;
            CancelButton = cancel;
            Load += (o, e) => theme.ApplyTitleBar(Handle);
        }

        private static Button Button(Theme theme, Func<int, int> s, string text, bool primary, int width, int x)
        {
            var b = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, Size = new Size(s(width), s(34)), Location = new Point(s(x), s(466)),
                BackColor = primary ? theme.Primary : theme.Surface, ForeColor = primary ? theme.OnPrimary : theme.Text,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand,
            };
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = theme.Border;
            return b;
        }

        private void Save()
        {
            if (!TypeRules.TryParse(_text.Text, out var rules, out var error)) { _error.ForeColor = _theme.Error; _error.Text = error; return; }
            _error.ForeColor = _theme.Error;
            if (rules.Map.Count == 0) { _error.Text = "Add at least one rule, or use Reset to defaults."; return; }
            var problem = rules.Save(_savePath);
            if (problem != null) { _error.Text = problem; return; }
            Result = rules;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
