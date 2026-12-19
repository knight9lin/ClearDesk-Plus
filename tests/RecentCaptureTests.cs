using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ClearDesk
{
    internal static class RecentCaptureTests
    {
        public static void Rules(Action<bool, string> check)
        {
            // 1. Temp download & ignored entry detection
            check(DesktopClassifier.IsTempDownload(@"F:\下载\foo.zip.crdownload")
                && DesktopClassifier.IsTempDownload(@"F:\桌面\bar.zip.ucdownloading")
                && DesktopClassifier.IsTempDownload(@"F:\下载\movie.mp4.td.cfg")
                && DesktopClassifier.IsTempDownload(@"F:\下载\pkg.baiduyun.downloading")
                && DesktopClassifier.IsTempDownload(@"F:\下载\x.aria2")
                && !DesktopClassifier.IsTempDownload(@"F:\下载\GeminiSetup.exe")
                && !DesktopClassifier.IsTempDownload(@"F:\桌面\Gemini.lnk"),
                "recent: temp download extensions and suffixes filtered accurately");

            check(DesktopClassifier.IsIgnoredNameOrTemp(@"F:\桌面\desktop.ini")
                && DesktopClassifier.IsIgnoredNameOrTemp(@"F:\桌面\~$doc.docx")
                && DesktopClassifier.IsIgnoredNameOrTemp(@"F:\下载\Thumbs.db")
                && !DesktopClassifier.IsIgnoredNameOrTemp(@"F:\桌面\新软件.lnk"),
                "recent: system / lock / temp names ignored");

            // 2. Deterministic selection, ordering, cutoff, dismissal, live override
            long now = new DateTime(2026, 12, 18, 16, 0, 0, DateTimeKind.Utc).Ticks;
            long min = new DateTime(2026, 12, 11, 16, 0, 0, DateTimeKind.Utc).Ticks;
            var entries = new[]
            {
                new RecentEntry { Path = @"F:\桌面\OldApp.lnk", TimestampTicks = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc).Ticks },
                new RecentEntry { Path = @"F:\桌面\MovedFile.pdf", TimestampTicks = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc).Ticks },
                new RecentEntry { Path = @"F:\桌面\MovedFile.pdf", TimestampTicks = now - TimeSpan.FromMinutes(2).Ticks }, // live watcher override
                new RecentEntry { Path = @"F:\下载\Latest.zip", TimestampTicks = now - TimeSpan.FromSeconds(10).Ticks, FromDownloads = true },
                new RecentEntry { Path = @"F:\桌面\NewGame.lnk", TimestampTicks = now - TimeSpan.FromHours(1).Ticks },
                new RecentEntry { Path = @"F:\桌面\Dismissed.lnk", TimestampTicks = now - TimeSpan.FromMinutes(1).Ticks },
                new RecentEntry { Path = @"F:\桌面\Excluded.lnk", TimestampTicks = now - TimeSpan.FromMinutes(1).Ticks },
                new RecentEntry { Path = @"F:\下载\Temp.zip.ucdownloading", TimestampTicks = now, FromDownloads = true }
            };
            var dismissed = new HashSet<string>(new[] { @"f:\桌面\dismissed.lnk" }, StringComparer.OrdinalIgnoreCase);
            var excluded = new HashSet<string>(new[] { @"F:\桌面\Excluded.lnk" }, StringComparer.OrdinalIgnoreCase);
            var picked = RecentCaptureService.SelectRecentEntries(entries, min, dismissed, excluded, 10);
            check(picked.Count == 3
                && string.Equals(picked[0], @"F:\下载\Latest.zip", StringComparison.OrdinalIgnoreCase)
                && string.Equals(picked[1], @"F:\桌面\MovedFile.pdf", StringComparison.OrdinalIgnoreCase)
                && string.Equals(picked[2], @"F:\桌面\NewGame.lnk", StringComparison.OrdinalIgnoreCase),
                "recent: selects newest-first, supports live timestamp override, respects cutoff/dismiss/exclude");

            var capped = RecentCaptureService.SelectRecentEntries(entries, min, dismissed, excluded, 2);
            check(capped.Count == 2 && string.Equals(capped[0], @"F:\下载\Latest.zip", StringComparison.OrdinalIgnoreCase),
                "recent: respects maxItems cap");

            // 3. PruneCapturedMap bounds size and drops >90d stale entries
            var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            map[@"F:\桌面\ancient.lnk"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
            for (int i = 0; i < RecentCaptureService.MaxCapturedRecords + 25; i++)
                map[@"F:\下载\item_" + i + ".zip"] = now - TimeSpan.FromMinutes(RecentCaptureService.MaxCapturedRecords + 25 - i).Ticks;
            RecentCaptureService.PruneCapturedMap(map, now);
            check(!map.ContainsKey(@"F:\桌面\ancient.lnk")
                && map.Count == RecentCaptureService.MaxCapturedRecords
                && map.ContainsKey(@"F:\下载\item_" + (RecentCaptureService.MaxCapturedRecords + 24) + ".zip"),
                "recent: PruneCapturedMap removes >90d entries and keeps newest up to cap");

            // 4. Known Downloads folder resolution
            string dl = RecentCaptureService.ResolveKnownDownloadsDirectory();
            check(!string.IsNullOrEmpty(dl) && Directory.Exists(dl),
                "recent: resolves Windows Downloads folder (" + (dl ?? "null") + ")");

            // 5. AppCategorizer.BuildGroupsWithRecent ordering, label, and menu exclusion
            var savedPreview = Program.Preview;
            Program.Preview = true;
            try
            {
                var groups = AppCategorizer.BuildGroupsWithRecent(
                    new[] { @"C:\fake\VSCode.lnk", @"C:\fake\Steam.lnk" },
                    "test-scope",
                    new[] { @"F:\下载\Latest.zip", @"F:\桌面\Gemini.lnk" },
                    true);
                check(groups.Count >= 2
                    && groups[0].Id == AppCategorizer.RecentCategoryId
                    && groups[0].Items.Count == 2
                    && string.Equals(groups[0].Items[0], @"F:\下载\Latest.zip", StringComparison.OrdinalIgnoreCase)
                    && AppCategorizer.DisplayLabel(groups[0].VirtualPath) == "新增与下载 (2)",
                    "recent: BuildGroupsWithRecent puts 新增与下载 first with newest-first items");

                var emptyGroups = AppCategorizer.BuildGroupsWithRecent(
                    new[] { @"C:\fake\VSCode.lnk" },
                    "test-scope-empty",
                    new string[0],
                    true);
                check(emptyGroups.Count >= 1
                    && emptyGroups[0].Id == AppCategorizer.RecentCategoryId
                    && emptyGroups[0].Items.Count == 0
                    && AppCategorizer.DisplayLabel(emptyGroups[0].VirtualPath) == "新增与下载 (0)",
                    "recent: BuildGroupsWithRecent keeps empty 新增与下载 (0) visible when requested");

                check(!AppCategorizer.AllCategoriesForMenu().Any(kv => string.Equals(kv.Key, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase)),
                    "recent: manual move-category menu excludes virtual recent category");
            }
            finally
            {
                Program.Preview = savedPreview;
            }

            // 6. Settings round-trip with new recent-capture fields
            var s = new Settings
            {
                CaptureRecentItems = true,
                CaptureDownloadsFolder = true,
                RecentWindowDays = 14,
                RecentClearedUtcTicks = now,
                RecentDismissed = new List<string> { @"F:\下载\old.zip" },
                RecentCaptured = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { { @"F:\桌面\new.lnk", now } }
            };
            string json = ConfigStore.Json().Serialize(s);
            var back = ConfigStore.Json().Deserialize<Settings>(json);
            ConfigStore.Migrate(back);
            check(back.CaptureRecentItems && back.CaptureDownloadsFolder && back.RecentWindowDays == 14
                && back.RecentClearedUtcTicks == now
                && back.RecentDismissed.Contains(@"F:\下载\old.zip")
                && back.RecentCaptured[@"f:\桌面\new.lnk"] == now,
                "recent: Settings round-trip and Migrate preserve recent capture state");

            // 7. Drag-and-drop into frosted category folders
            var extData = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { @"F:\桌面\MyGame.lnk", @"f:\桌面\mygame.lnk", @"F:\桌面\Tool.exe" });
            var explorerAllowed = System.Windows.DragDropEffects.Copy | System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Link;
            check(AppCategorizer.DropEffectFor(extData, explorerAllowed) == System.Windows.DragDropEffects.Link
                && AppCategorizer.DropEffectFor(extData, System.Windows.DragDropEffects.Copy | System.Windows.DragDropEffects.Move) == System.Windows.DragDropEffects.Copy
                && AppCategorizer.DropEffectFor(extData, System.Windows.DragDropEffects.Move) == System.Windows.DragDropEffects.None,
                "drop: external FileDrop uses Link/Copy only and never returns Move");

            var intData = new System.Windows.DataObject("ClearDesk.Reference", @"F:\桌面\MyGame.lnk");
            var virtualDrag = new System.Windows.DataObject("ClearDesk.Reference", AppCategorizer.VirtualPathFor("dev", "box"));
            check(AppCategorizer.DropEffectFor(intData, System.Windows.DragDropEffects.Move) == System.Windows.DragDropEffects.Move
                && AppCategorizer.DropEffectFor(virtualDrag, System.Windows.DragDropEffects.All) == System.Windows.DragDropEffects.None,
                "drop: internal reference allows Move and rejects dragging virtual category folders");

            var prevS = Program.S;
            var prevPreview = Program.Preview;
            Program.Preview = true;
            Program.S = new Settings();
            try
            {
                var extracted = AppCategorizer.ExtractDroppedPaths(extData);
                check(extracted.Count == 2
                    && string.Equals(extracted[0], @"F:\桌面\MyGame.lnk", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(extracted[1], @"F:\桌面\Tool.exe", StringComparison.OrdinalIgnoreCase),
                    "drop: ExtractDroppedPaths deduplicates multi-file drops");

                var box = new BoxData
                {
                    Title = "桌面软件",
                    Desktop = true,
                    DesktopFilter = "apps",
                    GroupByCategory = true,
                    Excluded = new List<string> { @"F:\桌面\MyGame.lnk" }
                };
                Program.S.RecentCaptured[@"F:\桌面\MyGame.lnk"] = now;

                string label;
                int n = AppCategorizer.ApplyDropToBox(box, new[] { @"F:\桌面\MyGame.lnk" }, "games", out label, false);
                check(n == 1
                    && label == "游戏与娱乐"
                    && !box.Excluded.Contains(@"F:\桌面\MyGame.lnk")
                    && box.Items.Contains(@"F:\桌面\MyGame.lnk")
                    && AppCategorizer.Classify(@"F:\桌面\MyGame.lnk") == "games"
                    && AppCategorizer.HasManualAppCategory(@"F:\桌面\MyGame.lnk")
                    && !Program.S.RecentCaptured.ContainsKey(@"F:\桌面\MyGame.lnk"),
                    "drop: dropping onto category folder assigns category, un-excludes, and clears from recent inbox");

                int n2 = AppCategorizer.ApplyDropToBox(box, new[] { @"F:\桌面\MyScript.py" }, "dev", out label, false);
                check(n2 == 1 && label == "开发与工程" && AppCategorizer.HasManualAppCategory(@"F:\桌面\MyScript.py") && AppCategorizer.Classify(@"F:\桌面\MyScript.py") == "dev",
                    "drop: non-standard app/script dropped into dev folder gets manual app category");

                int n3 = AppCategorizer.ApplyDropToBox(box, new[] { @"F:\桌面\FreshApp.lnk" }, AppCategorizer.RecentCategoryId, out label, false);
                check(n3 == 1
                    && label == "新增与下载"
                    && Program.S.RecentCaptured.ContainsKey(@"F:\桌面\FreshApp.lnk")
                    && AppCategorizer.GetManualOverride(@"F:\桌面\FreshApp.lnk") == null,
                    "drop: dropping onto 新增与下载 captures entry without polluting manual app category");

                int n4 = AppCategorizer.ApplyDropToBox(box, new[] { @"F:\桌面\VSCode.lnk" }, null, out label, false);
                check(n4 == 1 && label == "开发与工程" && box.Items.Contains(@"F:\桌面\VSCode.lnk"),
                    "drop: dropping onto box blank area adds item and reports auto-classified category");
            }
            finally
            {
                Program.S = prevS;
                Program.Preview = prevPreview;
            }
        }
    }
}
