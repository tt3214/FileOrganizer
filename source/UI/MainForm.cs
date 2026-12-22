using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FileOrganizer.Core;
using WUH.Shared;

namespace FileOrganizer.UI
{
    public sealed class MainForm : UtilityForm
    {
        private const int MaxRows = 3000;

        private readonly StatusPanel _status;
        private readonly Label _folderName, _folderInfo;
        private readonly Button _chooseFolder, _editRules, _organise, _cancel, _undo, _refresh;
        private readonly ComboBox _mode;
        private readonly CheckBox _sub;
        private readonly NumericUpDown _minutes;
        private readonly ThemedListView _list;
        private readonly ToolTip _tip = new ToolTip();
        private readonly System.Windows.Forms.Timer _debounce = new System.Windows.Forms.Timer { Interval = 300 };

        private readonly bool _sample;
        private TypeRules _rules = TypeRules.Load(AppData.RulesPath);
        private string _folder;
        private ScanResult _scan;
        private Plan _plan;
        private int _gen;
        private CancellationTokenSource _cts;
        private bool _working;     // reading the folder or building the preview
        private bool _applying;    // moving or undoing: the window must not close
        private bool _bannerActive; // keeps "Moved 42 files" visible until the user changes something

        public MainForm(string[] args) : base("File Organizer", "Sort the files in a folder such as Downloads into tidy sub-folders. You see every move before anything happens.", 940)
        {
            Subtitle.MaximumSize = new Size(ContentWidth - S(52), 0);
            _sample = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WUH_SAMPLE"));

            // ── folder row ──
            var folderRow = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Margin = new Padding(0, 0, 0, S(8)), MinimumSize = new Size(ContentWidth, 0) };
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(160)));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _chooseFolder = SecondaryButton("Choose folder…", 140);
            _chooseFolder.Margin = Padding.Empty;
            _chooseFolder.Click += (s, e) => ChooseFolder();
            var texts = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _folderName = new Label { Text = "No folder chosen", AutoSize = true, AutoEllipsis = true, MaximumSize = new Size(ContentWidth - S(520), 0), Font = new Font("Segoe UI Semibold", 9.75f), Margin = Padding.Empty, UseMnemonic = false };
            _folderInfo = new Label { Text = "Choose a folder such as Downloads or Desktop, or drag a folder onto this window.", AutoSize = true, MaximumSize = new Size(ContentWidth - S(520), 0), ForeColor = Theme.MutedText, Margin = Padding.Empty, UseMnemonic = false };
            texts.Controls.Add(_folderName);
            texts.Controls.Add(_folderInfo);
            folderRow.Controls.Add(_chooseFolder, 0, 0);
            folderRow.Controls.Add(texts, 1, 0);

            // ── options row ──
            _mode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = S(250), FlatStyle = Theme.IsDark ? FlatStyle.Flat : FlatStyle.System,
                BackColor = Theme.InputBackground, ForeColor = Theme.Text, Margin = new Padding(0, S(3), S(16), S(3)), AccessibleName = "Organise by",
            };
            _mode.Items.AddRange(new object[] { "By type (Images, PDFs, …)", "By date (2026\\12 December)", "By type, then date" });
            _mode.SelectedIndex = 0;
            _sub = Option("Include files in sub-folders");
            _sub.Margin = new Padding(0, S(6), S(16), 0);
            _sub.AccessibleName = "Include files in sub-folders";
            _minutes = new NumericUpDown
            {
                Minimum = 0, Maximum = 1440, Value = 2, Width = S(56), BackColor = Theme.InputBackground, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, S(4), S(6), 0), AccessibleName = "Skip files changed in the last this many minutes",
            };
            _editRules = SecondaryButton("Edit type rules…", 140);
            _editRules.Click += (s, e) => EditRules();
            _refresh = SecondaryButton("Refresh", 90);
            _refresh.Click += (s, e) => Recompute(true);

            var rowButtons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _editRules.Margin = new Padding(0, 0, S(8), 0);
            _refresh.Margin = Padding.Empty;
            rowButtons.Controls.Add(_editRules);
            rowButtons.Controls.Add(_refresh);
            folderRow.Controls.Add(rowButtons, 2, 0);
            Root.Controls.Add(folderRow);

            var options = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, S(6)), MaximumSize = new Size(ContentWidth, 0) };
            options.Controls.Add(new Label { Text = "Organise", AutoSize = true, Margin = new Padding(0, S(8), S(6), 0), UseMnemonic = false });
            options.Controls.Add(_mode);
            options.Controls.Add(_sub);
            options.Controls.Add(new Label { Text = "Skip files changed in the last", AutoSize = true, Margin = new Padding(0, S(8), S(6), 0), UseMnemonic = false });
            options.Controls.Add(_minutes);
            options.Controls.Add(new Label { Text = "minutes", AutoSize = true, Margin = new Padding(0, S(8), 0, 0), UseMnemonic = false });
            Root.Controls.Add(options);
            _tip.SetToolTip(_minutes, "Files changed very recently may still be downloading, so they are left alone. Use 0 to include them.");
            _tip.SetToolTip(_sub, "Also moves files that are inside folders below this one up into the new folders. Those folders are left in place, even when empty.");

            _mode.SelectedIndexChanged += (s, e) => OptionChanged(false);
            _sub.CheckedChanged += (s, e) => OptionChanged(true);
            _minutes.ValueChanged += (s, e) => { _bannerActive = false; _debounce.Stop(); _debounce.Start(); };
            _debounce.Tick += (s, e) => { _debounce.Stop(); Recompute(false); };

            // ── preview ──
            _list = new ThemedListView(Theme) { Width = ContentWidth, Height = S(300), Margin = new Padding(0, S(2), 0, 0), AccessibleName = "Preview of where each file will go" };
            _list.Columns.Add("File", S(300));
            _list.Columns.Add("Moves to", S(330));
            _list.Columns.Add("Status", S(200));
            Root.Controls.Add(_list);

            _status = NewStatusPanel();
            _status.Margin = new Padding(0, S(10), 0, S(12));
            Root.Controls.Add(_status);

            _organise = PrimaryButton("Organise", 170);
            _cancel = SecondaryButton("Cancel", 90);
            _undo = SecondaryButton("Undo last run", 130);
            _organise.Enabled = false; _undo.Enabled = false; _cancel.Enabled = false;
            _organise.Click += async (s, e) => await OrganiseAsync();
            _cancel.Click += (s, e) => { if (_cts != null) _cts.Cancel(); };
            _undo.Click += async (s, e) => await UndoAsync();
            Root.Controls.Add(ButtonRow(_organise, _undo, _cancel));
            Root.Controls.Add(FooterLabel("Version " + Version + "  ·  Files are only moved inside the folder you choose. Nothing is deleted, overwritten or uploaded."));
            AcceptButton = null;

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = !_working && !_applying && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) =>
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length == 1 && Directory.Exists(paths[0])) LoadFolder(paths[0]);
                else _status.Show(StatusKind.Warning, "Drop one folder.", "Drop the folder whose files you want to organise.");
            };
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F5 && !_working && !_applying) { Recompute(true); e.Handled = true; } };

            // ── start-up ──
            if (_sample)
            {
                _folder = Samples.FolderPath;
                Shown += (s, e) => { ActiveControl = _list; UpdateFolderLabels(); Recompute(true); };
            }
            else
            {
                Shown += (s, e) => ActiveControl = _list;
            _status.Show(StatusKind.Info, "Choose a folder to start.", "Nothing is moved until you have seen the preview and selected Organise.");
                UpdateUndoButton();
                var start = args?.FirstOrDefault(a => !a.StartsWith("--") && Directory.Exists(a));
                if (start != null) Shown += (s, e) => LoadFolder(start);
            }
        }

        // ───────────────────────── folder ─────────────────────────

        private void ChooseFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose the folder to organise, for example Downloads.", ShowNewFolderButton = false })
            {
                if (_folder != null && !_sample && Directory.Exists(_folder)) dialog.SelectedPath = _folder;
                if (dialog.ShowDialog(this) == DialogResult.OK) LoadFolder(dialog.SelectedPath);
            }
        }

        private void LoadFolder(string path)
        {
            if (_working || _applying) return;
            var why = FolderGuard.WhyProtected(path);
            if (why != null) { _status.Show(StatusKind.Warning, "That folder cannot be organised.", why); return; }
            if (!Directory.Exists(path)) { _status.Show(StatusKind.Error, "That folder could not be opened.", "It may have been removed, or you may not have permission to open it."); return; }
            _folder = Path.GetFullPath(path).TrimEnd('\\');
            _bannerActive = false;
            UpdateFolderLabels();
            Recompute(true);
        }

        private void UpdateFolderLabels()
        {
            if (_folder == null) return;
            _folderName.Text = _sample ? Samples.FolderName : (new DirectoryInfo(_folder).Name);
            _tip.SetToolTip(_folderName, _sample ? "" : _folder);
            _folderInfo.Text = _scan == null ? "Reading…"
                : Plural(_scan.Files.Count, "file") + " found" + (_sub.Checked ? " (including sub-folders)" : " at the top level") +
                  (_scan.FolderCount > 0 && !_sub.Checked ? "  ·  " + Plural(_scan.FolderCount, "folder") + " left alone" : "") +
                  (_scan.Unreadable > 0 ? "  ·  " + Plural(_scan.Unreadable, "folder") + " could not be read" : "");
        }

        // ───────────────────────── reading and preview (off the UI thread) ─────────────────────────

        private void OptionChanged(bool rescan)
        {
            
            _bannerActive = false;
            if (_scan != null || rescan) Recompute(rescan);
        }

        private PlanOptions ReadOptions() => new PlanOptions
        {
            Mode = (OrganizeMode)Math.Max(0, _mode.SelectedIndex),
            Rules = _rules,
            SkipRecentMinutes = (int)_minutes.Value,
            Now = _sample ? Samples.Now : DateTime.Now,
        };

        /// <summary>Reads the folder again (when rescan) and rebuilds the preview. A newer request cancels an older one.</summary>
        private void Recompute(bool rescan)
        {
            if (_folder == null || _applying) return;
            if (!rescan && _scan == null) return;
            if (_cts != null) _cts.Cancel();
            var cts = _cts = new CancellationTokenSource();
            var gen = ++_gen;
            var options = ReadOptions();
            var folder = _folder;
            var sub = _sub.Checked;
            var known = rescan ? null : _scan;
            SetWorking(true);
            if (rescan)
            {
                _scan = null; _plan = null;
                _status.Show(StatusKind.Info, "Reading the folder…", "You can select Cancel at any time. Nothing is changed while reading.");
            }
            Task.Run(() =>
            {
                var scan = known ?? (_sample ? Samples.Scan() : Scanner.Scan(folder, sub, cts.Token, n => PostProgress(gen, n)));
                Plan plan = null;
                if (!scan.Cancelled && !scan.TooMany) plan = Planner.Build(scan, options, _sample ? (Func<string, FolderNames>)Samples.Reader : null);
                return Tuple.Create(scan, plan);
            }).ContinueWith(t => OnUi(() =>
            {
                if (gen != _gen) return; // a newer request took over
                _cts = null;
                SetWorking(false);
                if (t.IsFaulted)
                {
                    _scan = null; _plan = null; FillList();
                    _status.Show(StatusKind.Error, "The folder could not be read.", "Something unexpected went wrong (" + (t.Exception?.GetBaseException().GetType().Name ?? "error") + "). Select Refresh to try again.");
                    return;
                }
                var scan = t.Result.Item1;
                _scan = scan; _plan = t.Result.Item2;
                UpdateFolderLabels();
                FillList();
                if (scan.Cancelled) { _scan = null; _folderInfo.Text = "Reading was cancelled."; _status.Show(StatusKind.Info, "Cancelled. Nothing was changed.", "Select Refresh to read the folder again."); return; }
                if (scan.TooMany) { _scan = null; _status.Show(StatusKind.Warning, "This folder has more than " + Scanner.MaxFiles.ToString("N0") + " files.", "That is too many to preview safely. Choose a smaller folder, or turn off Include files in sub-folders."); return; }
                if (!_bannerActive) ShowPlanStatus();
            }), TaskScheduler.Default);
        }

        private void PostProgress(int gen, int count) => OnUi(() =>
        {
            if (gen == _gen && _working && _scan == null) _status.Show(StatusKind.Info, "Reading the folder… " + count.ToString("N0") + " files so far", "You can select Cancel at any time. Nothing is changed while reading.");
        });

        private void OnUi(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        private void FillList()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            if (_plan != null)
            {
                var shown = _plan.Items.Take(MaxRows);
                foreach (var item in shown)
                {
                    var dest = item.WillMove ? item.DestFolderRelative + "\\" + item.DestName : "";
                    _list.Items.Add(new ListViewItem(new[] { item.RelativeSource, dest, item.Note }));
                }
            }
            _list.EndUpdate();
            SizeLastColumn();
            var moves = _plan?.MoveCount ?? 0;
            _organise.Text = moves > 0 ? "Organise " + Plural(moves, "file") : "Organise";
            _organise.Enabled = moves > 0 && !_working && !_applying;
        }

        private bool _sizing;
        private void SizeLastColumn()
        {
            if (_sizing) return;
            _sizing = true;
            try
            {
                var rest = _list.Columns[0].Width + _list.Columns[1].Width;
                _list.Columns[2].Width = Math.Max(S(80), _list.ClientSize.Width - rest - 1);
            }
            finally { _sizing = false; }
        }

        private void ShowPlanStatus()
        {
            if (_plan == null) return;
            var skipped = _plan.SkipCount;
            if (_plan.MoveCount == 0)
            {
                _status.Show(StatusKind.Info, _plan.Items.Count == 0 ? "There are no files to organise in this folder." : "Nothing to move.",
                    _plan.Items.Count == 0 ? "Sub-folders are left alone unless you tick Include files in sub-folders." : Plural(skipped, "file") + " skipped. Hidden, system and very recent files are left alone, and files already in the right folder stay put.");
                return;
            }
            var extra = new List<string>();
            if (_plan.RenamedCount > 0) extra.Add(Plural(_plan.RenamedCount, "file") + " will get a number like (2) because the name is taken");
            if (skipped > 0) extra.Add(Plural(skipped, "file") + " skipped");
            if (_plan.Items.Count > MaxRows) extra.Add("showing the first " + MaxRows.ToString("N0") + " rows");
            _status.Show(StatusKind.Success, "Ready: " + Plural(_plan.MoveCount, "file") + " will move into " + Plural(_plan.FolderCount, "folder") + ".",
                (extra.Count > 0 ? string.Join("  ·  ", extra) + ".  " : "") + "Nothing changes until you select Organise. You can undo it afterwards.");
        }

        private void SetWorking(bool working)
        {
            _working = working;
            _cancel.Enabled = working;
            UseWaitCursor = false;
            _chooseFolder.Enabled = !working && !_applying;
            _refresh.Enabled = !working && !_applying;
            _editRules.Enabled = !working && !_applying;
            if (working) _organise.Enabled = false;
            UpdateUndoButton();
        }

        // ───────────────────────── rules ─────────────────────────

        private void EditRules()
        {
            using (var dialog = new RulesDialog(Theme, UiScale, Icon, _rules, AppData.RulesPath))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null) return;
                _rules = dialog.Result;
                _bannerActive = false;
                Recompute(false);
            }
        }

        // ───────────────────────── organise and undo ─────────────────────────

        private async Task OrganiseAsync()
        {
            if (_plan == null || _plan.MoveCount == 0 || _working || _applying) return;
            if (_sample) { MessageBox.Show(this, "This is sample data, so nothing was moved.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var plan = _plan;
            var answer = MessageBox.Show(this,
                "Move " + Plural(plan.MoveCount, "file") + " into " + Plural(plan.FolderCount, "folder") + " inside \"" + new DirectoryInfo(plan.Root).Name + "\"?\n\n" +
                "Nothing is deleted or overwritten, and you can undo it with Undo last run." +
                (_sub.Checked ? "\n\nFiles in sub-folders will be moved out into the new folders." : "") +
                (File.Exists(AppData.UndoPath) ? "\n\nThe previous run can no longer be undone after this." : ""),
                "File Organizer", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            var cts = _cts = new CancellationTokenSource();
            SetApplying(true);
            ApplyResult result = null; Exception failure = null;
            try { result = await Task.Run(() => Mover.Apply(plan, AppData.UndoPath, cts.Token, (d, t) => PostApplyProgress(d, t))); }
            catch (Exception ex) { failure = ex; }
            _cts = null;
            SetApplying(false);
            if (IsDisposed) return;

            _bannerActive = true;
            if (failure != null)
            {
                _status.Show(StatusKind.Error, "Organising stopped unexpectedly (" + failure.GetType().Name + ").", "Select Undo last run to put back anything that was moved.");
            }
            else
            {
                var detail = new List<string>();
                if (result.Renamed > 0) detail.Add(Plural(result.Renamed, "file") + " got a number like (2) because the name was taken");
                if (result.Failed.Count > 0) detail.Add(Plural(result.Failed.Count, "file") + " could not be moved and " + (result.Failed.Count == 1 ? "was" : "were") + " left in place: " + string.Join(" ", result.Failed.Take(3)));
                if (result.LogError != null) detail.Add(result.LogError);
                detail.Add("Not what you wanted? Select Undo last run.");
                var kind = result.Failed.Count > 0 || result.LogError != null ? StatusKind.Warning : StatusKind.Success;
                _status.Show(kind, (result.Cancelled ? "Stopped: " : "Done: ") + Plural(result.Moved, "file") + " moved.", string.Join("  ·  ", detail));
            }
            UpdateUndoButton();
            _scan = null;
            Recompute(true);
        }

        private void PostApplyProgress(int done, int total) => OnUi(() =>
        {
            if (_applying) _status.Show(StatusKind.Info, "Moving files… " + done.ToString("N0") + " of " + total.ToString("N0"), "You can select Cancel; files already moved stay moved and can be undone.");
        });

        private async Task UndoAsync()
        {
            if (_working || _applying) return;
            var log = UndoLog.Read(AppData.UndoPath);
            if (log == null) { UpdateUndoButton(); return; }
            var answer = MessageBox.Show(this,
                "Put " + Plural(log.Moves.Count, "file") + " back where " + (log.Moves.Count == 1 ? "it was" : "they were") + " in \"" + new DirectoryInfo(log.Root).Name + "\"?\n\nFolders this app created are removed only if they are empty.",
                "File Organizer", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            SetApplying(true);
            UndoResult result = null; UndoLog remaining = null; Exception failure = null;
            try { result = await Task.Run(() => { var r = Mover.Undo(log, out var rem); remaining = rem; return r; }); }
            catch (Exception ex) { failure = ex; }
            SetApplying(false);
            if (IsDisposed) return;

            _bannerActive = true;
            if (failure != null) _status.Show(StatusKind.Error, "Undo stopped unexpectedly (" + failure.GetType().Name + ").", "Select Undo last run to try again.");
            else
            {
                try
                {
                    if (remaining != null) remaining.Write(AppData.UndoPath);
                    else if (File.Exists(AppData.UndoPath)) File.Delete(AppData.UndoPath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                if (result.Complete) _status.Show(StatusKind.Success, "Undone: " + Plural(result.Restored, "file") + (result.Restored == 1 ? " is" : " are") + " back in " + (result.Restored == 1 ? "its" : "their") + " old place.",
                    result.FoldersRemoved > 0 ? Plural(result.FoldersRemoved, "empty folder") + " removed." : "No folders needed removing.");
                else _status.Show(StatusKind.Warning, Plural(result.Restored, "file") + " put back; " + result.Problems.Count + " could not be.", string.Join(" ", result.Problems.Take(3)));
            }
            UpdateUndoButton();
            if (_folder != null) { _scan = null; Recompute(true); }
        }

        private void SetApplying(bool applying)
        {
            _applying = applying;
            UseWaitCursor = applying;
            _organise.Enabled = false;
            _chooseFolder.Enabled = !applying; _refresh.Enabled = !applying; _editRules.Enabled = !applying;
            _mode.Enabled = !applying; _sub.Enabled = !applying; _minutes.Enabled = !applying;
            _cancel.Enabled = applying && _cts != null;
            UpdateUndoButton();
            if (!applying) { _chooseFolder.Enabled = true; _refresh.Enabled = true; _editRules.Enabled = true; }
        }

        private void UpdateUndoButton()
        {
            var log = _sample ? null : UndoLog.Read(AppData.UndoPath);
            _undo.Enabled = log != null && !_working && !_applying;
            _tip.SetToolTip(_undo, log == null ? "Nothing to undo yet."
                : "Puts back the " + Plural(log.Moves.Count, "file") + " moved by the last run in \"" + new DirectoryInfo(log.Root).Name + "\".");
        }

        private static string Plural(int n, string word) => n.ToString("N0") + " " + word + (n == 1 ? "" : "s");

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_applying) { e.Cancel = true; return; } // never close in the middle of moving files
            if (_cts != null) _cts.Cancel();
            base.OnFormClosing(e);
        }
    }
}
