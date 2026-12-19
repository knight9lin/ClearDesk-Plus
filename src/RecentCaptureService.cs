using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ClearDesk
{
    internal sealed class RecentEntry
    {
        public string Path;
        public long TimestampTicks;
        public bool FromDownloads;
    }

    /// <summary>
    /// Real-time watcher and smart inbox for newly added desktop icons/files and newly downloaded items.
    /// Never moves or deletes files on disk; surfaces them inside the virtual "新增与下载" category folder.
    /// </summary>
    internal static class RecentCaptureService
    {
        internal const int DefaultWindowDays = 7;
        internal const int MaxCapturedRecords = 200;
        internal const int DefaultMaxItems = 60;

        static readonly Guid FolderIdDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath(
            [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
            uint dwFlags,
            IntPtr hToken,
            out IntPtr ppszPath);

        static readonly object WatchLock = new object();
        static readonly List<FileSystemWatcher> Watchers = new List<FileSystemWatcher>();
        static readonly HashSet<string> PendingIconRefresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static DispatcherTimer notifyDebounce;
        static DispatcherTimer iconSettleTimer;
        static DispatcherTimer errorRecoverTimer;
        static bool started;

        internal static event Action Changed;

        internal static string ResolveKnownDownloadsDirectory()
        {
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(FolderIdDownloads, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
                {
                    string p = Marshal.PtrToStringUni(ptr);
                    if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
                        return NormalizeDir(p);
                }
            }
            catch { }
            finally
            {
                if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
            }

            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(profile))
                {
                    string fallback = Path.Combine(profile, "Downloads");
                    if (Directory.Exists(fallback)) return NormalizeDir(fallback);
                }
            }
            catch { }

            return null;
        }

        internal static List<string> GetDesktopDirectories()
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            })
            {
                string d = NormalizeDir(raw);
                if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && seen.Add(d))
                    result.Add(d);
            }
            return result;
        }

        internal static List<string> GetDownloadsDirectories()
        {
            var desktop = new HashSet<string>(GetDesktopDirectories(), StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string known = ResolveKnownDownloadsDirectory();
            if (!string.IsNullOrEmpty(known) && !desktop.Contains(known) && seen.Add(known))
                result.Add(known);

            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(profile))
                {
                    string fallback = NormalizeDir(Path.Combine(profile, "Downloads"));
                    if (!string.IsNullOrEmpty(fallback) && Directory.Exists(fallback) && !desktop.Contains(fallback) && seen.Add(fallback))
                        result.Add(fallback);
                }
            }
            catch { }

            return result;
        }

        internal static string PrimaryDownloadsDirectory()
        {
            var dirs = GetDownloadsDirectories();
            if (dirs.Count > 0) return dirs[0];
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrWhiteSpace(profile) ? "" : Path.Combine(profile, "Downloads");
        }

        internal static bool IsEnabled()
        {
            return !Program.Preview && Program.S != null && Program.S.CaptureRecentItems;
        }

        internal static void Start()
        {
            if (Program.Preview) return;
            started = true;
            SyncWatchers();
        }

        internal static void SyncWatchers()
        {
            if (Program.Preview || !started) return;
            DisposeWatchers();
            if (Program.S == null || !Program.S.CaptureRecentItems) return;

            var dirs = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in GetDesktopDirectories())
                if (seen.Add(d)) dirs.Add(d);
            if (Program.S.CaptureDownloadsFolder)
            {
                foreach (var d in GetDownloadsDirectories())
                    if (seen.Add(d)) dirs.Add(d);
            }

            lock (WatchLock)
            {
                foreach (var dir in dirs)
                {
                    try
                    {
                        var watcher = new FileSystemWatcher(dir)
                        {
                            IncludeSubdirectories = false,
                            InternalBufferSize = 65536,
                            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                        };
                        watcher.Created += delegate (object s, FileSystemEventArgs e)
                        {
                            OnPathEvent(e.FullPath, null, false);
                        };
                        watcher.Renamed += delegate (object s, RenamedEventArgs e)
                        {
                            OnPathEvent(e.FullPath, e.OldFullPath, false);
                        };
                        watcher.Deleted += delegate (object s, FileSystemEventArgs e)
                        {
                            OnPathEvent(e.FullPath, null, true);
                        };
                        watcher.Error += delegate (object s, ErrorEventArgs e)
                        {
                            if (e != null && e.GetException() != null) Program.Log(e.GetException());
                            ScheduleWatcherRecover();
                        };
                        watcher.EnableRaisingEvents = true;
                        Watchers.Add(watcher);
                    }
                    catch (Exception e)
                    {
                        Program.Log(e);
                    }
                }
            }
        }

        internal static void Stop()
        {
            started = false;
            DisposeWatchers();
            PostUi(delegate
            {
                if (notifyDebounce != null) notifyDebounce.Stop();
                if (iconSettleTimer != null) iconSettleTimer.Stop();
                if (errorRecoverTimer != null) errorRecoverTimer.Stop();
                PendingIconRefresh.Clear();
            });
        }

        static void DisposeWatchers()
        {
            lock (WatchLock)
            {
                foreach (var w in Watchers)
                {
                    try
                    {
                        w.EnableRaisingEvents = false;
                        w.Dispose();
                    }
                    catch { }
                }
                Watchers.Clear();
            }
        }

        static void PostUi(Action action)
        {
            if (action == null) return;
            try
            {
                if (Program.App != null && Program.App.Dispatcher != null)
                {
                    if (Program.App.Dispatcher.CheckAccess()) action();
                    else Program.App.Dispatcher.BeginInvoke(action);
                    return;
                }
            }
            catch { return; }
            action();
        }

        static void ScheduleWatcherRecover()
        {
            PostUi(delegate
            {
                if (!started || Program.Quitting) return;
                if (errorRecoverTimer == null)
                {
                    errorRecoverTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    errorRecoverTimer.Tick += delegate
                    {
                        errorRecoverTimer.Stop();
                        if (!started || Program.Quitting) return;
                        SyncWatchers();
                        ScheduleNotify();
                    };
                }
                errorRecoverTimer.Stop();
                errorRecoverTimer.Start();
            });
        }

        static void OnPathEvent(string fullPath, string oldFullPath, bool deleted)
        {
            PostUi(delegate
            {
                if (Program.Quitting || Program.S == null) return;
                bool touched = false;

                if (!string.IsNullOrWhiteSpace(oldFullPath) && Program.S.RecentCaptured != null)
                {
                    if (Program.S.RecentCaptured.Remove(oldFullPath)) touched = true;
                }

                if (deleted)
                {
                    if (!string.IsNullOrWhiteSpace(fullPath) && Program.S.RecentCaptured != null)
                        if (Program.S.RecentCaptured.Remove(fullPath)) touched = true;
                    if (touched) Program.SaveSoon();
                    ScheduleNotify();
                    return;
                }

                if (string.IsNullOrWhiteSpace(fullPath)) return;
                if (DesktopClassifier.IsIgnoredNameOrTemp(fullPath)) return;
                if (!File.Exists(fullPath) && !Directory.Exists(fullPath)) return;
                if (IsHiddenOrSystem(fullPath)) return;

                RecordCaptured(fullPath, DateTime.UtcNow.Ticks);
                PendingIconRefresh.Add(fullPath);
                ScheduleIconSettle();
                ScheduleNotify();
            });
        }

        internal static void RecordCaptured(string path, long utcTicks)
        {
            if (Program.S == null || string.IsNullOrWhiteSpace(path)) return;
            if (Program.S.RecentCaptured == null)
                Program.S.RecentCaptured = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (Program.S.RecentDismissed == null)
                Program.S.RecentDismissed = new List<string>();

            Program.S.RecentCaptured[path] = utcTicks;
            Program.S.RecentDismissed.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            PruneCapturedMap(Program.S.RecentCaptured, utcTicks);
            Program.SaveSoon();
        }

        internal static void PruneCapturedMap(Dictionary<string, long> map, long nowUtcTicks)
        {
            if (map == null || map.Count == 0) return;
            long maxAgeTicks = new DateTime(Math.Max(DateTime.MinValue.Ticks, nowUtcTicks), DateTimeKind.Utc).AddDays(-90).Ticks;
            var stale = map.Where(kv => kv.Value < maxAgeTicks).Select(kv => kv.Key).ToList();
            foreach (var k in stale) map.Remove(k);
            if (map.Count > MaxCapturedRecords)
            {
                var drop = map.OrderBy(kv => kv.Value).Take(map.Count - MaxCapturedRecords).Select(kv => kv.Key).ToList();
                foreach (var k in drop) map.Remove(k);
            }
        }

        static void ScheduleNotify()
        {
            if (Program.Quitting) return;
            if (Program.App == null)
            {
                RaiseChanged();
                return;
            }
            if (notifyDebounce == null)
            {
                notifyDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                notifyDebounce.Tick += delegate
                {
                    notifyDebounce.Stop();
                    RaiseChanged();
                };
            }
            notifyDebounce.Stop();
            notifyDebounce.Start();
        }

        static void ScheduleIconSettle()
        {
            if (Program.Quitting || Program.App == null) return;
            if (iconSettleTimer == null)
            {
                iconSettleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                iconSettleTimer.Tick += delegate
                {
                    iconSettleTimer.Stop();
                    if (Program.Quitting) return;
                    var batch = PendingIconRefresh.ToList();
                    PendingIconRefresh.Clear();
                    foreach (var p in batch)
                    {
                        DesktopClassifier.Invalidate(p);
                        AppCategorizer.Invalidate(p);
                        IconCache.Forget(p);
                    }
                    if (batch.Count > 0) RaiseChanged();
                };
            }
            iconSettleTimer.Stop();
            iconSettleTimer.Start();
        }

        static void RaiseChanged()
        {
            try
            {
                var h = Changed;
                if (h != null) h();
            }
            catch (Exception e) { Program.Log(e); }

            foreach (var w in Program.OpenWindows.ToArray())
            {
                if (w.WasClosed) continue;
                var o = w as OrganizerWindow;
                if (o != null)
                    o.RefreshLive();
                var l = w as LaunchpadWindow;
                if (l != null)
                    l.ReloadItems();
            }
        }

        internal static List<string> CollectRecentItems(IEnumerable<string> excluded = null, int maxItems = DefaultMaxItems)
        {
            if (!IsEnabled()) return new List<string>();
            var s = Program.S;
            long nowTicks = DateTime.UtcNow.Ticks;
            int days = Math.Max(1, Math.Min(90, s.RecentWindowDays <= 0 ? DefaultWindowDays : s.RecentWindowDays));
            long windowMinTicks = DateTime.UtcNow.AddDays(-days).Ticks;
            long minTicks = Math.Max(windowMinTicks, s.RecentClearedUtcTicks);

            var downloadsDirs = GetDownloadsDirectories();
            var candidates = new List<RecentEntry>();

            // 1. Live-captured items (even if moved onto Desktop/Downloads with an older NTFS CreationTime)
            if (s.RecentCaptured != null && s.RecentCaptured.Count > 0)
            {
                List<string> missing = null;
                foreach (var kv in s.RecentCaptured.ToArray())
                {
                    string p = kv.Key;
                    if (string.IsNullOrWhiteSpace(p) || DesktopClassifier.IsIgnoredNameOrTemp(p)) continue;
                    if (!File.Exists(p) && !Directory.Exists(p))
                    {
                        if (missing == null) missing = new List<string>();
                        missing.Add(p);
                        continue;
                    }
                    if (IsHiddenOrSystem(p)) continue;
                    bool fromDl = IsInDirectories(p, downloadsDirs);
                    if (fromDl && !s.CaptureDownloadsFolder) continue;
                    long ts = Math.Min(kv.Value, nowTicks);
                    candidates.Add(new RecentEntry { Path = p, TimestampTicks = ts, FromDownloads = fromDl });
                }
                if (missing != null && missing.Count > 0)
                {
                    foreach (var m in missing) s.RecentCaptured.Remove(m);
                }
            }

            // 2. Desktop items: use CreationTimeUtc only so auto-updaters modifying old .lnk LastWriteTime do not false-trigger
            foreach (var p in Program.DesktopItems())
            {
                if (string.IsNullOrWhiteSpace(p) || DesktopClassifier.IsIgnoredNameOrTemp(p)) continue;
                long ts = SafeCreationTicksUtc(p);
                if (ts > 0)
                    candidates.Add(new RecentEntry { Path = p, TimestampTicks = Math.Min(ts, nowTicks), FromDownloads = false });
            }

            // 3. Downloads folder items (optional, enabled by default)
            if (s.CaptureDownloadsFolder)
            {
                foreach (var dir in downloadsDirs)
                {
                    IEnumerable<string> entries;
                    try { entries = Directory.GetFileSystemEntries(dir); }
                    catch { continue; }

                    foreach (var p in entries)
                    {
                        if (string.IsNullOrWhiteSpace(p) || DesktopClassifier.IsIgnoredNameOrTemp(p)) continue;
                        if (IsHiddenOrSystem(p)) continue;
                        long ts = SafeDownloadTicksUtc(p);
                        if (ts > 0)
                            candidates.Add(new RecentEntry { Path = p, TimestampTicks = Math.Min(ts, nowTicks), FromDownloads = true });
                    }
                }
            }

            var dismissed = new HashSet<string>(s.RecentDismissed ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var excl = new HashSet<string>(excluded ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var selected = SelectRecentEntries(candidates, minTicks, dismissed, excl, maxItems * 2);
            return AppCategorizer.DeduplicateShortcuts(selected).Take(maxItems).ToList();
        }

        /// <summary>Pure deterministic selector for unit testing and CollectRecentItems.</summary>
        internal static List<string> SelectRecentEntries(
            IEnumerable<RecentEntry> candidates,
            long minTicks,
            HashSet<string> dismissed,
            HashSet<string> excluded,
            int maxItems)
        {
            var best = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates ?? Enumerable.Empty<RecentEntry>())
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Path)) continue;
                if (DesktopClassifier.IsIgnoredNameOrTemp(c.Path)) continue;
                if (c.TimestampTicks <= minTicks) continue;
                if (dismissed != null && dismissed.Contains(c.Path)) continue;
                if (excluded != null && excluded.Contains(c.Path)) continue;

                long prev;
                if (!best.TryGetValue(c.Path, out prev) || c.TimestampTicks > prev)
                    best[c.Path] = c.TimestampTicks;
            }

            return best
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => Path.GetFileName(kv.Key), StringComparer.CurrentCultureIgnoreCase)
                .Select(kv => kv.Key)
                .Take(Math.Max(0, maxItems))
                .ToList();
        }

        internal static void DismissItem(string path, bool saveAndRefresh = true)
        {
            if (Program.S == null || string.IsNullOrWhiteSpace(path)) return;
            if (Program.S.RecentDismissed == null) Program.S.RecentDismissed = new List<string>();
            if (!Program.S.RecentDismissed.Contains(path, StringComparer.OrdinalIgnoreCase))
                Program.S.RecentDismissed.Add(path);
            if (Program.S.RecentCaptured != null)
                Program.S.RecentCaptured.Remove(path);
            if (saveAndRefresh)
            {
                Program.Save();
                RaiseChanged();
            }
        }

        internal static void ClearAll()
        {
            if (Program.S == null) return;
            Program.S.RecentClearedUtcTicks = DateTime.UtcNow.Ticks;
            if (Program.S.RecentCaptured != null) Program.S.RecentCaptured.Clear();
            Program.Save();
            RaiseChanged();
        }

        internal static void ResetDismissed()
        {
            if (Program.S == null) return;
            Program.S.RecentClearedUtcTicks = 0;
            if (Program.S.RecentDismissed != null) Program.S.RecentDismissed.Clear();
            Program.Save();
            RaiseChanged();
        }

        internal static void SetCaptureEnabled(bool enabled)
        {
            if (Program.S == null) return;
            Program.S.CaptureRecentItems = enabled;
            Program.Save();
            SyncWatchers();
            RaiseChanged();
        }

        internal static void SetDownloadsEnabled(bool enabled)
        {
            if (Program.S == null) return;
            Program.S.CaptureDownloadsFolder = enabled;
            Program.Save();
            SyncWatchers();
            RaiseChanged();
        }

        internal static void SetWindowDays(int days)
        {
            if (Program.S == null) return;
            Program.S.RecentWindowDays = Math.Max(1, Math.Min(90, days));
            Program.Save();
            RaiseChanged();
        }

        internal static void PopulateRecentFolderMenu(ContextMenu menu, Action openFolder, Action splitOut, Action flatView)
        {
            if (openFolder != null)
                menu.Items.Add(MenuItemOf("打开「新增与下载」", openFolder));
            if (splitOut != null)
                menu.Items.Add(MenuItemOf("拆出为独立桌面收纳格", splitOut));

            string dl = PrimaryDownloadsDirectory();
            if (!string.IsNullOrEmpty(dl) && Directory.Exists(dl))
                menu.Items.Add(MenuItemOf("打开系统下载文件夹（" + dl + "）", delegate { Program.OpenItem(dl); }));

            menu.Items.Add(new Separator());

            var cfg = new MenuItem { Header = "实时抓取设置" };
            bool capDl = Program.S != null && Program.S.CaptureDownloadsFolder;
            cfg.Items.Add(MenuItemOf("同时抓取系统「下载」文件夹", delegate { SetDownloadsEnabled(!capDl); }, capDl));
            cfg.Items.Add(new Separator());
            int curDays = Program.S != null ? Program.S.RecentWindowDays : DefaultWindowDays;
            foreach (var opt in new[] { Tuple.Create(1, "保留最近 1 天"), Tuple.Create(3, "保留最近 3 天"), Tuple.Create(7, "保留最近 7 天（默认）"), Tuple.Create(30, "保留最近 30 天") })
            {
                int d = opt.Item1;
                cfg.Items.Add(MenuItemOf(opt.Item2, delegate { SetWindowDays(d); }, curDays == d));
            }
            menu.Items.Add(cfg);

            menu.Items.Add(MenuItemOf("清空「新增与下载」列表（不删文件）", ClearAll));
            menu.Items.Add(MenuItemOf("重新扫描最近新增", ResetDismissed));

            if (flatView != null)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuItemOf("切换为平铺显示全部项目", flatView));
            }
        }

        static MenuItem MenuItemOf(string header, Action action, bool isChecked = false)
        {
            var item = new MenuItem { Header = header, IsCheckable = isChecked, IsChecked = isChecked };
            item.Click += delegate { if (action != null) action(); };
            return item;
        }

        internal static bool IsFromDownloads(string path)
        {
            return IsInDirectories(path, GetDownloadsDirectories());
        }

        static bool IsInDirectories(string path, IEnumerable<string> dirs)
        {
            if (string.IsNullOrWhiteSpace(path) || dirs == null) return false;
            string parent;
            try { parent = NormalizeDir(Path.GetDirectoryName(path)); }
            catch { return false; }
            if (string.IsNullOrEmpty(parent)) return false;
            foreach (var d in dirs)
                if (string.Equals(parent, d, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string NormalizeDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "";
            try { return Path.GetFullPath(dir).TrimEnd('\\', '/'); }
            catch { return dir.TrimEnd('\\', '/'); }
        }

        static bool IsHiddenOrSystem(string path)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                return (attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0;
            }
            catch
            {
                return true;
            }
        }

        static long SafeCreationTicksUtc(string path)
        {
            try
            {
                return Directory.Exists(path) ? Directory.GetCreationTimeUtc(path).Ticks : File.GetCreationTimeUtc(path).Ticks;
            }
            catch { return 0; }
        }

        static long SafeDownloadTicksUtc(string path)
        {
            try
            {
                if (Directory.Exists(path)) return Directory.GetCreationTimeUtc(path).Ticks;
                long c = File.GetCreationTimeUtc(path).Ticks;
                long w = File.GetLastWriteTimeUtc(path).Ticks;
                return Math.Max(c, w);
            }
            catch { return 0; }
        }
    }
}
