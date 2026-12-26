// VRC Screenshot Resizer - tray app
// Watches the VRChat screenshot folder and saves a smaller copy of every new picture
// (portrait or landscape, detected automatically) in the target folder.
// Build: build.cmd (uses the .NET Framework compiler that ships with Windows)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("VRC Screenshot Resizer")]
[assembly: System.Reflection.AssemblyProduct("VRC Screenshot Resizer")]
[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 gireison, MIT License")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]

namespace VrcResizer
{
    // ------------------------------------------------------------------ Settings
    class Settings
    {
        public string Source = VrcFolder.Default;
        public string Target = VrcFolder.Default + "_1080p";
        public int ShortSide = 1080;
        public string Format = "png";
        public int JpegQuality = 92;
        public bool KeepFolders = true;
        public int CatchUpDays = 30;
        // Don't resize older originals automatically (MinValue = no limit)
        public DateTime StartDate = DateTime.MinValue;
        public bool NotifyEach = false;
        public bool WriteLog = true;
        public ClipboardSort ClipboardSort = ClipboardSort.Newest;
        public string Language = "auto";

        const string DateFormat = "yyyy-MM-dd HH:mm:ss";

        public static string AppDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        public static string FilePath { get { return Path.Combine(AppDir, "VRCScreenshotResizer.ini"); } }

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        // Does the change affect processing (and not just notifications or the log)?
        public bool NeedsRestart(Settings o)
        {
            return Source != o.Source || Target != o.Target || ShortSide != o.ShortSide || Format != o.Format
                || StartDate != o.StartDate || JpegQuality != o.JpegQuality || KeepFolders != o.KeepFolders || CatchUpDays != o.CatchUpDays;
        }

        static bool ParseBool(string v) { v = v.ToLowerInvariant(); return v == "1" || v == "true" || v == "ja" || v == "yes"; }

        public static Settings Load(out bool existed)
        {
            var s = new Settings();
            existed = File.Exists(FilePath);
            if (!existed) return s;
            foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim().ToLowerInvariant();
                string v = line.Substring(i + 1).Trim().Trim('"');
                int n;
                switch (k)
                {
                    case "source": if (v.Length > 0) s.Source = v; break;
                    case "target": if (v.Length > 0) s.Target = v; break;
                    case "shortside": if (int.TryParse(v, out n) && n > 0) s.ShortSide = n; break;
                    case "format": s.Format = (v.ToLowerInvariant() == "jpg" || v.ToLowerInvariant() == "jpeg") ? "jpg" : "png"; break;
                    case "jpegquality": if (int.TryParse(v, out n) && n >= 1 && n <= 100) s.JpegQuality = n; break;
                    case "keepfolders": s.KeepFolders = ParseBool(v); break;
                    case "catchupdays": if (int.TryParse(v, out n) && n >= 0) s.CatchUpDays = n; break;
                    case "notifyeach": s.NotifyEach = ParseBool(v); break;
                    case "writelog": s.WriteLog = ParseBool(v); break;
                    case "language": s.Language = L.IsKnown(v) ? v.ToLowerInvariant() : "auto"; break;
                    case "startdate":
                        DateTime sd;
                        if (DateTime.TryParseExact(v, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out sd)) s.StartDate = sd;
                        break;
                    case "clipboardsort":
                        ClipboardSort cs;
                        if (Enum.TryParse(v, true, out cs) && Enum.IsDefined(typeof(ClipboardSort), cs)) s.ClipboardSort = cs;
                        break;
                }
            }
            return s;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# VRC Screenshot Resizer - settings");
            sb.AppendLine("# Easiest to change via \"Settings...\" in the tray menu. Restart the app after editing this file by hand.");
            sb.AppendLine();
            sb.AppendLine("# Folder where VRChat saves its screenshots (subfolders are included)");
            sb.AppendLine("Source=" + Source);
            sb.AppendLine("# Folder for the resized pictures");
            sb.AppendLine("Target=" + Target);
            sb.AppendLine("# Short side in pixels (1080 -> 1920x1080 or 1080x1920)");
            sb.AppendLine("ShortSide=" + ShortSide);
            sb.AppendLine("# png or jpg");
            sb.AppendLine("Format=" + Format);
            sb.AppendLine("JpegQuality=" + JpegQuality);
            sb.AppendLine("# true = keep the monthly subfolders, false = everything in one folder");
            sb.AppendLine("KeepFolders=" + (KeepFolders ? "true" : "false"));
            sb.AppendLine("# Automatically create missing pictures of the last X days (0 = off)");
            sb.AppendLine("CatchUpDays=" + CatchUpDays);
            sb.AppendLine("# Skip pictures from before this time (empty = no limit)");
            sb.AppendLine("StartDate=" + (StartDate == DateTime.MinValue ? "" : StartDate.ToString(DateFormat, CultureInfo.InvariantCulture)));
            sb.AppendLine("# Notification for every finished picture");
            sb.AppendLine("NotifyEach=" + (NotifyEach ? "true" : "false"));
            sb.AppendLine("# Write VRCScreenshotResizer.log next to the exe");
            sb.AppendLine("WriteLog=" + (WriteLog ? "true" : "false"));
            sb.AppendLine("# Sort order of the clipboard window: Newest, Oldest, Modified, Portrait, Landscape, Largest");
            sb.AppendLine("ClipboardSort=" + ClipboardSort);
            sb.AppendLine("# auto, " + string.Join(", ", L.Codes));
            sb.AppendLine("Language=" + Language);
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(true));
        }
    }

    // ------------------------------------------------------------------ Log
    static class Log
    {
        public static string FilePath = Path.Combine(Settings.AppDir, "VRCScreenshotResizer.log");
        public static volatile bool Enabled = true;
        public static readonly ConcurrentQueue<KeyValuePair<string, string>> Ui = new ConcurrentQueue<KeyValuePair<string, string>>();
        static readonly object sync = new object();

        public static void Rotate()
        {
            try
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                {
                    string old = FilePath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
            }
            catch { }
        }

        public static void Write(string level, string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + level.PadRight(5) + msg;
            if (Enabled) lock (sync)
            {
                try { File.AppendAllText(FilePath, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
            }
            Ui.Enqueue(new KeyValuePair<string, string>(level, msg));
        }
    }

    // ------------------------------------------------------------------ History
    // Permanently remembers which outputs were created before, so that resized pictures
    // deleted by the user don't come back on their own.
    // Stored locally (not next to the exe) so a synced program folder isn't uploaded all the time.
    static class History
    {
        static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VRCScreenshotResizer", "history.txt");
        static readonly HashSet<string> items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // State (size + modification time) of the original the output was created from
        static readonly Dictionary<string, string> stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly object sync = new object();
        static bool warned;

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        // "output" or "output<tab>original<tab>state" (the last entry wins)
                        int tab = line.LastIndexOf('\t');
                        if (tab > 0) stamps[line.Substring(0, tab)] = line.Substring(tab + 1);
                        else if (line.Length > 0) items.Add(line);
                    }
            }
            catch (Exception ex) { Log.Write("WARN", L.T("Can't read the history: {0}", ex.Message)); }
        }

        public static bool Contains(string key) { lock (sync) return items.Contains(key); }

        public static void Add(IEnumerable<string> keys)
        {
            lock (sync)
            {
                Append(keys.Where(k => items.Add(k)).ToList());
            }
        }

        public static string StampKey(string output, string source) { return output + "\t" + source; }

        // null if the state is unknown
        public static string GetStamp(string stampKey)
        {
            string v;
            lock (sync) return stamps.TryGetValue(stampKey, out v) ? v : null;
        }

        public static void SetStamps(IEnumerable<KeyValuePair<string, string>> values)
        {
            lock (sync)
            {
                var lines = new List<string>();
                foreach (var kv in values)
                {
                    string old;
                    if (stamps.TryGetValue(kv.Key, out old) && old == kv.Value) continue;
                    stamps[kv.Key] = kv.Value;
                    lines.Add(kv.Key + "\t" + kv.Value);
                }
                Append(lines);
            }
        }

        static void Append(List<string> lines)
        {
            if (lines.Count == 0) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.AppendAllLines(FilePath, lines, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                if (!warned) Log.Write("WARN", L.T("Can't save the history: {0}", ex.Message));
                warned = true;
            }
        }
    }

    // ------------------------------------------------------------------ PNG text data
    static class PngText
    {
        const int HeaderEnd = 33; // signature (8) + IHDR (25)

        static bool IsPng(byte[] d)
        {
            return d.Length > HeaderEnd && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47;
        }

        // Copies embedded texts (world name etc. from VRChat/VRCX) unchanged from the original
        public static byte[] CopyText(byte[] source, byte[] target)
        {
            if (!IsPng(source) || !IsPng(target)) return target;
            using (var ms = new MemoryStream())
            {
                ms.Write(target, 0, HeaderEnd);
                long pos = 8;
                while (pos + 12 <= source.Length)
                {
                    int p = (int)pos;
                    long len = ((long)source[p] << 24) | ((long)source[p + 1] << 16) | ((long)source[p + 2] << 8) | source[p + 3];
                    long total = len + 12; // length + type + data + CRC
                    if (pos + total > source.Length) break;
                    string type = Encoding.ASCII.GetString(source, p + 4, 4);
                    if (type == "tEXt" || type == "zTXt" || type == "iTXt") ms.Write(source, p, (int)total);
                    if (type == "IEND") break;
                    pos += total;
                }
                ms.Write(target, HeaderEnd, target.Length - HeaderEnd);
                return ms.ToArray();
            }
        }
    }

    // ------------------------------------------------------------------ Background processing
    class MissingPicture { public string Path; public DateTime Date; public bool Deleted; }

    class Worker
    {
        // Returns an error message if the folders don't work together, otherwise null
        public static string CheckFolders(string source, string target)
        {
            try
            {
                string s = Path.GetFullPath(source).TrimEnd('\\') + "\\";
                string t = Path.GetFullPath(target).TrimEnd('\\') + "\\";
                if (string.Equals(s, t, StringComparison.OrdinalIgnoreCase))
                    return L.T("The screenshot folder and the target folder are the same. Please choose a different target folder.");
                if (s.StartsWith(t, StringComparison.OrdinalIgnoreCase))
                    return L.T("The screenshot folder is inside the target folder. Please choose a different target folder.");
                return null;
            }
            catch (Exception ex) { return L.T("Invalid folder path: {0}", ex.Message); }
        }

        class Entry { public DateTime First; public long LastSize = -1; public DateTime LastChange; public string LastError; }

        static readonly string[] Exts = { ".png", ".jpg", ".jpeg" };

        readonly Settings cfg;
        readonly string src, dst;
        readonly ConcurrentDictionary<string, Entry> pending = new ConcurrentDictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Originals processed in this session with their state (size + modification time)
        readonly ConcurrentDictionary<string, string> stamps = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        FileSystemWatcher fsw;
        Thread thread;
        volatile bool running, rescanRequested = true, ignoreHistory, resetWatcher;
        bool fullScan = true; // at startup, also check folders where files were only modified

        public readonly string ConfigError;

        public volatile bool Paused;
        public volatile bool SourceMissing;
        public int Processed;
        public int PendingCount { get { return pending.Count; } }

        public Worker(Settings s)
        {
            cfg = s;
            ConfigError = CheckFolders(s.Source, s.Target);
            if (ConfigError != null) return;
            src =Path.GetFullPath(s.Source).TrimEnd('\\');
            dst = Path.GetFullPath(s.Target).TrimEnd('\\');
        }

        public void Start()
        {
            if (ConfigError != null) { Log.Write("ERR", ConfigError); return; }
            running = true;
            // Low priority so VRChat comes first
            thread = new Thread(Loop) { IsBackground = true, Name = "Resizer", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            if (thread != null) thread.Join(10000);
            DisposeWatcher();
        }

        public void RequestRescan()
        {
            lock (failed) failed.Clear();
            ignoreHistory = true; // explicitly requested: also recreate deleted pictures
            rescanRequested = true;
        }

        void Loop()
        {
            Log.Write("INFO", L.T("Started. Source: {0}  Target: {1}  ({2}p, {3})", src, dst, cfg.ShortSide, cfg.Format));
            DateTime lastScan = DateTime.MinValue;
            RenameOldOutputs();
            while (running)
            {
                try
                {
                    if (!Directory.Exists(src))
                    {
                        if (!SourceMissing) Log.Write("WARN", L.T("Screenshot folder not found: {0} - waiting for it.", src));
                        SourceMissing = true;
                        DisposeWatcher();
                        Thread.Sleep(3000);
                        continue;
                    }
                    if (SourceMissing) { Log.Write("INFO", L.T("Screenshot folder is now available.")); SourceMissing = false; rescanRequested = true; fullScan = true; }

                    if (resetWatcher) { resetWatcher = false; DisposeWatcher(); }
                    if (fsw == null) CreateWatcher();

                    // Look for missing pictures regularly (in case an event was lost)
                    if (rescanRequested || (DateTime.Now - lastScan).TotalSeconds >= 60)
                    {
                        rescanRequested = false;
                        lastScan = DateTime.Now;
                        Scan();
                    }

                    if (!Paused) ProcessPending();
                }
                catch (Exception ex)
                {
                    Log.Write("ERR", L.T("Internal error: {0}", ex.Message));
                    Thread.Sleep(2000);
                }
                Thread.Sleep(500);
            }
            Log.Write("INFO", L.T("Stopped."));
        }

        void CreateWatcher()
        {
            var w = new FileSystemWatcher(src);
            w.IncludeSubdirectories = true;
            w.InternalBufferSize = 65536;
            w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size;
            w.Created += (s, e) => Enqueue(e.FullPath);
            w.Renamed += (s, e) => Enqueue(e.FullPath);
            // Original changed later (e.g. VRCX adds info, picture rotated) -> resize again
            w.Changed += (s, e) => EnqueueIfChanged(e.FullPath);
            w.Error += (s, e) =>
            {
                Log.Write("WARN", L.T("Folder watching was interrupted ({0}), restarting.", e.GetException().Message));
                resetWatcher = true;
                rescanRequested = true;
            };
            w.EnableRaisingEvents = true;
            fsw = w;
        }

        void DisposeWatcher()
        {
            var w = fsw;
            fsw = null;
            if (w != null) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        }

        internal static bool IsPicture(string path)
        {
            return Array.IndexOf(Exts, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        bool IsCandidate(string path)
        {
            if (!IsPicture(path)) return false;
            // If the target is inside the source folder: ignore our own output
            if (path.StartsWith(dst + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        void Enqueue(string path)
        {
            if (!IsCandidate(path)) return;
            pending.TryAdd(path, new Entry { First = DateTime.Now, LastChange = DateTime.Now });
        }

        static string Stamp(string path)
        {
            try { var fi = new FileInfo(path); return fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; }
            catch { return ""; }
        }

        void EnqueueIfChanged(string path)
        {
            string old;
            if (stamps.TryGetValue(path, out old) && old != Stamp(path)) Enqueue(path);
        }

        // "VRChat_2026-12-05_22-43-35.831_7680x4320" -> resolution at the end of the name (max. 5 digits per side)
        internal static readonly Regex SizeSuffix = new Regex(@"_([1-9][0-9]{0,4})x([1-9][0-9]{0,4})$", RegexOptions.Compiled);

        // Read the size from the file header (without decoding the picture)
        internal static Size ReadSize(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var img = Image.FromStream(fs, false, false)) return img.Size;
        }

        // If an original was rotated later, the target still contains the version in the old
        // orientation. Removes only that outdated output of ours - never an original.
        // w/h = actual size of the original.
        void DeleteRotatedLeftover(string path, int w, int h)
        {
            string baseName = Path.GetFileNameWithoutExtension(path);
            var m = SizeSuffix.Match(baseName);
            if (!m.Success || w == h) return;
            string current = OutputPath(path, w, h), stale = OutputPath(path, h, w);
            if (!File.Exists(current) || !File.Exists(stale)) return;

            // Does the other orientation belong to an original of its own? Then keep it.
            string twin = Path.Combine(Path.GetDirectoryName(path),
                baseName.Substring(0, m.Index) + "_" + m.Groups[2].Value + "x" + m.Groups[1].Value);
            if (Exts.Any(x => File.Exists(twin + x))) return;

            try
            {
                int sw, sh;
                ScaledSize(h, w, out sw, out sh);
                if (ReadSize(stale) != new Size(sw, sh)) return; // not ours
                File.Delete(stale);
                Log.Write("INFO", L.T("Removed outdated version (original was rotated): {0}", Path.GetFileName(stale)));
            }
            catch (Exception ex) { Log.Write("INFO", L.T("Outdated version not removed: {0}: {1}", Path.GetFileName(stale), ex.Message)); }
        }

        void ScaledSize(int w, int h, out int nw, out int nh)
        {
            double scale = Math.Min(1.0, (double)cfg.ShortSide / Math.Min(w, h));
            nw = Math.Max(1, (int)Math.Round(w * scale));
            nh = Math.Max(1, (int)Math.Round(h * scale));
        }

        // Output path; the resolution in the name is replaced by the new one.
        // Without w/h, the original size is taken from the file name.
        string OutputPath(string path, int w = 0, int h = 0)
        {
            string baseName = Path.GetFileNameWithoutExtension(path);
            var m = SizeSuffix.Match(baseName);
            if (m.Success)
            {
                if (w <= 0 || h <= 0) { w = int.Parse(m.Groups[1].Value); h = int.Parse(m.Groups[2].Value); }
                int nw, nh;
                ScaledSize(w, h, out nw, out nh);
                baseName = baseName.Substring(0, m.Index) + "_" + nw + "x" + nh;
            }
            string name = baseName + "." + cfg.Format;
            if (!cfg.KeepFolders) return Path.Combine(dst, name);
            string dir = Path.GetDirectoryName(path);
            string rel = dir.Length > src.Length ? dir.Substring(src.Length).TrimStart('\\') : "";
            return Path.Combine(Path.Combine(dst, rel), name);
        }

        // Outputs of early versions still had the original resolution in their name (…_7680x4320.png):
        // rename them to the actual resolution.
        void RenameOldOutputs()
        {
            if (!Directory.Exists(dst)) return;
            int n = 0;
            try
            {
                foreach (var f in Directory.GetFiles(dst, "*." + cfg.Format, SearchOption.AllDirectories))
                {
                    string baseName = Path.GetFileNameWithoutExtension(f);
                    var m = SizeSuffix.Match(baseName);
                    if (!m.Success) continue;
                    if (long.Parse(m.Groups[1].Value) * int.Parse(m.Groups[2].Value) <= 1920 * 1920) continue; // name already shows a small size
                    int nw, nh;
                    try
                    {
                        Size size = ReadSize(f);
                        nw = size.Width; nh = size.Height;
                    }
                    catch { continue; }
                    string newName = baseName.Substring(0, m.Index) + "_" + nw + "x" + nh + Path.GetExtension(f);
                    string newPath = Path.Combine(Path.GetDirectoryName(f), newName);
                    if (string.Equals(newPath, f, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (File.Exists(newPath)) File.Delete(f); else File.Move(f, newPath);
                        n++;
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Write("WARN", L.T("Renaming old files failed: {0}", ex.Message)); }
            if (n > 0) Log.Write("INFO", L.T("Updated the resolution in the name of {0} older file(s).", n));
        }

        // If a photo was rotated later, its name no longer matches the picture (name 7680x4320,
        // picture 4320x7680), so accept both orientations as "already there".
        bool OutputExists(string path)
        {
            bool named = File.Exists(OutputPath(path));
            var m = SizeSuffix.Match(Path.GetFileNameWithoutExtension(path));
            if (!m.Success) return named;
            int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value);
            if (w == h) return named;
            bool rotated = File.Exists(OutputPath(path, h, w));
            if (named && rotated)
            {
                // Both exist: remove the outdated one based on the actual size of the original
                try { Size s = ReadSize(path); DeleteRotatedLeftover(path, s.Width, s.Height); } catch { }
            }
            return named || rotated;
        }

        // ---------- For the settings window
        // All originals without a resized version, newest first (changes nothing)
        public List<MissingPicture> FindMissing()
        {
            var result = new List<MissingPicture>();
            if (ConfigError != null || !Directory.Exists(src)) return result;
            var dirs = new List<string> { src };
            try { dirs.AddRange(Directory.GetDirectories(src, "*", SearchOption.AllDirectories)); } catch { }
            foreach (var d in dirs)
            {
                string[] files;
                try { files = Directory.GetFiles(d); } catch { continue; }
                foreach (var f in files)
                {
                    try
                    {
                        if (!IsCandidate(f) || HasOutput(f)) continue;
                        result.Add(new MissingPicture { Path = f, Date = File.GetLastWriteTime(f), Deleted = History.Contains(OutputPath(f)) });
                    }
                    catch { }
                }
            }
            return result.OrderByDescending(x => x.Date).ToList();
        }

        public bool HasOutput(string path)
        {
            string other;
            return File.Exists(OutputPath(path)) || ((other = RotatedOutputPath(path)) != null && File.Exists(other));
        }

        public bool IsPending(string path) { return pending.ContainsKey(path); }

        // Recreate the selected pictures, even if they were deleted before
        public void Recreate(IEnumerable<string> paths)
        {
            if (ConfigError != null) return;
            foreach (var p in paths)
            {
                lock (failed) failed.Remove(p);
                Enqueue(p);
            }
        }

        // Output path if the original is rotated contrary to its name (otherwise null)
        string RotatedOutputPath(string path)
        {
            var m = SizeSuffix.Match(Path.GetFileNameWithoutExtension(path));
            if (!m.Success || m.Groups[1].Value == m.Groups[2].Value) return null;
            return OutputPath(path, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value));
        }

        // Was the original changed since the existing output was created?
        // (e.g. rotated or edited while the app wasn't running)
        bool IsOutdated(string path, string key, List<KeyValuePair<string, string>> newStamps)
        {
            string current = Stamp(path);
            if (current == "") return false;
            string stampKey = History.StampKey(key, path);
            string old = History.GetStamp(stampKey);
            if (old != null) return old != current;

            // State not known yet (output of an older version): the output carries the modification
            // time of the original. If the original is newer, it was changed afterwards.
            string output = File.Exists(key) ? key : RotatedOutputPath(path);
            if (File.GetLastWriteTimeUtc(path) > File.GetLastWriteTimeUtc(output).AddSeconds(2)) return true;
            newStamps.Add(new KeyValuePair<string, string>(stampKey, current));
            return false;
        }

        void Scan()
        {
            if (cfg.CatchUpDays <= 0) return;
            DateTime cutoff = DateTime.Now.AddDays(-cfg.CatchUpDays);
            var dirs = new List<string> { src };
            try
            {
                foreach (var d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
                    if (!(d + "\\").StartsWith(dst + "\\", StringComparison.OrdinalIgnoreCase) && (fullScan || Directory.GetLastWriteTime(d) >= cutoff)) dirs.Add(d);
                fullScan = false;
            }
            catch (Exception ex) { Log.Write("WARN", L.T("Can't search the folders: {0}", ex.Message)); }

            bool force = ignoreHistory;
            ignoreHistory = false;
            var existing = new List<string>();
            var newStamps = new List<KeyValuePair<string, string>>();
            int n = 0, changed = 0;
            foreach (var d in dirs)
            {
                string[] files;
                try { files = Directory.GetFiles(d); } catch { continue; }
                foreach (var f in files)
                {
                    if (!running) return;
                    if (!IsCandidate(f)) continue;
                    lock (failed) { if (failed.Contains(f)) continue; }
                    try
                    {
                        if (File.GetLastWriteTime(f) < cutoff) continue;
                        string key = OutputPath(f);
                        if (OutputExists(f))
                        {
                            existing.Add(key);
                            if (IsOutdated(f, key, newStamps) && pending.TryAdd(f, new Entry { First = DateTime.Now, LastChange = DateTime.Now })) changed++;
                            continue;
                        }
                        // created before and deleted by the user, or older than the setup
                        if (!force && (History.Contains(key) || File.GetLastWriteTime(f) < cfg.StartDate)) continue;
                        if (pending.TryAdd(f, new Entry { First = DateTime.Now, LastChange = DateTime.Now })) n++;
                    }
                    catch (Exception ex)
                    {
                        // One problematic file must not abort the search
                        Log.Write("ERR", Path.GetFileName(f) + ": " + ex.Message);
                        lock (failed) failed.Add(f);
                    }
                }
            }
            History.Add(existing);
            History.SetStamps(newStamps);
            if (changed > 0) Log.Write("INFO", L.T("Found {0} original(s) changed since then, resizing again.", changed));
            if (n > 0) Log.Write("INFO", L.T("Found {0} picture(s) not resized yet, catching up.", n));
        }

        void ProcessPending()
        {
            foreach (var kv in pending.ToArray())
            {
                if (!running || Paused) return;
                string p = kv.Key;
                Entry e = kv.Value;
                Entry dummy;

                var fi = new FileInfo(p);
                if (!fi.Exists) { pending.TryRemove(p, out dummy); continue; }

                // Only process a file once it hasn't grown for about 1.5 s
                if (fi.Length != e.LastSize) { e.LastSize = fi.Length; e.LastChange = DateTime.Now; continue; }
                if (fi.Length == 0 || (DateTime.Now - e.LastChange).TotalMilliseconds < 1500) continue;

                try
                {
                    Convert(p);
                    History.Add(new[] { OutputPath(p) });
                    History.SetStamps(new[] { new KeyValuePair<string, string>(History.StampKey(OutputPath(p), p), stamps[p]) });
                    pending.TryRemove(p, out dummy);
                    EnqueueIfChanged(p); // changed while it was being processed?
                }
                catch (Exception ex)
                {
                    e.LastError = ex.Message;
                    e.LastSize = -1; // check again whether the file is stable
                    if ((DateTime.Now - e.First).TotalMinutes > 5)
                    {
                        Log.Write("ERR", Path.GetFileName(p) + ": " + ex.Message);
                        lock (failed) failed.Add(p);
                        pending.TryRemove(p, out dummy);
                    }
                }
            }
        }

        void Convert(string path)
        {
            byte[] data;
            string stamp;
            // FileShare.Read: fails as long as VRChat still has the file open for writing
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                stamp = Stamp(path);
                data = new byte[fs.Length];
                int off = 0;
                while (off < data.Length)
                {
                    int r = fs.Read(data, off, data.Length - off);
                    if (r <= 0) throw new IOException(L.T("Unexpected end of file"));
                    off += r;
                }
            }

            using (var ms = new MemoryStream(data))
            using (var img = Image.FromStream(ms, false, true))
            {
                int w = img.Width, h = img.Height;
                int nw, nh;
                ScaledSize(w, h, out nw, out nh);
                string outPath = OutputPath(path, w, h);
                bool alpha = cfg.Format == "png" && Image.IsAlphaPixelFormat(img.PixelFormat);

                using (var bmp = new Bitmap(nw, nh, alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb))
                {
                    bmp.SetResolution(img.HorizontalResolution, img.VerticalResolution);
                    using (var g = Graphics.FromImage(bmp))
                    using (var attr = new ImageAttributes())
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        attr.SetWrapMode(WrapMode.TileFlipXY); // no dark edges
                        g.DrawImage(img, new Rectangle(0, 0, nw, nh), 0, 0, w, h, GraphicsUnit.Pixel, attr);
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                    string tmp = outPath + ".tmp";
                    if (cfg.Format == "jpg")
                    {
                        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                        using (var ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)cfg.JpegQuality);
                            bmp.Save(tmp, codec, ep);
                        }
                    }
                    else
                    {
                        using (var png = new MemoryStream())
                        {
                            bmp.Save(png, ImageFormat.Png);
                            File.WriteAllBytes(tmp, PngText.CopyText(data, png.ToArray()));
                        }
                    }
                    if (File.Exists(outPath)) File.Delete(outPath);
                    File.Move(tmp, outPath);
                    File.SetLastWriteTime(outPath, File.GetLastWriteTime(path));
                }
                stamps[path] = stamp;
                DeleteRotatedLeftover(path, w, h);

                Interlocked.Increment(ref Processed);
                Log.Write("OK", string.Format("{0}  {1}x{2} -> {3}x{4} ({5})",
                    Path.GetFileName(path), w, h, nw, nh, nh > nw ? L.T("portrait") : L.T("landscape")));
            }
        }
    }

    // ------------------------------------------------------------------ Tray icon
    class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "VRCScreenshotResizer";

        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer timer;
        readonly Icon icoOk, icoPause, icoWarn;
        Settings cfg;
        Worker worker;
        DateTime lastErrorTime = DateTime.MinValue;
        string lastError;

        ToolStripMenuItem miStatus, miPause, miShowLog;
        SettingsForm form;
        ClipboardForm clipForm;
        SetupWizard wizard;

        public TrayApp(bool firstRun)
        {
            bool existed;
            cfg = Settings.Load(out existed);
            L.Set(cfg.Language);
            Log.Enabled = cfg.WriteLog;
            Log.Rotate();
            History.Load();
            try { using (var me = Process.GetCurrentProcess()) me.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

            icoOk = MakeIcon(Color.FromArgb(46, 160, 67));
            icoPause = MakeIcon(Color.FromArgb(140, 140, 140));
            icoWarn = MakeIcon(Color.FromArgb(215, 58, 73));

            tray = new NotifyIcon { Icon = icoOk, Text = "VRC Screenshot Resizer", Visible = true };
            tray.ContextMenuStrip = BuildMenu();
            tray.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowClipboard(); };

            StartWorker(0, false);

            timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += (s, e) => OnTick();
            timer.Start();

            if (firstRun)
                tray.ShowBalloonTip(10000, L.T("VRC Screenshot Resizer is running"),
                    L.T("New screenshots are now resized automatically.\nRight-click the icon for all features."), ToolTipIcon.Info);
        }

        // ---------- Menu
        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip();
            if (L.Code == "ja") m.Font = new Font(L.FontName, m.Font.SizeInPoints);
            miStatus = new ToolStripMenuItem("...") { Enabled = false };
            m.Items.Add(miStatus);
            m.Items.Add(new ToolStripSeparator());

            m.Items.Add(new ToolStripMenuItem(L.T("Open target folder"), null, (s, e) => OpenFolder(cfg.Target)));
            var miCopy = new ToolStripMenuItem(L.T("Copy to clipboard…"), null, (s, e) => ShowClipboard());
            miCopy.Font = new Font(m.Font, FontStyle.Bold); // bold = same as double-clicking the icon
            m.Items.Add(miCopy);
            m.Items.Add(new ToolStripMenuItem(L.T("Open screenshot folder"), null, (s, e) => OpenFolder(cfg.Source)));
            m.Items.Add(new ToolStripSeparator());

            miPause = new ToolStripMenuItem(L.T("Pause"), null, (s, e) => { worker.Paused = !worker.Paused; miPause.Checked = worker.Paused; UpdateStatus(); });
            m.Items.Add(miPause);
            m.Items.Add(new ToolStripMenuItem(L.T("Create missing pictures now"), null, (s, e) => worker.RequestRescan()));
            m.Items.Add(new ToolStripSeparator());

            m.Items.Add(new ToolStripMenuItem(L.T("Recreate deleted copies…"), null, (s, e) => ShowSettings(1)));
            m.Items.Add(new ToolStripMenuItem(L.T("Settings…"), null, (s, e) => ShowSettings(0)));

            miShowLog = new ToolStripMenuItem(L.T("Show log"), null, (s, e) => Shell("notepad.exe", "\"" + Log.FilePath + "\""));
            m.Items.Add(miShowLog);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem(L.T("Exit"), null, (s, e) => ExitThread()));

            m.Opening += (s, e) => { SyncMenu(); UpdateStatus(); };
            SyncMenu();
            return m;
        }

        void SyncMenu()
        {
            if (miShowLog != null) miShowLog.Enabled = File.Exists(Log.FilePath);
            if (worker != null) miPause.Checked = worker.Paused;
        }

        void ShowWizard()
        {
            if (wizard != null) { wizard.Activate(); return; }
            Settings result;
            try { result = SetupWizard.Run(cfg.Clone(), false, icoOk, w => wizard = w); }
            finally { wizard = null; }
            if (result != null) ApplySettings(result);
            else L.Set(cfg.Language); // the language may have been switched in the cancelled wizard
        }

        void ShowSettings(int tab)
        {
            if (wizard != null) { wizard.Activate(); return; } // no changes in two windows at once
            if (form == null || form.IsDisposed)
            {
                form = new SettingsForm(cfg.Clone(), () => worker, ApplySettings, ShowWizard) { Icon = icoOk };
                form.FormClosed += (s, e) => { var f = form; form = null; if (f != null) f.Dispose(); };
                form.Show();
            }
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.ShowTab(tab);
            form.Activate();
        }

        void ShowClipboard()
        {
            if (clipForm == null || clipForm.IsDisposed)
            {
                clipForm = new ClipboardForm(() => cfg.Target,
                    p => tray.ShowBalloonTip(2000, L.T("Copied to clipboard"), Path.GetFileName(p), ToolTipIcon.Info),
                    cfg.ClipboardSort, SaveClipboardSort) { Icon = icoOk };
                clipForm.FormClosed += (s, e) => { var f = clipForm; clipForm = null; if (f != null) f.Dispose(); };
                clipForm.Show();
            }
            if (clipForm.WindowState == FormWindowState.Minimized) clipForm.WindowState = FormWindowState.Normal;
            clipForm.Reload();
            clipForm.Activate();
        }

        void SaveClipboardSort(ClipboardSort sort)
        {
            cfg.ClipboardSort = sort;
            try { cfg.Save(); } catch (Exception ex) { Log.Write("WARN", L.T("Can't save the sort order: {0}", ex.Message)); }
        }

        // Called by the settings window after saving
        void ApplySettings(Settings s)
        {
            bool restart = cfg.NeedsRestart(s);
            bool logWasOff = !cfg.WriteLog;
            // The sort order may have changed while the settings window was open
            var sort = cfg.ClipboardSort;
            cfg = s;
            if (cfg.ClipboardSort != sort) SaveClipboardSort(sort);
            Log.Enabled = cfg.WriteLog;
            if (cfg.WriteLog && logWasOff) Log.Write("INFO", L.T("Logging turned on."));
            string language = L.Code;
            L.Set(cfg.Language);
            if (L.Code != language)
            {
                var old = tray.ContextMenuStrip;
                tray.ContextMenuStrip = BuildMenu();
                old.Dispose();
                if (clipForm != null) clipForm.Close(); // will be reopened in the new language
            }
            if (restart) RestartWorker();
            SyncMenu();
            UpdateStatus();
        }

        // ---------- Worker
        void StartWorker(int processed, bool paused)
        {
            worker = new Worker(cfg.Clone()) { Processed = processed, Paused = paused };
            worker.Start();
            UpdateStatus();
        }

        void RestartWorker()
        {
            int processed = worker.Processed;
            bool paused = worker.Paused;
            worker.Stop();
            StartWorker(processed, paused);
            SyncMenu();
        }

        void OnTick()
        {
            KeyValuePair<string, string> msg;
            while (Log.Ui.TryDequeue(out msg))
            {
                if (msg.Key == "ERR" || msg.Key == "WARN")
                {
                    lastError = msg.Value;
                    lastErrorTime = DateTime.Now;
                    tray.ShowBalloonTip(8000, msg.Key == "ERR" ? L.T("VRC Resizer - Error") : L.T("VRC Resizer - Note"), msg.Value,
                        msg.Key == "ERR" ? ToolTipIcon.Error : ToolTipIcon.Warning);
                }
                else if (msg.Key == "OK" && cfg.NotifyEach)
                {
                    tray.ShowBalloonTip(3000, L.T("Screenshot resized"), msg.Value, ToolTipIcon.Info);
                }
            }
            UpdateStatus();
        }

        void UpdateStatus()
        {
            if (worker == null || tray == null) return;
            string status;
            Icon ico;
            if (worker.ConfigError != null) { status = worker.ConfigError; ico = icoWarn; }
            else if (worker.SourceMissing) { status = L.T("Screenshot folder not found!"); ico = icoWarn; }
            else if (worker.Paused) { status = L.T("Paused"); ico = icoPause; }
            else if ((DateTime.Now - lastErrorTime).TotalMinutes < 10) { status = L.T("Error: {0}", lastError); ico = icoWarn; }
            else
            {
                int q = worker.PendingCount;
                status = q > 0 ? L.T("Active - {0} picture(s) resized, {1} in progress", worker.Processed, q) : L.T("Active - {0} picture(s) resized", worker.Processed);
                ico = icoOk;
            }
            if (tray.Icon != ico) tray.Icon = ico;
            string tip = "VRC Resizer: " + status;
            tray.Text = tip.Length > 63 ? tip.Substring(0, 60) + "..." : tip;
            if (miStatus != null) miStatus.Text = status.Length > 90 ? status.Substring(0, 87) + "..." : status;
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            if (form != null) form.Close();
            if (clipForm != null) clipForm.Close();
            worker.Stop();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }

        // ---------- Helpers
        static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex) { MessageBox.Show(L.T("Can't open the folder:\n{0}\n\n{1}", path, ex.Message), "VRC Screenshot Resizer"); }
        }

        static void Shell(string exe, string args)
        {
            try { Process.Start(exe, args); } catch (Exception ex) { MessageBox.Show(ex.Message, "VRC Screenshot Resizer"); }
        }

        internal static bool IsAutostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunName) as string, "\"" + Application.ExecutablePath + "\"", StringComparison.OrdinalIgnoreCase);
        }

        internal static void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
            }
        }

        internal static Icon MakeIcon(Color c)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            using (var body = new SolidBrush(c))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                // Camera
                using (var path = new GraphicsPath())
                {
                    int x = 1, y = 8, w = 30, h = 21, r = 6;
                    path.AddArc(x, y, r, r, 180, 90);
                    path.AddArc(x + w - r, y, r, r, 270, 90);
                    path.AddArc(x + w - r, y + h - r, r, r, 0, 90);
                    path.AddArc(x, y + h - r, r, r, 90, 90);
                    path.CloseFigure();
                    g.FillPath(body, path);
                }
                g.FillRectangle(body, 10, 4, 12, 6);
                g.FillEllipse(Brushes.White, 8, 11, 16, 16);
                g.FillEllipse(body, 11, 14, 10, 10);
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }

    // ------------------------------------------------------------------ Entry point
    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { bool x; L.Set(Settings.Load(out x).Language); } catch { }
            bool created;
            using (var mutex = new Mutex(true, @"Local\VRCScreenshotResizerTray", out created))
            {
                if (!created)
                {
                    MessageBox.Show(L.T("VRC Screenshot Resizer is already running.\n\nLook for the camera icon in the notification area of the taskbar (possibly behind the ^ arrow)."),
                        "VRC Screenshot Resizer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Fatal(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);
                try
                {
                    bool firstRun = !File.Exists(Settings.FilePath);
                    if (firstRun)
                    {
                        // Without a completed setup, create nothing and don't start
                        var fresh = new Settings { Source = VrcFolder.Detect() };
                        if (SetupWizard.Run(fresh, true, TrayApp.MakeIcon(Color.FromArgb(46, 160, 67)), w => { }) == null) return;
                    }
                    Application.Run(new TrayApp(firstRun));
                }
                catch (Exception ex) { Fatal(ex); }
            }
        }

        static void Fatal(Exception ex)
        {
            string msg = ex == null ? L.T("Unknown error") : ex.ToString();
            Log.Write("ERR", L.T("Crash: {0}", msg));
            MessageBox.Show(L.T("Unexpected error:\n\n{0}", msg), "VRC Screenshot Resizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
