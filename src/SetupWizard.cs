// Setup wizard for the first start (also available from the settings)

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace VrcResizer
{
    // Finds the folder where VRChat saves its photos
    static class VrcFolder
    {
        public static string Default
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "VRChat"); }
        }

        static string ConfigPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "AppData", "LocalLow", "VRChat", "VRChat", "config.json");
            }
        }

        public static string Detect()
        {
            try { if (File.Exists(ConfigPath)) return FromConfig(File.ReadAllText(ConfigPath)) ?? Default; }
            catch { }
            return Default;
        }

        // Custom folder from the VRChat config ("picture_output_folder"), otherwise null
        internal static string FromConfig(string json)
        {
            var m = Regex.Match(json, "\"picture_output_folder\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return null;
            try
            {
                string path = Regex.Unescape(m.Groups[1].Value).Trim();
                return path.Length > 0 && Path.IsPathRooted(path) ? Path.GetFullPath(path) : null;
            }
            catch { return null; }
        }
    }

    class SetupWizard : Form
    {
        const string AppTitle = "VRC Screenshot Resizer";
        const int AllDays = 36500;

        static string[] Titles { get { return new[] { L.T("Where are your screenshots?"), L.T("Where should the resized pictures go?"), L.T("Almost done") }; } }

        readonly Settings original;
        readonly bool firstRun;
        readonly Panel[] pages;
        readonly Label lblTitle, lblStep;
        readonly Button btnBack, btnNext, btnCancel;
        readonly System.Windows.Forms.Timer countTimer;
        int page, countToken;
        bool targetEdited, settingTarget;
        List<DateTime> found; // modification times of the existing screenshots, null = still counting

        TextBox txtSource, txtTarget;
        Label lblFound, lblDays;
        SizePicker size;
        NumericUpDown numDays;
        ComboBox cbLanguage;
        RadioButton rbPng, rbJpg, rbNew, rbDays, rbAll;
        CheckBox cbKeep, cbAutostart;

        // Shows the wizard; returns the saved settings, or null if cancelled.
        // When the language changes, the window is reopened in the new language.
        public static Settings Run(Settings settings, bool firstRun, Icon icon, Action<SetupWizard> onOpen)
        {
            while (true)
            {
                using (var w = new SetupWizard(settings, firstRun) { Icon = icon })
                {
                    onOpen(w);
                    var result = w.ShowDialog();
                    if (result == DialogResult.OK) return w.Result;
                    if (result != DialogResult.Retry) return null;
                    settings = settings.Clone();
                    settings.Source = Clean(w.txtSource);
                    settings.Language = L.Codes[w.cbLanguage.SelectedIndex];
                    L.Set(settings.Language);
                }
            }
        }

        // Result if the dialog ends with OK
        public Settings Result { get; private set; }

        public SetupWizard(Settings current, bool firstRun)
        {
            original = current;
            this.firstRun = firstRun;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = L.T("{0} - Setup", AppTitle);
            Font = new Font(L.FontName, 9f);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(620, 400);

            var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = SystemColors.Window };
            lblTitle = new Label { AutoSize = true, Location = new Point(20, 12), Font = new Font(L.FontName, 14f, FontStyle.Bold), ForeColor = SystemColors.WindowText };
            lblStep = new Label { AutoSize = true, Location = new Point(22, 45), ForeColor = SystemColors.GrayText };
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblStep);
            cbLanguage = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, Location = new Point(500, 24) };
            cbLanguage.Items.AddRange(L.Names);
            cbLanguage.SelectedIndex = Array.IndexOf(L.Codes, L.Code);
            cbLanguage.SelectionChangeCommitted += (s, e) =>
            {
                if (L.Codes[cbLanguage.SelectedIndex] != L.Code) { DialogResult = DialogResult.Retry; Close(); }
            };
            header.Controls.Add(cbLanguage);

            btnBack = MakeButton(L.T("Back"));
            btnNext = MakeButton(L.T("Next"));
            btnCancel = MakeButton(L.T("Cancel"));
            btnBack.Click += (s, e) => ShowPage(page - 1);
            btnNext.Click += (s, e) => Next();
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            AcceptButton = btnNext;
            CancelButton = btnCancel;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 10) };
            buttons.Controls.AddRange(new Control[] { btnCancel, btnNext, btnBack });

            pages = new[] { SourcePage(), TargetPage(), OptionsPage() };
            var body = new Panel { Dock = DockStyle.Fill };
            body.Controls.AddRange(pages);
            Controls.Add(body);
            Controls.Add(header);
            Controls.Add(buttons);
            ResumeLayout(false);
            PerformLayout();

            countTimer = new System.Windows.Forms.Timer { Interval = 400 };
            countTimer.Tick += (s, e) => { countTimer.Stop(); CountPictures(); };
            LoadValues();
            ShowPage(0);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            CountPictures();
            Activate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { countToken++; if (countTimer != null) countTimer.Dispose(); }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ Pages
        static Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2), UseVisualStyleBackColor = true };
        }

        static Label MakeText(string text, int top)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(3, top, 3, 6) };
        }

        static Control Row(int indent, params Control[] controls)
        {
            var p = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(indent, 0, 0, 0) };
            foreach (var c in controls) c.Anchor = AnchorStyles.Left;
            p.Controls.AddRange(controls);
            return p;
        }

        static Panel Page(params Control[] rows)
        {
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20, 12, 20, 0), Visible = false };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < rows.Length; i++) { g.RowStyles.Add(new RowStyle(SizeType.AutoSize)); g.Controls.Add(rows[i], 0, i); }
            g.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // the rest stays empty
            g.RowCount = rows.Length + 1;
            return g;
        }

        Control FolderRow(TextBox box, string description)
        {
            var g = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0) };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            var browse = MakeButton(L.T("Browse…"));
            browse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { Description = description, SelectedPath = box.Text, ShowNewFolderButton = true })
                    if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.SelectedPath;
            };
            g.Controls.Add(box, 0, 0);
            g.Controls.Add(browse, 1, 0);
            return g;
        }

        Panel SourcePage()
        {
            txtSource = new TextBox();
            lblFound = MakeText("", 6);
            txtSource.TextChanged += (s, e) =>
            {
                SuggestTarget();
                countToken++;
                found = null;
                lblFound.Text = "";
                UpdateCounts();
                if (countTimer != null) { countTimer.Stop(); countTimer.Start(); }
            };
            return Page(
                MakeText(L.T("This program watches your VRChat photo folder and automatically makes a smaller copy of every new screenshot. Your originals are never changed."), 3),
                MakeText(L.T("VRChat probably saves your photos here. Subfolders are included:"), 10),
                FolderRow(txtSource, L.T("Folder where VRChat saves its screenshots")),
                lblFound);
        }

        Panel TargetPage()
        {
            txtTarget = new TextBox();
            txtTarget.TextChanged += (s, e) => { if (!settingTarget) targetEdited = true; };
            size = new SizePicker();
            size.ValueChanged += (s, e) => SuggestTarget();
            rbPng = new RadioButton { Text = L.T("PNG (lossless)"), AutoSize = true };
            rbJpg = new RadioButton { Text = L.T("JPG (smaller files, e.g. for sharing)"), AutoSize = true };
            cbKeep = new CheckBox { Text = L.T("Use the same monthly folders as the originals"), AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            return Page(
                MakeText(L.T("The resized pictures are saved in this folder:"), 3),
                FolderRow(txtTarget, L.T("Folder for the resized pictures")),
                cbKeep,
                MakeText(L.T("Resolution (portrait pictures are handled automatically):"), 12),
                size,
                MakeText(L.T("Format:"), 10),
                Row(0, rbPng, rbJpg));
        }

        Panel OptionsPage()
        {
            rbNew = new RadioButton { AutoSize = true };
            rbDays = new RadioButton { AutoSize = true };
            rbAll = new RadioButton { AutoSize = true };
            rbNew.Text = L.T("Only new screenshots from now on");
            rbDays.Text = L.T("Also existing ones from the last");
            lblDays = new Label { AutoSize = true };
            lblDays.Click += (s, e) => rbDays.Checked = true;
            numDays = new NumericUpDown { Minimum = 1, Maximum = AllDays, Value = 30, Width = 70 };
            numDays.ValueChanged += (s, e) => { UpdateCounts(); rbDays.Checked = true; };
            cbAutostart = new CheckBox { Text = L.T("Start with Windows (recommended)"), AutoSize = true, Margin = new Padding(3, 3, 3, 3) };

            // Radio buttons need the same container to deselect each other
            var g = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            foreach (var c in new Control[] { rbNew, rbDays, rbAll, numDays, lblDays }) c.Anchor = AnchorStyles.Left;
            g.Controls.Add(rbNew, 0, 0);
            g.Controls.Add(rbDays, 0, 1);
            g.Controls.Add(numDays, 1, 1);
            g.Controls.Add(lblDays, 2, 1);
            g.Controls.Add(rbAll, 0, 2);
            g.SetColumnSpan(rbNew, 3);
            g.SetColumnSpan(rbAll, 3);
            return Page(
                MakeText(L.T("Which screenshots should be resized?"), 3),
                g,
                MakeText(L.T("Program start:"), 12),
                cbAutostart,
                MakeText(L.T("The program runs in the background. Look for the camera icon on the right side of the taskbar, possibly behind the ^ arrow. Right-click it to reach all features and settings."), 14));
        }

        // ------------------------------------------------------------ Values
        void LoadValues()
        {
            targetEdited = !firstRun;
            size.Value = original.ShortSide;
            txtSource.Text = original.Source;
            if (!firstRun) txtTarget.Text = original.Target;
            rbPng.Checked = original.Format != "jpg";
            rbJpg.Checked = original.Format == "jpg";
            cbKeep.Checked = original.KeepFolders;
            cbAutostart.Checked = firstRun || TrayApp.IsAutostart();
            if (!firstRun && original.CatchUpDays > 0) numDays.Value = Math.Min(numDays.Maximum, original.CatchUpDays);
            if (firstRun || original.StartDate != DateTime.MinValue || original.CatchUpDays == 0) rbNew.Checked = true;
            else if (original.CatchUpDays >= AllDays) rbAll.Checked = true;
            else rbDays.Checked = true;
            UpdateCounts();
        }

        // Keep the target folder in sync until it is edited by hand
        void SuggestTarget()
        {
            if (targetEdited || txtTarget == null || txtSource == null) return;
            string s = Clean(txtSource).TrimEnd('\\');
            settingTarget = true;
            // A drive root ("D:") has no sibling folder
            txtTarget.Text = s.Length == 0 ? "" : s.EndsWith(":") ? s + "\\VRChat_" + size.Value + "p" : s + "_" + size.Value + "p";
            settingTarget = false;
        }

        static string Clean(TextBox box) { return box.Text.Trim().Trim('"'); }

        void CountPictures()
        {
            int t = ++countToken;
            string folder = Clean(txtSource);
            lblFound.Text = L.T("Checking folder…");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<DateTime> dates = null;
                try
                {
                    if (Path.IsPathRooted(folder) && Directory.Exists(folder))
                        dates = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
                            .Where(f => Worker.IsPicture(f.Name)).TakeWhile(f => t == countToken).Select(f => f.LastWriteTime).ToList();
                }
                catch { dates = new List<DateTime>(); }
                try
                {
                    if (!IsHandleCreated || IsDisposed) return;
                    BeginInvoke((Action)(() =>
                    {
                        if (t != countToken) return;
                        found = dates;
                        lblFound.Text = dates == null
                            ? L.T("This folder doesn't exist yet. That's fine if you haven't taken a photo in VRChat so far - otherwise please choose the right folder.")
                            : dates.Count == 0 ? L.T("The folder exists but doesn't contain any pictures yet.")
                            : L.T("✓  {0} picture(s) found.", dates.Count);
                        UpdateCounts();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        void UpdateCounts()
        {
            if (rbDays == null) return;
            DateTime cutoff = DateTime.Now.AddDays(-(double)numDays.Value);
            lblDays.Text = L.T("days") + (found == null ? "" : " (" + found.Count(d => d >= cutoff) + ")");
            rbAll.Text = L.T("All existing ones") + (found == null ? "" : " (" + found.Count + ")");
        }

        // ------------------------------------------------------------ Flow
        void ShowPage(int index)
        {
            page = index;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
            lblTitle.Text = Titles[index];
            lblStep.Text = L.T("Step {0} of {1}", index + 1, pages.Length);
            btnBack.Enabled = index > 0;
            if (index > 0) cbLanguage.Visible = false; // reopening the window later would lose what was entered
            btnNext.Text = index == pages.Length - 1 ? L.T("Finish") : L.T("Next");
        }

        // Error message for the current page, otherwise null
        internal string CheckPage()
        {
            string source = Clean(txtSource), target = Clean(txtTarget);
            if (page == 0)
            {
                try
                {
                    if (source.Length == 0 || !Path.IsPathRooted(source)) return L.T("Please enter a full folder path.");
                    Path.GetFullPath(source);
                    return null;
                }
                catch (Exception ex) { return L.T("Invalid folder path: {0}", ex.Message); }
            }
            return SettingsForm.Validate(source, target);
        }

        void Next()
        {
            string problem = CheckPage();
            if (problem == null && page == 1)
            {
                try { Directory.CreateDirectory(Clean(txtTarget)); }
                catch (Exception ex) { problem = L.T("The target folder can't be created:\n{0}", ex.Message); }
            }
            if (problem != null)
            {
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (page < pages.Length - 1) ShowPage(page + 1);
            else Finish();
        }

        void Finish()
        {
            var s = original.Clone();
            s.Source = Clean(txtSource);
            s.Target = Clean(txtTarget);
            s.ShortSide = size.Value;
            s.Format = rbJpg.Checked ? "jpg" : "png";
            s.KeepFolders = cbKeep.Checked;
            if (rbNew.Checked)
            {
                // Skip older pictures, but still catch up on anything missed from now on
                if (s.StartDate == DateTime.MinValue) s.StartDate = DateTime.Now;
                if (firstRun || s.CatchUpDays == 0) s.CatchUpDays = 30;
            }
            else
            {
                s.StartDate = DateTime.MinValue;
                s.CatchUpDays = rbAll.Checked ? AllDays : (int)numDays.Value;
            }
            try { s.Save(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("The settings couldn't be saved:\n{0}", ex.Message) + "\n\n" +
                    L.T("Please put the program in a folder you can write to, e.g. your Documents folder."),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            try { if (cbAutostart.Checked != TrayApp.IsAutostart()) TrayApp.SetAutostart(cbAutostart.Checked); }
            catch (Exception ex) { MessageBox.Show(this, L.T("Starting with Windows couldn't be changed:\n{0}", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            Result = s;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
