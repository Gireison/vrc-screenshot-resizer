// Settings window: tab 1 = settings, tab 2 = recreate deleted copies

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace VrcResizer
{
    class SettingsForm : Form
    {
        const string AppTitle = "VRC Screenshot Resizer";

        readonly Settings original;
        readonly Func<Worker> getWorker;
        readonly Action<Settings> onSave;
        readonly Action onWizard;
        readonly bool autostartBefore;

        TabControl tabs;

        // Tab 1
        TextBox txtSource, txtTarget;
        SizePicker size;
        NumericUpDown numQuality, numDays;
        ComboBox cbLanguage;
        RadioButton rbPng, rbJpg;
        CheckBox cbKeep, cbNotify, cbLog, cbAutostart;
        Label lblQuality;

        // Tab 2
        ListView list;
        CheckBox cbOnlyDeleted;
        Button btnAll, btnRefresh, btnRecreate;
        Label lblStatus;
        PictureBox preview;
        System.Windows.Forms.Timer pollTimer, previewTimer;
        List<MissingPicture> missing = new List<MissingPicture>();
        readonly HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly object previewLock = new object();
        volatile int previewToken;
        int searchToken, recreated;
        bool filling, searching;

        public SettingsForm(Settings current, Func<Worker> getWorker, Action<Settings> onSave, Action onWizard = null)
        {
            original = current;
            this.getWorker = getWorker;
            this.onSave = onSave;
            this.onWizard = onWizard;
            autostartBefore = TrayApp.IsAutostart();

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = AppTitle;
            Font = new Font(L.FontName, 9f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(820, 575);
            MinimumSize = new Size(700, 560);
            MaximizeBox = true;

            tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 5) };
            var page1 = new TabPage(L.T("Settings")) { UseVisualStyleBackColor = true, Padding = new Padding(12) };
            var page2 = new TabPage(L.T("Recreate deleted copies")) { UseVisualStyleBackColor = true, Padding = new Padding(12) };
            page1.Controls.Add(BuildSettingsPage());
            page2.Controls.Add(BuildRecreatePage());
            tabs.TabPages.Add(page1);
            tabs.TabPages.Add(page2);
            Controls.Add(tabs);
            ResumeLayout(false);
            PerformLayout();

            LoadValues();

            tabs.SelectedIndexChanged += (s, e) => { if (tabs.SelectedIndex == 1) RefreshMissing(); };
            pollTimer = new System.Windows.Forms.Timer { Interval = 700 };
            pollTimer.Tick += (s, e) => CheckRequested();
            previewTimer = new System.Windows.Forms.Timer { Interval = 250 };
            previewTimer.Tick += (s, e) => { previewTimer.Stop(); LoadPreview(); };
        }

        public void ShowTab(int index) { tabs.SelectedIndex = index; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                previewToken++;
                if (pollTimer != null) pollTimer.Dispose();
                if (previewTimer != null) previewTimer.Dispose();
                if (preview != null && preview.Image != null) preview.Image.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ Tab 1: Settings
        static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 6) };
        }

        static Label Heading(string text)
        {
            return new Label { Text = text, AutoSize = true, Font = new Font(L.FontName, 10f, FontStyle.Bold), Margin = new Padding(3, 12, 3, 4) };
        }

        static CheckBox Check(string text)
        {
            return new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3, 4, 3, 4) };
        }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var p = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
            foreach (var c in controls) c.Anchor = AnchorStyles.Left;
            p.Controls.AddRange(controls);
            return p;
        }

        static Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2), UseVisualStyleBackColor = true };
        }

        Control BuildSettingsPage()
        {
            var g = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            txtSource = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            txtTarget = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            var btnSource = MakeButton(L.T("Browse…"));
            var btnTarget = MakeButton(L.T("Browse…"));
            btnSource.Click += (s, e) => Browse(txtSource, L.T("Folder where VRChat saves its screenshots"));
            btnTarget.Click += (s, e) => Browse(txtTarget, L.T("Folder for the resized pictures"));

            size = new SizePicker();
            cbLanguage = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
            cbLanguage.Items.Add(L.T("Automatic (Windows language)"));
            cbLanguage.Items.AddRange(L.Names);
            numQuality = new NumericUpDown { Minimum = 1, Maximum = 100, Width = 60 };
            numDays = new NumericUpDown { Minimum = 0, Maximum = 36500, Width = 75 };
            rbPng = new RadioButton { Text = L.T("PNG (lossless)"), AutoSize = true };
            rbJpg = new RadioButton { Text = L.T("JPG (smaller)"), AutoSize = true };
            lblQuality = new Label { Text = L.T("Quality:"), AutoSize = true, Margin = new Padding(18, 0, 3, 0) };
            rbJpg.CheckedChanged += (s, e) => { numQuality.Enabled = lblQuality.Enabled = rbJpg.Checked; };

            cbKeep = Check(L.T("Keep the monthly subfolders"));
            cbNotify = Check(L.T("Notify me about every finished picture"));
            cbLog = Check(L.T("Write a log file"));
            cbAutostart = Check(L.T("Start with Windows"));

            int r = 0;
            Action<Control> wide = c => { g.Controls.Add(c, 0, r); g.SetColumnSpan(c, 3); r++; };

            wide(Heading(L.T("Folders")));
            g.Controls.Add(Caption(L.T("Screenshots:")), 0, r); g.Controls.Add(txtSource, 1, r); g.Controls.Add(btnSource, 2, r++);
            g.Controls.Add(Caption(L.T("Target:")), 0, r); g.Controls.Add(txtTarget, 1, r); g.Controls.Add(btnTarget, 2, r++);
            wide(cbKeep);

            wide(Heading(L.T("Pictures")));
            g.Controls.Add(Caption(L.T("Resolution:")), 0, r);
            g.Controls.Add(size, 1, r); g.SetColumnSpan(size, 2); r++;
            g.Controls.Add(Caption(L.T("Format:")), 0, r);
            var format = Row(rbPng, rbJpg, lblQuality, numQuality);
            g.Controls.Add(format, 1, r); g.SetColumnSpan(format, 2); r++;
            g.Controls.Add(Caption(L.T("Catch up:")), 0, r);
            var days = Row(numDays, new Label { Text = L.T("days back, looking for missing pictures  (0 = off)"), AutoSize = true });
            g.Controls.Add(days, 1, r); g.SetColumnSpan(days, 2); r++;

            wide(Heading(L.T("Program")));
            g.Controls.Add(Caption(L.T("Language:")), 0, r); var lang = Row(cbLanguage); g.Controls.Add(lang, 1, r); g.SetColumnSpan(lang, 2); r++;
            wide(cbAutostart);
            wide(cbNotify);
            wide(cbLog);
            wide(new Label
            {
                Text = L.T("Note: After changing the target folder, resolution or format, pictures from the catch-up period are created again. Existing files are kept."),
                AutoSize = true, MaximumSize = new Size(740, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 10, 3, 2)
            });
            wide(new Label
            {
                Text = L.T("Resized copies are kept when you delete an original."),
                AutoSize = true, MaximumSize = new Size(740, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 2, 3, 6)
            });

            var btnSave = MakeButton(L.T("Save"));
            var btnCancel = MakeButton(L.T("Cancel"));
            btnSave.Click += (s, e) => SaveValues();
            btnCancel.Click += (s, e) => Close();
            CancelButton = btnCancel;

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.Add(btnCancel);
            buttons.Controls.Add(btnSave);
            if (onWizard != null)
            {
                var btnWizard = MakeButton(L.T("Setup wizard…"));
                btnWizard.Click += (s, e) => { Close(); onWizard(); };
                buttons.Controls.Add(btnWizard);
            }

            var host = new Panel { Dock = DockStyle.Fill };
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scroll.Controls.Add(g);
            host.Controls.Add(scroll);
            host.Controls.Add(buttons);
            return host;
        }

        static decimal Clamp(NumericUpDown n, int v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

        void LoadValues()
        {
            txtSource.Text = original.Source;
            txtTarget.Text = original.Target;
            size.Value = original.ShortSide;
            cbLanguage.SelectedIndex = Array.IndexOf(L.Codes, original.Language) + 1; // 0 = automatic
            numQuality.Value = Clamp(numQuality, original.JpegQuality);
            numDays.Value = Clamp(numDays, original.CatchUpDays);
            rbPng.Checked = original.Format != "jpg";
            rbJpg.Checked = original.Format == "jpg";
            numQuality.Enabled = lblQuality.Enabled = rbJpg.Checked;
            cbKeep.Checked = original.KeepFolders;
            cbNotify.Checked = original.NotifyEach;
            cbLog.Checked = original.WriteLog;
            cbAutostart.Checked = autostartBefore;
        }

        void Browse(TextBox box, string description)
        {
            using (var dlg = new FolderBrowserDialog { Description = description, SelectedPath = box.Text, ShowNewFolderButton = true })
                if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.SelectedPath;
        }

        // Checks the folders; returns null if everything is fine
        internal static string Validate(string source, string target)
        {
            if (source.Length == 0 || target.Length == 0) return L.T("Please enter both folders.");
            string problem = Worker.CheckFolders(source, target);
            if (problem != null) return problem;
            if (!Path.IsPathRooted(source) || !Path.IsPathRooted(target)) return L.T("Please enter full paths, e.g. D:\\Pictures\\VRChat.");
            return null;
        }

        internal void SaveValues()
        {
            string source = txtSource.Text.Trim().Trim('"'), target = txtTarget.Text.Trim().Trim('"');
            string problem = Validate(source, target);
            if (problem != null)
            {
                MessageBox.Show(this, problem, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var s = original.Clone();
            s.Source = source;
            s.Target = target;
            s.ShortSide = size.Value;
            s.Language = cbLanguage.SelectedIndex == 0 ? "auto" : L.Codes[cbLanguage.SelectedIndex - 1];
            s.JpegQuality = (int)numQuality.Value;
            // Whoever changes the period also wants the older pictures within it
            if (s.CatchUpDays != (int)numDays.Value) s.StartDate = DateTime.MinValue;
            s.CatchUpDays = (int)numDays.Value;
            s.Format = rbJpg.Checked ? "jpg" : "png";
            s.KeepFolders = cbKeep.Checked;
            s.NotifyEach = cbNotify.Checked;
            s.WriteLog = cbLog.Checked;
            try
            {
                s.Save();
                if (cbAutostart.Checked != autostartBefore) TrayApp.SetAutostart(cbAutostart.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("The settings couldn't be saved:\n{0}", ex.Message), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            onSave(s);
            Close();
        }

        // ------------------------------------------------------------ Tab 2: Recreate
        Control BuildRecreatePage()
        {
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var info = new Label
            {
                Text = L.T("Originals whose resized copy is missing. Tick the ones to resize again; double-click opens the original."),
                AutoSize = true, Margin = new Padding(3, 3, 3, 8)
            };
            g.Controls.Add(info, 0, 0);
            g.SetColumnSpan(info, 2);

            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true,
                HideSelection = false, MultiSelect = false
            };
            list.Columns.Add(L.T("File"), 285);
            list.Columns.Add(L.T("Status"), 130);
            list.ItemChecked += (s, e) =>
            {
                if (filling) return;
                var path = (string)e.Item.Tag;
                if (e.Item.Checked) selected.Add(path); else selected.Remove(path);
                UpdateRecreateUi();
            };
            list.SelectedIndexChanged += (s, e) => { previewToken++; previewTimer.Stop(); previewTimer.Start(); };
            list.MouseDoubleClick += (s, e) =>
            {
                var hit = list.HitTest(e.Location);
                if (hit.Item == null) return;
                hit.Item.Checked = !hit.Item.Checked; // double-click toggles the check mark -> undo that
                try { Process.Start((string)hit.Item.Tag); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, AppTitle); }
            };
            list.Resize += (s, e) => FitColumns();
            g.Controls.Add(list, 0, 1);

            preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = SystemColors.ControlLight, Margin = new Padding(9, 3, 3, 3) };
            g.Controls.Add(preview, 1, 1);

            lblStatus = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 6) };
            g.Controls.Add(lblStatus, 0, 2);
            g.SetColumnSpan(lblStatus, 2);

            btnRecreate = MakeButton(L.T("Resize selected again"));
            btnAll = MakeButton(L.T("Select all"));
            btnRefresh = MakeButton(L.T("Refresh"));
            cbOnlyDeleted = Check(L.T("Show deleted only"));
            cbOnlyDeleted.Margin = new Padding(12, 6, 3, 3);
            btnRecreate.Click += (s, e) => RecreateSelected();
            btnAll.Click += (s, e) => ToggleAll();
            btnRefresh.Click += (s, e) => RefreshMissing();
            cbOnlyDeleted.CheckedChanged += (s, e) => FillList();
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            buttons.Controls.AddRange(new Control[] { btnRecreate, btnAll, btnRefresh, cbOnlyDeleted });
            g.Controls.Add(buttons, 0, 3);
            g.SetColumnSpan(buttons, 2);
            return g;
        }

        void FitColumns()
        {
            if (list.Columns.Count < 2) return;
            int second = Math.Max(120, list.Font.Height * 10);
            list.Columns[1].Width = second;
            list.Columns[0].Width = Math.Max(120, list.ClientSize.Width - second - 4);
        }

        internal void RefreshMissing()
        {
            var w = getWorker();
            int token = ++searchToken;
            searching = true;
            UpdateRecreateUi();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<MissingPicture> result;
                try { result = w.FindMissing(); } catch { result = new List<MissingPicture>(); }
                Ui(() =>
                {
                    if (token != searchToken) return;
                    searching = false;
                    missing = result;
                    var paths = new HashSet<string>(result.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
                    selected.IntersectWith(paths);
                    FillList();
                });
            });
        }

        void Ui(Action action)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); } catch (InvalidOperationException) { }
        }

        IEnumerable<MissingPicture> Visibles() { return missing.Where(x => !cbOnlyDeleted.Checked || x.Deleted); }

        void FillList()
        {
            filling = true;
            list.BeginUpdate();
            list.Items.Clear();
            // Hidden pictures must not stay selected unnoticed
            selected.IntersectWith(Visibles().Select(x => x.Path).ToList());
            list.Items.AddRange(Visibles().Select(x =>
            {
                var item = new ListViewItem(Path.GetFileName(x.Path)) { Tag = x.Path, Checked = selected.Contains(x.Path) };
                item.SubItems.Add(requested.Contains(x.Path) ? L.T("creating…") : x.Deleted ? L.T("deleted") : L.T("never created"));
                return item;
            }).ToArray());
            list.EndUpdate();
            filling = false;
            FitColumns();
            previewToken++;
            SetPreview(null);
            UpdateRecreateUi();
        }

        void UpdateRecreateUi()
        {
            btnRecreate.Enabled = selected.Count > 0 && !searching;
            btnRecreate.Text = selected.Count > 0 ? L.T("Resize selected again ({0})", selected.Count) : L.T("Resize selected again");
            btnAll.Enabled = list.Items.Count > 0;
            btnAll.Text = list.Items.Count > 0 && selected.Count >= list.Items.Count ? L.T("Clear selection") : L.T("Select all");

            var w = getWorker();
            string text;
            if (searching) text = L.T("Searching…");
            else if (w.ConfigError != null) text = w.ConfigError;
            else if (w.SourceMissing) text = L.T("Screenshot folder not found.");
            else if (requested.Count > 0) text = L.T(w.Paused ? "{0} picture(s) waiting - the app is paused, please resume it in the tray menu." : "Creating {0} picture(s)…", requested.Count);
            else if (recreated > 0) text = L.T("{0} picture(s) resized again. {1} still missing.", recreated, list.Items.Count);
            else text = list.Items.Count == 0 ? L.T("No pictures are missing.") : L.T("{0} picture(s) without a resized version.", list.Items.Count);
            lblStatus.Text = text;
        }

        internal void ToggleAll()
        {
            bool check = selected.Count < list.Items.Count;
            filling = true;
            list.BeginUpdate();
            foreach (ListViewItem i in list.Items)
            {
                i.Checked = check;
                if (check) selected.Add((string)i.Tag); else selected.Remove((string)i.Tag);
            }
            list.EndUpdate();
            filling = false;
            UpdateRecreateUi();
        }

        internal void RecreateSelected()
        {
            var paths = selected.ToList();
            if (paths.Count == 0) return;
            if (requested.Count == 0) recreated = 0;
            getWorker().Recreate(paths);
            foreach (var p in paths) requested.Add(p);
            selected.Clear();
            FillList();
            pollTimer.Start();
        }

        void CheckRequested()
        {
            var w = getWorker();
            var done = requested.Where(p => w.HasOutput(p)).ToList();
            // No longer queued but still no result -> failed
            var gone = requested.Where(p => !w.IsPending(p) && !w.HasOutput(p)).ToList();
            foreach (var p in done.Concat(gone)) requested.Remove(p);
            if (done.Count > 0 || gone.Count > 0)
            {
                recreated += done.Count;
                var set = new HashSet<string>(done, StringComparer.OrdinalIgnoreCase);
                missing.RemoveAll(x => set.Contains(x.Path));
                FillList();
            }
            else UpdateRecreateUi();
            if (requested.Count == 0) pollTimer.Stop();
        }

        // ---------- Preview
        void SetPreview(Image img)
        {
            var old = preview.Image;
            preview.Image = img;
            if (old != null) old.Dispose();
        }

        void LoadPreview()
        {
            int token = previewToken;
            if (list.SelectedItems.Count == 0) { SetPreview(null); return; }
            string path = (string)list.SelectedItems[0].Tag;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Bitmap small = null;
                lock (previewLock) // decode only one 8K picture at a time
                {
                    if (token != previewToken) return;
                    try
                    {
                        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var img = Image.FromStream(fs, false, false))
                        {
                            double f = Math.Min(1.0, 600.0 / Math.Max(img.Width, img.Height));
                            small = new Bitmap(Math.Max(1, (int)(img.Width * f)), Math.Max(1, (int)(img.Height * f)));
                            using (var g = Graphics.FromImage(small))
                            {
                                g.InterpolationMode = InterpolationMode.Bilinear;
                                g.DrawImage(img, 0, 0, small.Width, small.Height);
                            }
                        }
                    }
                    catch { if (small != null) small.Dispose(); small = null; }
                }
                Ui(() =>
                {
                    if (token == previewToken) SetPreview(small);
                    else if (small != null) small.Dispose();
                });
            });
        }
    }
}
