// "Copy to clipboard" window: sortable thumbnails of the resized pictures

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace VrcResizer
{
    enum ClipboardSort { Newest, Oldest, Modified, Portrait, Landscape, Largest }

    class ClipboardForm : Form
    {
        const int PageSize = 40;
        const int Thumb = 200;

        class SmoothListView : ListView
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

            public SmoothListView() { DoubleBuffered = true; }

            // LVM_SETICONSPACING: place thumbnails closer together than the Windows default
            public void SetSpacing(int x, int y) { SendMessage(Handle, 0x1035, IntPtr.Zero, (IntPtr)((y << 16) | x)); }
        }

        class Picture { public string Path; public DateTime Date, Modified; public long Size; public bool Portrait; }

        // Same order as ClipboardSort
        static string[] SortNames { get { return new[]
        {
            L.T("Newest first"), L.T("Oldest first"), L.T("Recently modified"), L.T("Portrait first"), L.T("Landscape first"), L.T("Largest file first")
        }; } }

        static readonly string[] Exts = { ".png", ".jpg", ".jpeg" };
        static readonly Regex NameDate = new Regex(@"(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.\d{3})");

        readonly Func<string> getTarget;
        readonly Action<string> onCopied;
        readonly ComboBox cbSort;
        ClipboardSort sort;
        readonly SmoothListView list;
        readonly Button btnCopy, btnMore;
        readonly Label lblStatus;
        ImageList images;
        List<Picture> pictures = new List<Picture>();
        volatile int token;      // invalidates running thumbnail loads
        int searchToken;         // invalidates a running search

        public ClipboardForm(Func<string> getTarget, Action<string> onCopied, ClipboardSort sort, Action<ClipboardSort> onSortChanged)
        {
            this.getTarget = getTarget;
            this.onCopied = onCopied;
            this.sort = sort;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = L.T("Copy picture to clipboard");
            Font = new Font(L.FontName, 9f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(960, 640);
            MinimumSize = new Size(520, 400);
            KeyPreview = true;

            list = new SmoothListView
            {
                Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false, HideSelection = false,
                BorderStyle = BorderStyle.None, ShowItemToolTips = true
            };
            list.ItemActivate += (s, e) => CopySelected(); // double-click or Enter
            list.SelectedIndexChanged += (s, e) => btnCopy.Enabled = list.SelectedItems.Count > 0;

            btnCopy = new Button { Text = L.T("Copy"), AutoSize = true, Padding = new Padding(8, 2, 8, 2), UseVisualStyleBackColor = true, Enabled = false };
            btnMore = new Button { Text = L.T("Show more"), AutoSize = true, Padding = new Padding(8, 2, 8, 2), UseVisualStyleBackColor = true, Enabled = false };
            lblStatus = new Label { AutoSize = true, Margin = new Padding(12, 10, 3, 3) };
            btnCopy.Click += (s, e) => CopySelected();
            btnMore.Click += (s, e) => ShowMore();

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
            bar.Controls.AddRange(new Control[] { btnCopy, btnMore, lblStatus });
            cbSort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
            cbSort.Items.AddRange(SortNames);
            cbSort.SelectedIndex = (int)sort;
            cbSort.SelectedIndexChanged += (s, e) =>
            {
                this.sort = (ClipboardSort)cbSort.SelectedIndex;
                onSortChanged(this.sort);
                Rebuild();
            };
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 4) };
            top.Controls.Add(new Label { Text = L.T("Sort by:"), AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            top.Controls.Add(cbSort);

            Controls.Add(list);
            Controls.Add(top);
            Controls.Add(bar);
            ResumeLayout(false);
            PerformLayout();

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.F5) Reload();
                else if (e.Control && e.KeyCode == Keys.C) { CopySelected(); e.Handled = true; }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                token++;
                list.LargeImageList = null;
                if (images != null) images.Dispose();
            }
            base.Dispose(disposing);
        }

        void Ui(Action action)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); } catch (InvalidOperationException) { }
        }

        // VRChat puts the capture time in the name, which stays correct even after editing
        internal static DateTime TakenAt(string path, DateTime fallback)
        {
            var m = NameDate.Match(System.IO.Path.GetFileName(path));
            DateTime d;
            return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd_HH-mm-ss.fff",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : fallback;
        }

        public void Reload()
        {
            int t = ++searchToken;
            string target = getTarget();
            lblStatus.Text = L.T("Searching…");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var found = new List<Picture>();
                string error = null;
                try
                {
                    var dir = new DirectoryInfo(target);
                    if (dir.Exists)
                        found = dir.EnumerateFiles("*", SearchOption.AllDirectories)
                            .Where(f => Exts.Contains(f.Extension.ToLowerInvariant()))
                            .Select(f => new Picture
                            {
                                Path = f.FullName, Date = TakenAt(f.Name, f.LastWriteTime), Modified = f.LastWriteTime,
                                Size = f.Length, Portrait = IsPortrait(f.FullName)
                            }).ToList();
                }
                catch (Exception ex) { error = ex.Message; }
                Ui(() =>
                {
                    if (t != searchToken) return;
                    pictures = found;
                    Rebuild();
                    if (error != null) lblStatus.Text = L.T("Can't read the target folder: {0}", error);
                });
            });
        }

        // Rebuild the list in the selected order
        void Rebuild()
        {
            token++; // discard thumbnails still loading for the old order
            pictures = Sorted(pictures, sort);
            list.Items.Clear();
            list.LargeImageList = null;
            if (images != null) images.Dispose();
            images = new ImageList { ImageSize = new Size(Thumb, Thumb), ColorDepth = ColorDepth.Depth32Bit };
            images.Images.Add(new Bitmap(Thumb, Thumb)); // placeholder until the thumbnail is loaded
            list.LargeImageList = images;
            list.SetSpacing(Thumb + 20, Thumb + list.Font.Height + 28);
            ShowMore();
            if (list.Items.Count > 0)
            {
                list.Items[0].Selected = true;
                list.Items[0].Focused = true;
                list.Focus();
            }
        }

        // Ties are always sorted newest first
        static List<Picture> Sorted(List<Picture> p, ClipboardSort sort)
        {
            var newest = p.OrderByDescending(x => x.Date);
            switch (sort)
            {
                case ClipboardSort.Oldest: return p.OrderBy(x => x.Date).ToList();
                case ClipboardSort.Modified: return newest.OrderByDescending(x => x.Modified).ToList();
                case ClipboardSort.Portrait: return newest.OrderByDescending(x => x.Portrait).ToList();
                case ClipboardSort.Landscape: return newest.OrderBy(x => x.Portrait).ToList();
                case ClipboardSort.Largest: return newest.OrderByDescending(x => x.Size).ToList();
                default: return newest.ToList();
            }
        }

        // Orientation from the name (…_1080x1920), otherwise from the file header
        static bool IsPortrait(string path)
        {
            var m = Worker.SizeSuffix.Match(System.IO.Path.GetFileNameWithoutExtension(path));
            if (m.Success) return int.Parse(m.Groups[2].Value) > int.Parse(m.Groups[1].Value);
            try { Size s = Worker.ReadSize(path); return s.Height > s.Width; } catch { return false; }
        }

        internal void ShowMore()
        {
            int t = token;
            var page = pictures.Skip(list.Items.Count).Take(PageSize).ToList();
            var items = page.Select(p => new ListViewItem(p.Date.ToString("G"), 0)
            {
                Tag = p.Path, ToolTipText = System.IO.Path.GetFileName(p.Path)
            }).ToArray();
            list.BeginUpdate();
            list.Items.AddRange(items);
            list.EndUpdate();
            btnMore.Enabled = list.Items.Count < pictures.Count;
            lblStatus.Text = pictures.Count == 0 ? L.T("No resized pictures yet.")
                : L.T("{0} of {1} pictures. Double-click to copy.", list.Items.Count, pictures.Count);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                for (int i = 0; i < page.Count; i++)
                {
                    if (t != token) return;
                    Bitmap thumb;
                    try { thumb = MakeThumb(page[i].Path); } catch { continue; }
                    var item = items[i];
                    Ui(() =>
                    {
                        if (t == token)
                        {
                            images.Images.Add(thumb);
                            item.ImageIndex = images.Images.Count - 1;
                        }
                        thumb.Dispose();
                    });
                }
            });
        }

        static Bitmap MakeThumb(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var img = Image.FromStream(fs, false, false))
            {
                double f = Math.Min((double)Thumb / img.Width, (double)Thumb / img.Height);
                int w = Math.Max(1, (int)(img.Width * f)), h = Math.Max(1, (int)(img.Height * f));
                var bmp = new Bitmap(Thumb, Thumb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(img, (Thumb - w) / 2, (Thumb - h) / 2, w, h);
                }
                return bmp;
            }
        }

        void CopySelected()
        {
            if (list.SelectedItems.Count == 0) return;
            string path = (string)list.SelectedItems[0].Tag;
            try { CopyImage(path); }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("The picture couldn't be copied:\n{0}", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            onCopied(path);
            Close();
        }

        // Copies only the image itself (as bitmap and PNG), without embedded info such as the world name
        internal static void CopyImage(string path)
        {
            using (var source = new MemoryStream(File.ReadAllBytes(path)))
            using (var img = Image.FromStream(source))
            using (var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb))
            using (var png = new MemoryStream())
            {
                using (var g = Graphics.FromImage(bmp)) g.DrawImage(img, 0, 0, img.Width, img.Height);
                bmp.Save(png, ImageFormat.Png);
                var data = new DataObject();
                data.SetData("PNG", false, png);
                data.SetData(DataFormats.Bitmap, true, bmp);
                Clipboard.SetDataObject(data, true, 10, 100); // stays available after the app exits
            }
        }
    }
}
