using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ClearDesk
{
    internal static class DesktopClassifier
    {
        static readonly HashSet<string> AppExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".appref-ms", ".url", ".msi", ".bat", ".cmd", ".com", ".msc", ".cpl", ".vbs", ".ps1"
        };
        static readonly HashSet<string> LinkTargetAppExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "", ".exe", ".appref-ms", ".msi", ".bat", ".cmd", ".com", ".msc", ".cpl", ".vbs", ".ps1", ".pyw", ".jar"
        };
        static readonly HashSet<string> TempDownloadExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".crdownload", ".part", ".opdownload", ".tmp", ".ucdownloading", ".downloading", ".download",
            ".td", ".xltd", ".aria2", ".!ut", ".!qb", ".fdmdownload", ".partial", ".bc!"
        };
        static readonly string[] TempDownloadSuffixes =
        {
            ".td.cfg", ".baiduyun.downloading", ".baiduyun.p.downloading"
        };
        static readonly object CacheLock = new object();
        static readonly Dictionary<string, Tuple<DateTime, bool>> LnkCache = new Dictionary<string, Tuple<DateTime, bool>>(StringComparer.OrdinalIgnoreCase);

        internal static bool IsTempDownload(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (TempDownloadExts.Contains(Path.GetExtension(path))) return true;
            string name = Path.GetFileName(path) ?? "";
            for (int i = 0; i < TempDownloadSuffixes.Length; i++)
                if (name.EndsWith(TempDownloadSuffixes[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static bool IsIgnoredNameOrTemp(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return true;
            string name = Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(name)) return true;
            if (name.StartsWith("~$", StringComparison.Ordinal)
                || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
                || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase))
                return true;
            return IsTempDownload(path);
        }

        internal static void Invalidate(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (CacheLock) LnkCache.Remove(path);
        }

        internal static string NormalizeFilter(string filter)
        {
            if (string.Equals(filter, "apps", StringComparison.OrdinalIgnoreCase)) return "apps";
            if (string.Equals(filter, "files", StringComparison.OrdinalIgnoreCase)) return "files";
            return "all";
        }

        internal static bool Matches(string path, string filter)
        {
            string f = NormalizeFilter(filter);
            if (f == "all") return true;
            bool app = IsApp(path);
            return f == "apps" ? app : !app;
        }

        internal static bool IsApp(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (SystemItems.IsSystem(path)) return true;
            if (Directory.Exists(path)) return false;
            string ext = Path.GetExtension(path);
            if (AppExts.Contains(ext)) return true;
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                return IsAppShortcut(path);
            return false;
        }

        static bool IsAppShortcut(string path)
        {
            DateTime mtime = DateTime.MinValue;
            try { mtime = File.GetLastWriteTimeUtc(path); } catch { }
            lock (CacheLock)
            {
                Tuple<DateTime, bool> cached;
                if (LnkCache.TryGetValue(path, out cached) && cached.Item1 == mtime)
                    return cached.Item2;
            }
            bool isApp = true;
            try
            {
                string target = AdminRun.ShortcutTarget(path);
                if (!string.IsNullOrEmpty(target) && !target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(target)) isApp = false;
                    else isApp = LinkTargetAppExts.Contains(Path.GetExtension(target));
                }
            }
            catch { isApp = true; }
            lock (CacheLock)
            {
                if (LnkCache.Count > 512) LnkCache.Clear();
                LnkCache[path] = Tuple.Create(mtime, isApp);
            }
            return isApp;
        }
    }

    internal static class OrganizerFiles
    {
        internal static string Folder(BoxData box)
        {
            if (box.Desktop && !Program.Preview) return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            Guid id; string segment = Guid.TryParse(box.Id, out id) ? id.ToString("N") : "desktop";
            return Path.Combine(Program.Data, "Files", segment);
        }
        internal static bool ValidName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith(".") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == "..") return false;
            string stem = name.Split('.')[0].ToUpperInvariant();
            return !new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem);
        }
        internal static string Create(BoxData box, string name, bool directory)
        {
            if (!ValidName(name)) throw new ArgumentException("名称不可为空，不能包含路径或 Windows 保留字符。");
            string folder = Folder(box); Directory.CreateDirectory(folder);
            string stem = directory ? name : Path.GetFileNameWithoutExtension(name), extension = directory ? "" : Path.GetExtension(name);
            for (int i=0;i<10000;i++)
            {
                string path = Path.Combine(folder, i==0 ? name : stem+" ("+i+")"+extension);
                if(File.Exists(path) || Directory.Exists(path)) continue;
                if (directory) Directory.CreateDirectory(path);
                else
                {
                    try { using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { } }
                    catch(IOException) { if(File.Exists(path)||Directory.Exists(path)) continue; throw; }
                }
                if(!box.Items.Contains(path,StringComparer.OrdinalIgnoreCase)) box.Items.Add(path);
                box.Excluded.RemoveAll(p=>string.Equals(p,path,StringComparison.OrdinalIgnoreCase));
                Program.Save(); return path;
            }
            throw new IOException("同名项目过多，请更换名称。");
        }
        internal static void Prompt(Window owner, BoxData box, string initial, bool directory, Action refresh)
        {
            var dialog = new Window { Owner=owner, Title=directory?"新建文件夹":"新建文件", Width=440, SizeToContent=SizeToContent.Height, ResizeMode=ResizeMode.NoResize, WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=System.Windows.Media.Brushes.White, Resources=SettingsTheme.Create() };
            var panel=new StackPanel { Margin=new Thickness(24) };
            panel.Children.Add(new TextBlock { Text="名称", Margin=new Thickness(0,0,0,8) });
            var name=new TextBox { Text=initial }; panel.Children.Add(name);
            panel.Children.Add(new TextBlock { Text="保存到："+Folder(box)+"\n同名项目自动编号，不覆盖原文件。", TextWrapping=TextWrapping.Wrap, Foreground=System.Windows.Media.Brushes.SlateGray, Margin=new Thickness(0,12,0,12) });
            var error=new TextBlock { Foreground=System.Windows.Media.Brushes.IndianRed, TextWrapping=TextWrapping.Wrap }; panel.Children.Add(error);
            var actions=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
            var cancel=new Button { Content="取消",IsCancel=true,Margin=new Thickness(0,8,8,0) }; actions.Children.Add(cancel);
            var create=new Button { Content="创建",IsDefault=true,Margin=new Thickness(0,8,0,0) }; actions.Children.Add(create);
            create.Click+=delegate { try { Create(box,name.Text,directory); refresh(); dialog.Close(); } catch(Exception ex) { error.Text=ex.Message; } };
            panel.Children.Add(actions); dialog.Content=panel; dialog.Loaded+=delegate { name.Focus(); name.SelectAll(); }; dialog.ShowDialog();
        }
    }
}
