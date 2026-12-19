using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClearDesk
{
    internal sealed class AppCategoryDef
    {
        public string Id;
        public string Name;
        public Color TintTop;
        public Color TintBottom;
        public int Order;
    }

    internal sealed class AppCategoryGroup
    {
        public string Id;
        public string Name;
        public string VirtualPath;
        public List<string> Items = new List<string>();
    }

    internal static class AppCategorizer
    {
        internal const string Prefix = "@cat:";
        internal const string RecentCategoryId = "recent";

        internal static readonly AppCategoryDef[] BuiltIn = new[]
        {
            new AppCategoryDef { Id = RecentCategoryId, Name = "新增与下载", Order = -1, TintTop = Color.FromArgb(198, 22, 146, 124), TintBottom = Color.FromArgb(224, 14, 86, 76) },
            new AppCategoryDef { Id = "dev",    Name = "开发与工程", Order = 0, TintTop = Color.FromArgb(185, 38, 78, 138),  TintBottom = Color.FromArgb(215, 22, 44, 82) },
            new AppCategoryDef { Id = "games",  Name = "游戏与娱乐", Order = 1, TintTop = Color.FromArgb(185, 88, 52, 142),  TintBottom = Color.FromArgb(215, 48, 28, 86) },
            new AppCategoryDef { Id = "social", Name = "社交与办公", Order = 2, TintTop = Color.FromArgb(185, 34, 112, 106), TintBottom = Color.FromArgb(215, 20, 66, 64) },
            new AppCategoryDef { Id = "media",  Name = "影音与创作", Order = 3, TintTop = Color.FromArgb(185, 136, 54, 86),  TintBottom = Color.FromArgb(215, 78, 28, 50) },
            new AppCategoryDef { Id = "net",    Name = "浏览与网络", Order = 4, TintTop = Color.FromArgb(185, 36, 98, 136),  TintBottom = Color.FromArgb(215, 20, 56, 82) },
            new AppCategoryDef { Id = "tools",  Name = "系统与工具", Order = 5, TintTop = Color.FromArgb(185, 68, 78, 94),   TintBottom = Color.FromArgb(215, 38, 44, 56) },
            new AppCategoryDef { Id = "other",  Name = "其他软件",   Order = 6, TintTop = Color.FromArgb(185, 64, 68, 78),   TintBottom = Color.FromArgb(215, 36, 40, 48) },
            new AppCategoryDef { Id = "docs",   Name = "文件与资料", Order = 7, TintTop = Color.FromArgb(185, 118, 92, 46),  TintBottom = Color.FromArgb(215, 68, 52, 24) }
        };

        static readonly Dictionary<string, AppCategoryDef> ById = BuiltIn.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        static readonly object CacheLock = new object();
        static readonly Dictionary<string, Tuple<DateTime, string>> AutoCache = new Dictionary<string, Tuple<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, List<string>> ActiveFolderMembers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> ActiveFolderLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static readonly string[] DevKeywords =
        {
            "visual studio", "vscode", "vs code", "pycharm", "intellij", "idea", "webstorm", "clion", "goland", "rider", "datagrip", "rubymine", "phpstorm",
            "android studio", "dev-c++", "devcpp", "codeblocks", "keil", "uvision", "uv4", "zcode", "qoder", "trae", "cursor", "windsurf", "antigravity",
            "workbuddy", "agentstage", "deepseek harness", "astrbot", "spektralab", "git", "github", "gitlab", "sourcetree", "fork", "docker", "postman",
            "apifox", "insomnia", "wireshark", "fiddler", "charles", "navicat", "dbeaver", "heidisql", "xshell", "xftp", "termius", "mobaxterm", "putty",
            "winscp", "finalshell", "windterm", "tabby", "warp", "wezterm", "alacritty", "anaconda", "miniconda", "jupyter", "matlab", "simulink",
            "labview", "ni max", "vipm", "vi package", "jki dragon", "autocad", "autodesk", "solidworks", "catia", "creo", "proe", "ug_nx", "siemens nx",
            "ansys", "abaqus", "comsol", "proteus", "altium", "kicad", "multisim", "stm32", "cubemx", "arduino", "esp-idf", "platformio", "unity hub",
            "unreal engine", "godot", "HBuilder", "微信开发者工具", "开发者", "编译器", "ollama", "lm studio", "cherry studio", "普中", "idle (python"
        };

        static readonly string[] GameKeywords =
        {
            "steam", "wegame", "epic games", "ea", "origin", "ubisoft", "uplay", "rockstar", "battle.net", "暴雪战网", "战网", "xbox", "gog galaxy",
            "paradox", "curseforge", "modrinth", "hmcl", "pcl2", "bakaxl", "mumu", "模拟器", "雷电", "蓝叠", "bluestacks", "夜神", "逍遥",
            "uu加速器", "uu_launcher", "雷神加速器", "奇游", "迅游", "ak加速器", "biubiu", "玲珑", "鲜牛", "薄荷加速器", "游戏加加", "gamepp",
            "game cheats", "风灵月影", "wemod", "cheat engine", "oopz", "kook", "开黑啦", "yy语音", "discord",
            "英雄联盟", "league of legends", "valorant", "无畏契约", "counter-strike", "csgo", "cs2", "dota", "pubg", "绝地求生", "apex", "overwatch", "守望先锋",
            "原神", "genshin", "崩坏", "星穹铁道", "鸣潮", "绝区零", "黑神话", "wukong", "我的世界", "minecraft", "worldbox", "red dead", "荒野大镖客",
            "hearts of iron", "钢铁雄心", "europa universalis", "stellaris", "群星", "civilization", "文明6", "战地", "battlefield", "call of duty", "使命召唤",
            "极限竞速", "forza", "地平线", "gta", "grand theft auto", "cyberpunk", "赛博朋克", "elden ring", "艾尔登法环", "只狼", "sekiro", "dark souls", "monster hunter", "怪物猎人",
            "baldurs gate", "博德之门", "stardew", "星露谷", "terraria", "tmodloader", "泰拉瑞亚", "palworld", "幻兽帕鲁", "goose goose duck", "鹅鸭杀", "shellshock",
            "sos ops", "装甲纷争", "reliccardinal", "age of empires", "帝国时代", "永劫无间", "naraka", "三角洲行动", "逃离塔科夫", "tarkov",
            "brotato", "土豆兄弟", "left 4 dead", "求生之路", "rusted warfare", "铁锈战争", "muv-luv", "draw & guess", "你画我猜", "逆水寒", "剑网3", "梦幻西游", "穿越火线", "地下城与勇士"
        };

        static readonly string[] SocialOfficeKeywords =
        {
            "微信", "weixin", "wechat", "qq", "tim", "飞书", "feishu", "lark", "钉钉", "dingtalk", "企业微信", "wxwork", "telegram", "whatsapp", "line",
            "skype", "slack", "teams", "zoom", "腾讯会议", "wemeet", "voov", "welink",
            "word", "excel", "powerpoint", "outlook", "onenote", "access", "publisher", "visio", "wps", "office", "永中", "libreoffice",
            "notion", "obsidian", "logseq", "typora", "marktext", "语雀", "有道云笔记", "印象笔记", "evernote", "思源笔记", "flomo", "幕布",
            "xmind", "mindmaster", "亿图", "draw.io", "acrobat", "foxit", "福昕", "sumatrapdf", "pdf", "cajviewer", "知网", "zotero", "endnote", "noteexpress",
            "时栖", "lifeos", "滴答清单", "ticktick", "todoist"
        };

        static readonly string[] MediaCreativeKeywords =
        {
            "网易云音乐", "cloudmusic", "qq音乐", "qqmusic", "酷狗", "kugou", "酷我", "kuwo", "汽水音乐", "spotify", "apple music", "itunes", "foobar", "aimp", "musicbee", "洛雪", "lx music",
            "哔哩哔哩", "bilibili", "抖音", "douyin", "快手", "爱奇艺", "iqiyi", "腾讯视频", "qqlive", "优酷", "youku", "芒果tv",
            "potplayer", "vlc", "mpv", "kmplayer", "暴风影音", "射手影音", "jellyfin", "plex", "emby", "kodi",
            "剪映", "jianying", "capcut", "必剪", "premiere", "after effects", "audition", "media encoder", "davinci", "达芬奇", "final cut", "vegas",
            "photoshop", "illustrator", "lightroom", "indesign", "animate", "xd", "figma", "sketch", "canva", "醒图", "美图秀秀", "光影魔术手", "sai", "clip studio", "krita", "gimp",
            "blender", "cinema 4d", "c4d", "maya", "3ds max", "zbrush", "substance", "houdini",
            "obs", "streamlabs", "直播伴侣", "直播姬", "wallpaper engine", "壁纸引擎", "lively wallpaper", "rainmeter", "放松时光", "lo-fi", "fl studio", "cubase", "studio one", "reaper", "media bar", "afmedia"
        };

        static readonly string[] NetBrowserKeywords =
        {
            "edge", "chrome", "firefox", "火狐", "brave", "opera", "vivaldi", "arc", "zen browser", "yandex", "safari", "tor browser",
            "夸克", "quark", "uc", "浏览器", "cent browser", "360极速", "猎豹", "星愿",
            "豆包", "doubao", "gemini", "copilot", "chatgpt", "claude", "kimi", "元宝", "通义", "文心", "智谱", "perplexity", "poe",
            "clash", "verge", "v2ray", "nekoray", "mihomo", "hiddify", "sing-box", "shadowsocks", "proxifier", "sstap",
            "tailscale", "zerotier", "radmin", "wireguard", "openvpn", "easytier", "蒲公英", "花生壳", "frp",
            "todesk", "向日葵", "sunlogin", "parsec", "moonlight", "sunshine", "rustdesk", "anydesk", "teamviewer", "远程桌面",
            "internet download manager", "idm", "idman", "motrix", "neat download", "fdm", "free download", "迅雷", "thunder", "qbittorrent", "bitcomet", "比特彗星", "aria2",
            "百度网盘", "baidunetdisk", "阿里云盘", "adrive", "天翼云盘", "123云盘", "onedrive", "google drive", "dropbox", "坚果云", "pikpak"
        };

        static readonly string[] SystemToolKeywords =
        {
            "此电脑", "回收站", "控制面板", "用户文件夹", "file explorer", "资源管理器", "explorer",
            "everything", "listary", "utools", "wox", "flow launcher", "powertoys", "quicklook", "seer",
            "bandizip", "7-zip", "7zip", "winrar", "peazip", "nanazip", "好压", "快压",
            "geek", "hibit", "revo", "bcuninstaller", "wiztree", "spacesniffer", "treesize", "ccleaner", "bleachbit", "dism++",
            "火绒", "huorong", "卡巴斯基", "kaspersky", "bitdefender", "eset", "norton", "mcafee", "avast", "360安全", "电脑管家", "鲁大师", "垃圾清理", "断网修复",
            "图吧工具箱", "卡硬工具箱", "cpu-z", "gpu-z", "aida64", "hwinfo", "hwmonitor", "furmark", "3dmark", "cinebench", "crystaldisk", "diskgenius", "傲梅", "分区助手", "ventoy", "rufus",
            "微星小飞机", "afterburner", "rtss", "logitech", "g hub", "lghub", "razer", "synapse", "雷蛇", "corsair", "icue", "steelseries",
            "华硕大厅", "armoury crate", "天选姬", "g-helper", "联想电脑管家", "legion zone", "omen", "惠普", "dell", "alienware", "nvidia", "geforce", "amd software", "intel",
            "windhawk", "translucenttb", "startallback", "start11", "fences", "cleardesk", "wisland", "灵动岛", "dotisle", "点屿", "deskbox", "lume",
            "snipaste", "pixpin", "sharex", "faststone", "bandicam", "ev录屏", "向日葵", "cap工具箱"
        };

        internal static bool IsVirtualCategory(string path)
        {
            return !string.IsNullOrEmpty(path) && path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static string CategoryIdFromVirtual(string path)
        {
            return IsVirtualCategory(path) ? path.Substring(Prefix.Length) : null;
        }

        internal static string VirtualPathFor(string categoryId, string scope)
        {
            return Prefix + scope + ":" + categoryId;
        }

        internal static string ParseCategoryId(string virtualPath)
        {
            if (!IsVirtualCategory(virtualPath)) return null;
            string body = virtualPath.Substring(Prefix.Length);
            int colon = body.IndexOf(':');
            return colon >= 0 ? body.Substring(colon + 1) : body;
        }

        internal static string CategoryName(string categoryId)
        {
            if (string.IsNullOrEmpty(categoryId)) return "其他软件";
            AppCategoryDef def;
            if (ById.TryGetValue(categoryId, out def)) return def.Name;
            return categoryId;
        }

        internal static int CategoryOrder(string categoryId)
        {
            AppCategoryDef def;
            return ById.TryGetValue(categoryId ?? "", out def) ? def.Order : 100;
        }

        internal static string DisplayLabel(string virtualPath)
        {
            lock (CacheLock)
            {
                string label;
                if (ActiveFolderLabels.TryGetValue(virtualPath, out label)) return label;
            }
            return CategoryName(ParseCategoryId(virtualPath));
        }

        internal static string OverrideKey(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (SystemItems.IsSystem(path)) return path;
            return Path.GetFileName(path);
        }

        internal static string GetManualOverride(string path)
        {
            var map = Program.S == null ? null : Program.S.AppCategoryOverrides;
            if (map == null || map.Count == 0 || string.IsNullOrEmpty(path)) return null;
            string v;
            if (map.TryGetValue(path, out v) && !string.IsNullOrWhiteSpace(v)) return v.Trim();
            string key = OverrideKey(path);
            if (!string.IsNullOrEmpty(key) && map.TryGetValue(key, out v) && !string.IsNullOrWhiteSpace(v)) return v.Trim();
            return null;
        }

        internal static bool HasManualAppCategory(string path)
        {
            string manual = GetManualOverride(path);
            return !string.IsNullOrEmpty(manual)
                && !string.Equals(manual, "docs", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(manual, RecentCategoryId, StringComparison.OrdinalIgnoreCase);
        }

        internal static void SetManualOverride(string path, string categoryId, bool save = true)
        {
            if (Program.S == null || string.IsNullOrEmpty(path)) return;
            if (Program.S.AppCategoryOverrides == null)
                Program.S.AppCategoryOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string key = OverrideKey(path);
            if (string.IsNullOrWhiteSpace(categoryId))
            {
                Program.S.AppCategoryOverrides.Remove(path);
                if (!string.IsNullOrEmpty(key)) Program.S.AppCategoryOverrides.Remove(key);
            }
            else
            {
                Program.S.AppCategoryOverrides[string.IsNullOrEmpty(key) ? path : key] = categoryId.Trim();
            }
            Invalidate(path);
            if (save) Program.Save();
        }

        internal static DragDropEffects DropEffectFor(IDataObject data, DragDropEffects allowed)
        {
            if (data == null) return DragDropEffects.None;
            if (data.GetDataPresent("ClearDesk.Reference"))
            {
                string r = data.GetData("ClearDesk.Reference") as string;
                if (!string.IsNullOrWhiteSpace(r) && !IsVirtualCategory(r))
                    return (allowed & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.Copy;
                return DragDropEffects.None;
            }
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                // Never return Move for external Explorer drops so Windows never deletes or moves the source file
                if ((allowed & DragDropEffects.Link) != 0) return DragDropEffects.Link;
                if ((allowed & DragDropEffects.Copy) != 0) return DragDropEffects.Copy;
            }
            return DragDropEffects.None;
        }

        internal static List<string> ExtractDroppedPaths(IDataObject data)
        {
            var result = new List<string>();
            if (data == null) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (data.GetDataPresent("ClearDesk.Reference"))
            {
                string r = data.GetData("ClearDesk.Reference") as string;
                if (!string.IsNullOrWhiteSpace(r) && !IsVirtualCategory(r))
                {
                    if (Program.Preview || SystemItems.IsSystem(r) || r.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || File.Exists(r) || Directory.Exists(r))
                        if (seen.Add(r)) result.Add(r);
                }
            }
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                var arr = data.GetData(DataFormats.FileDrop) as string[];
                if (arr != null)
                {
                    foreach (var raw in arr)
                    {
                        if (string.IsNullOrWhiteSpace(raw) || IsVirtualCategory(raw)) continue;
                        string p = raw.Trim();
                        if (!Program.Preview && !File.Exists(p) && !Directory.Exists(p)) continue;
                        if (seen.Add(p)) result.Add(p);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Assigns dropped desktop/external/internal items into a box and optionally into a specific category folder
        /// without moving or modifying any file on disk.
        /// </summary>
        internal static int ApplyDropToBox(BoxData state, IEnumerable<string> rawPaths, string targetCategoryId, out string targetCategoryLabel, bool save = true)
        {
            targetCategoryLabel = null;
            if (state == null || rawPaths == null) return 0;
            var items = rawPaths.Where(p => !string.IsNullOrWhiteSpace(p) && !IsVirtualCategory(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (items.Count == 0) return 0;

            bool isRecent = string.Equals(targetCategoryId, RecentCategoryId, StringComparison.OrdinalIgnoreCase);
            bool hasConcreteCategory = !string.IsNullOrWhiteSpace(targetCategoryId) && !isRecent;
            string filter = DesktopClassifier.NormalizeFilter(state.DesktopFilter);
            int count = 0;

            foreach (var p in items)
            {
                state.Excluded.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));

                if (isRecent)
                {
                    RecentCaptureService.RecordCaptured(p, DateTime.UtcNow.Ticks);
                    count++;
                    continue;
                }

                if (!state.Items.Contains(p, StringComparer.OrdinalIgnoreCase))
                    state.Items.Add(p);

                if (hasConcreteCategory)
                {
                    SetManualOverride(p, targetCategoryId, false);
                    RecentCaptureService.DismissItem(p, false);
                }
                else if (state.Desktop && filter == "apps" && !DesktopClassifier.IsApp(p) && !HasManualAppCategory(p))
                {
                    SetManualOverride(p, "other", false);
                }

                DesktopClassifier.Invalidate(p);
                Invalidate(p);
                count++;
            }

            if (isRecent)
                targetCategoryLabel = CategoryName(RecentCategoryId);
            else if (hasConcreteCategory)
                targetCategoryLabel = CategoryName(targetCategoryId);
            else if (state.GroupByCategory && items.Count == 1)
                targetCategoryLabel = CategoryName(Classify(items[0]));

            if (save) Program.Save();
            return count;
        }

        internal static List<KeyValuePair<string, string>> AllCategoriesForMenu()
        {
            var list = BuiltIn.Where(b => b.Id != "docs" && b.Id != RecentCategoryId).Select(b => new KeyValuePair<string, string>(b.Id, b.Name)).ToList();
            var map = Program.S == null ? null : Program.S.AppCategoryOverrides;
            if (map != null)
            {
                foreach (var custom in map.Values.Where(v => !string.IsNullOrWhiteSpace(v) && !ById.ContainsKey(v)).Distinct(StringComparer.OrdinalIgnoreCase))
                    list.Add(new KeyValuePair<string, string>(custom, custom));
            }
            return list;
        }

        internal static string Classify(string path)
        {
            if (string.IsNullOrEmpty(path)) return "other";
            string manual = GetManualOverride(path);
            if (!string.IsNullOrEmpty(manual)) return manual;
            if (SystemItems.IsSystem(path)) return "tools";
            if (!DesktopClassifier.IsApp(path)) return "docs";

            DateTime mtime = DateTime.MinValue;
            try { if (File.Exists(path)) mtime = File.GetLastWriteTimeUtc(path); } catch { }
            lock (CacheLock)
            {
                Tuple<DateTime, string> hit;
                if (AutoCache.TryGetValue(path, out hit) && hit.Item1 == mtime)
                    return hit.Item2;
            }

            string cat = DetectCategory(path);
            lock (CacheLock)
            {
                if (AutoCache.Count > 1024) AutoCache.Clear();
                AutoCache[path] = Tuple.Create(mtime, cat);
            }
            return cat;
        }

        static string DetectCategory(string path)
        {
            string display = Program.DisplayName(path) ?? "";
            string fileName = Path.GetFileNameWithoutExtension(path) ?? "";
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            string target = "";
            string urlContent = "";

            if (ext == ".lnk")
            {
                try { target = AdminRun.ShortcutTarget(path) ?? ""; } catch { }
            }
            else if (ext == ".url")
            {
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length < 32768)
                        urlContent = File.ReadAllText(path);
                }
                catch { }
            }

            string combined = (display + " | " + fileName + " | " + Path.GetFileNameWithoutExtension(target)).ToLowerInvariant();
            string fullTargetLower = (target ?? "").Replace('/', '\\').ToLowerInvariant();

            // Check explicit creative/tool names BEFORE generic steam:// URL check (e.g. Wallpaper Engine, OBS Studio on Steam)
            if (ContainsAny(combined, MediaCreativeKeywords)) return "media";
            if (ContainsAny(combined, DevKeywords)) return "dev";
            if (ContainsAny(combined, SocialOfficeKeywords)) return "social";

            if (!string.IsNullOrEmpty(urlContent))
            {
                string ul = urlContent.ToLowerInvariant();
                if (ul.Contains("steam://rungameid/") || ul.Contains("com.epicgames.launcher://")
                    || ul.Contains("uplay://") || ul.Contains("wegame://") || ul.Contains("battlenet://") || ul.Contains("origin://"))
                    return "games";
                if (ul.Contains("http://") || ul.Contains("https://"))
                {
                    if (ContainsAny(combined, GameKeywords)) return "games";
                    return "net";
                }
            }

            if (ContainsAny(combined, GameKeywords)) return "games";
            if (ContainsAny(combined, NetBrowserKeywords)) return "net";
            if (ContainsAny(combined, SystemToolKeywords)) return "tools";

            // Inspect install path segments
            if (!string.IsNullOrEmpty(fullTargetLower))
            {
                if (ContainsAny(fullTargetLower, new[] { "\\steamapps\\", "\\steamlibrary\\", "\\epic games\\", "\\wegame\\", "\\ubisoft\\", "\\ea games\\", "\\rockstar games\\", "\\riot games\\", "\\battle.net\\", "\\mihoyo\\", "\\hypergryph\\", "\\kuro games\\" }))
                    return "games";
                if (ContainsAny(fullTargetLower, new[] { "\\jetbrains\\", "\\microsoft vs code\\", "\\microsoft visual studio\\", "\\android studio\\", "\\keil", "\\uv4\\", "\\c51\\", "\\national instruments\\", "\\labview", "\\autodesk\\", "\\autocad", "\\siemens\\", "\\ug_nx", "\\git\\", "\\python", "\\nodejs\\", "\\cursor\\", "\\trae", "\\qoder", "\\antigravity\\" }))
                    return "dev";
                if (ContainsAny(fullTargetLower, new[] { "\\tencent\\weixin", "\\tencent\\wechat", "\\tencent\\qq", "\\feishu\\", "\\dingtalk\\", "\\kingsoft\\wps", "\\microsoft office\\" }))
                    return "social";
                if (ContainsAny(fullTargetLower, new[] { "\\cloudmusic\\", "\\qqmusic\\", "\\kugou\\", "\\bilibili\\", "\\jianyingpro\\", "\\adobe\\", "\\obs-studio\\" }))
                    return "media";
                if (ContainsAny(fullTargetLower, new[] { "\\google\\chrome\\", "\\microsoft\\edge\\", "\\mozilla firefox\\", "\\clash", "\\tailscale\\", "\\todesk\\", "\\internet download manager\\" }))
                    return "net";
                if (ContainsAny(fullTargetLower, new[] { "\\windows\\system32\\", "\\huorong\\", "\\kaspersky", "\\bandizip\\", "\\7-zip\\", "\\winrar\\", "\\logitech\\", "\\windhawk\\" }))
                    return "tools";
            }

            if (ext == ".py" || ext == ".ps1" || ext == ".sh") return "dev";
            if (ext == ".msc" || ext == ".cpl") return "tools";

            return "other";
        }

        static bool ContainsAny(string haystack, string[] needles)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            for (int i = 0; i < needles.Length; i++)
            {
                string n = needles[i];
                int idx = haystack.IndexOf(n, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) continue;
                // Short ASCII tokens (<= 3 chars like "qq", "ea", "ug", "nx", "yy") require word boundary so "request" doesn't match "qq" or "clean" doesn't match "ea"
                if (n.Length <= 3 && IsAsciiAlphaNum(n))
                {
                    bool leftOk = idx == 0 || !IsAsciiLetterOrDigit(haystack[idx - 1]);
                    bool rightOk = idx + n.Length >= haystack.Length || !IsAsciiLetterOrDigit(haystack[idx + n.Length]);
                    if (!leftOk || !rightOk) continue;
                }
                return true;
            }
            return false;
        }

        static bool IsAsciiAlphaNum(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (s[i] > 127) return false;
            return true;
        }

        static bool IsAsciiLetterOrDigit(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        static string NormShortcutTitle(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (char ch in name.ToLowerInvariant())
            {
                if (char.IsWhiteSpace(ch) || ch == '™' || ch == '®' || ch == '：' || ch == ':' || ch == '!' || ch == '！' || ch == '·')
                    continue;
                sb.Append(ch);
            }
            return sb.ToString();
        }

        static int ExtPriority(string path)
        {
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (ext == ".lnk") return 3;
            if (ext == ".exe") return 2;
            if (ext == ".url") return 1;
            return 2;
        }

        /// <summary>Deduplicates redundant .url + .lnk or .lnk + .exe pairs of the same app on the desktop (keeps .lnk first), without touching disk files.</summary>
        internal static List<string> DeduplicateShortcuts(IEnumerable<string> items)
        {
            var raw = (items ?? Enumerable.Empty<string>()).ToList();
            if (Program.Preview || raw.Count <= 1) return raw;

            var lnkNorms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in raw)
            {
                if (string.Equals(Path.GetExtension(p), ".lnk", StringComparison.OrdinalIgnoreCase))
                    lnkNorms.Add(NormShortcutTitle(Program.DisplayName(p)));
            }

            var bestByNorm = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var p in raw)
            {
                if (string.IsNullOrEmpty(p) || SystemItems.IsSystem(p) || Directory.Exists(p))
                {
                    order.Add(p);
                    continue;
                }
                string ext = (Path.GetExtension(p) ?? "").ToLowerInvariant();
                if (ext != ".lnk" && ext != ".url" && ext != ".exe")
                {
                    order.Add(p);
                    continue;
                }
                string disp = Program.DisplayName(p) ?? "";
                // e.g. "Wallpaper Engine：壁纸引擎.url" when "Wallpaper Engine.lnk" already exists
                if (ext == ".url")
                {
                    int colon = disp.IndexOfAny(new[] { '：', ':' });
                    if (colon > 2)
                    {
                        string prefixNorm = NormShortcutTitle(disp.Substring(0, colon));
                        if (lnkNorms.Contains(prefixNorm)) continue;
                    }
                }
                string norm = NormShortcutTitle(disp);
                if (norm.Length == 0) { order.Add(p); continue; }
                string existing;
                if (!bestByNorm.TryGetValue(norm, out existing))
                {
                    bestByNorm[norm] = p;
                    order.Add(p);
                }
                else if (ExtPriority(p) > ExtPriority(existing))
                {
                    int idx = order.IndexOf(existing);
                    if (idx >= 0) order[idx] = p;
                    bestByNorm[norm] = p;
                }
            }
            return order;
        }

        internal static void Invalidate(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (CacheLock) AutoCache.Remove(path);
        }

        internal static void ClearCacheAndReclassify()
        {
            List<string> oldVirtuals;
            lock (CacheLock)
            {
                AutoCache.Clear();
                oldVirtuals = ActiveFolderMembers.Keys.ToList();
                ActiveFolderMembers.Clear();
                ActiveFolderLabels.Clear();
            }
            foreach (var v in oldVirtuals) IconCache.Forget(v);
            RefreshAllViews();
        }

        internal static List<AppCategoryGroup> BuildGroups(IEnumerable<string> items, string scope)
        {
            var dict = new Dictionary<string, AppCategoryGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in DeduplicateShortcuts(items))
            {
                if (string.IsNullOrEmpty(p) || IsVirtualCategory(p)) continue;
                string cid = Classify(p);
                AppCategoryGroup g;
                if (!dict.TryGetValue(cid, out g))
                {
                    string vpath = VirtualPathFor(cid, scope);
                    g = new AppCategoryGroup { Id = cid, Name = CategoryName(cid), VirtualPath = vpath };
                    dict[cid] = g;
                }
                g.Items.Add(p);
            }

            var groups = dict.Values
                .OrderBy(g => CategoryOrder(g.Id))
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            lock (CacheLock)
            {
                foreach (var g in groups)
                {
                    var top4 = g.Items.Take(4).ToList();
                    List<string> prev;
                    string prevLabel;
                    string newLabel = g.Name + " (" + g.Items.Count + ")";
                    bool changed = !ActiveFolderMembers.TryGetValue(g.VirtualPath, out prev)
                        || !prev.SequenceEqual(top4, StringComparer.OrdinalIgnoreCase)
                        || !ActiveFolderLabels.TryGetValue(g.VirtualPath, out prevLabel)
                        || !string.Equals(prevLabel, newLabel, StringComparison.Ordinal);
                    ActiveFolderMembers[g.VirtualPath] = top4;
                    ActiveFolderLabels[g.VirtualPath] = newLabel;
                    if (changed) IconCache.Forget(g.VirtualPath);
                }
            }

            return groups;
        }

        internal static List<AppCategoryGroup> BuildGroupsWithRecent(IEnumerable<string> items, string scope, IEnumerable<string> recentItems, bool includeEmptyRecent)
        {
            var groups = BuildGroups(items, scope);
            var recentList = (recentItems ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrEmpty(p) && !IsVirtualCategory(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!includeEmptyRecent && recentList.Count == 0)
                return groups;

            string vpath = VirtualPathFor(RecentCategoryId, scope);
            var recentGroup = new AppCategoryGroup
            {
                Id = RecentCategoryId,
                Name = CategoryName(RecentCategoryId),
                VirtualPath = vpath,
                Items = recentList
            };

            lock (CacheLock)
            {
                var top4 = recentList.Take(4).ToList();
                List<string> prev;
                string prevLabel;
                string newLabel = recentGroup.Name + " (" + recentList.Count + ")";
                bool changed = !ActiveFolderMembers.TryGetValue(vpath, out prev)
                    || !prev.SequenceEqual(top4, StringComparer.OrdinalIgnoreCase)
                    || !ActiveFolderLabels.TryGetValue(vpath, out prevLabel)
                    || !string.Equals(prevLabel, newLabel, StringComparison.Ordinal);
                ActiveFolderMembers[vpath] = top4;
                ActiveFolderLabels[vpath] = newLabel;
                if (changed) IconCache.Forget(vpath);
            }

            groups.Insert(0, recentGroup);
            return groups;
        }

        internal static ImageSource RenderFolderIcon(string virtualPath)
        {
            List<string> members;
            lock (CacheLock)
            {
                if (!ActiveFolderMembers.TryGetValue(virtualPath, out members))
                    members = new List<string>();
                else
                    members = members.ToList();
            }

            string cid = ParseCategoryId(virtualPath) ?? "other";
            AppCategoryDef def;
            if (!ById.TryGetValue(cid, out def))
                def = new AppCategoryDef { Id = cid, Name = cid, TintTop = Color.FromArgb(185, 58, 76, 108), TintBottom = Color.FromArgb(215, 32, 42, 62) };

            var subIcons = new ImageSource[4];
            for (int i = 0; i < 4 && i < members.Count; i++)
            {
                try { subIcons[i] = Native.Icon(members[i]); } catch { }
            }

            const int S = 128;
            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (var dc = dv.RenderOpen())
            {
                var outer = new Rect(6, 6, 116, 116);
                var bg = new LinearGradientBrush(def.TintTop, def.TintBottom, 90);
                var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), 1.6);
                dc.DrawRoundedRectangle(bg, borderPen, outer, 28, 28);

                // Subtle top glass sheen
                var sheen = new LinearGradientBrush(Color.FromArgb(52, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
                dc.DrawRoundedRectangle(sheen, null, new Rect(8, 8, 112, 52), 26, 26);

                double[,] coords = { { 20, 20 }, { 68, 20 }, { 20, 68 }, { 68, 68 } };
                var slotFill = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                for (int i = 0; i < 4; i++)
                {
                    var slot = new Rect(coords[i, 0], coords[i, 1], 40, 40);
                    if (subIcons[i] != null)
                    {
                        dc.DrawRoundedRectangle(slotFill, null, slot, 10, 10);
                        dc.DrawImage(subIcons[i], new Rect(slot.X + 2, slot.Y + 2, 36, 36));
                    }
                    else
                    {
                        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)), null, slot, 10, 10);
                    }
                }

                // Visual cue on the "新增与下载" smart folder: subtle bright emerald dot when items exist
                if (string.Equals(cid, RecentCategoryId, StringComparison.OrdinalIgnoreCase) && members.Count > 0)
                {
                    var halo = new SolidColorBrush(Color.FromArgb(110, 94, 255, 214));
                    var dot = new SolidColorBrush(Color.FromArgb(245, 72, 245, 194));
                    var dotPen = new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), 1.6);
                    dc.DrawEllipse(halo, null, new Point(108, 20), 13, 13);
                    dc.DrawEllipse(dot, dotPen, new Point(108, 20), 8.5, 8.5);
                }
            }

            var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        internal static void RefreshAllViews()
        {
            foreach (var w in Program.OpenWindows.ToArray())
            {
                if (w.WasClosed) continue;
                var o = w as OrganizerWindow; if (o != null) o.RefreshCategories();
                var l = w as LaunchpadWindow; if (l != null) l.ReloadItems();
            }
        }

        internal static System.Windows.Controls.MenuItem BuildMoveCategoryMenu(Window owner, string path, Action onAssigned = null)
        {
            var move = new System.Windows.Controls.MenuItem { Header = "软件分类文件夹" };
            string current = Classify(path);
            bool hasManual = GetManualOverride(path) != null;
            foreach (var kv in AllCategoriesForMenu())
            {
                string cid = kv.Key;
                var item = new System.Windows.Controls.MenuItem
                {
                    Header = kv.Value,
                    IsCheckable = true,
                    IsChecked = string.Equals(current, cid, StringComparison.OrdinalIgnoreCase)
                };
                item.Click += delegate
                {
                    SetManualOverride(path, cid);
                    if (onAssigned != null) onAssigned();
                    RefreshAllViews();
                };
                move.Items.Add(item);
            }
            move.Items.Add(new System.Windows.Controls.Separator());
            var custom = new System.Windows.Controls.MenuItem { Header = "新建自定义分类…" };
            custom.Click += delegate { PromptCustomCategory(owner, path, onAssigned); };
            move.Items.Add(custom);
            if (hasManual)
            {
                var reset = new System.Windows.Controls.MenuItem { Header = "恢复自动识别" };
                reset.Click += delegate
                {
                    SetManualOverride(path, null);
                    if (onAssigned != null) onAssigned();
                    RefreshAllViews();
                };
                move.Items.Add(reset);
            }
            return move;
        }

        static void PromptCustomCategory(Window owner, string path, Action onAssigned = null)
        {
            var dialog = new Window
            {
                Owner = owner,
                Title = "新建软件分类",
                Width = 360,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Background = Brushes.White,
                Resources = SettingsTheme.Create()
            };
            var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "分类文件夹名称（例如：专业仿真、AI 工具、常用脚本）", Margin = new Thickness(0, 0, 0, 8) });
            var box = new System.Windows.Controls.TextBox { Text = "" };
            panel.Children.Add(box);
            var actions = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancel = new System.Windows.Controls.Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            var ok = new System.Windows.Controls.Button { Content = "确定", IsDefault = true };
            ok.Click += delegate
            {
                string name = (box.Text ?? "").Trim();
                if (name.Length > 0)
                {
                    SetManualOverride(path, name);
                    if (onAssigned != null) onAssigned();
                    RefreshAllViews();
                    dialog.Close();
                }
            };
            actions.Children.Add(cancel);
            actions.Children.Add(ok);
            panel.Children.Add(actions);
            dialog.Content = panel;
            dialog.Loaded += delegate { box.Focus(); };
            dialog.ShowDialog();
        }
    }
}
