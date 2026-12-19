using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ClearDesk
{
    public class OrganizerWindow : GlassWindow
    {
        readonly FluidGrid items = new FluidGrid();
        readonly Grid chrome = new Grid();
        readonly Border searchBox;
        readonly TextBox search;
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly Button foldButton;
        readonly Button backButton;
        readonly Border dropBanner;
        readonly TextBlock dropBannerText;
        readonly Brush normalFrameBorder;
        Button searchButton;
        string activeCategory;
        string activeCategoryTitle;
        string hoveredFolderVirtualPath;
        bool dragActive;
        bool autoExpandedForDrag;
        DispatcherTimer dragLeaveTimer;
        DispatcherTimer autoExpandTimer;
        DispatcherTimer backHoverTimer;
        internal const double MinW = 120, MinH = 96, CompactW = 240, MinSearchW = 200;      // 2.3.1: as small as the folder widget; below CompactW the header is thin and the tiles smaller
        MenuItem searchItem;
        internal bool Compact { get { return Width < CompactW; } }
        double HeaderH { get { return Compact ? 36 : 58; } }
        internal void TestToggleSearch() { searchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        DispatcherTimer debounce;
        bool searchOpen;
        List<string> all = new List<string>();
        List<string> filtered = new List<string>();
        public OrganizerWindow(BoxData state) : base(state, state.Title)
        {
            Root.Children.Remove(Layout);
            Layout.Children.Remove(Header);
            Root.Children.Add(chrome);
            chrome.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
            chrome.RowDefinitions.Add(new RowDefinition());
            chrome.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
            Heading.TextTrimming = TextTrimming.CharacterEllipsis;
            Header.Margin = new Thickness(22, 0, 16, 0);
            Header.LastChildFill = true;
            Header.Children.Clear();
            Heading.Text = "▦   " + State.Title;
            Heading.FontSize = 13;
            Heading.VerticalAlignment = VerticalAlignment.Center;
            Heading.ToolTip = "拖动标题移动 · 拖动边缘调整尺寸";
            foldButton = new Button
            {
                Template = FluidUI.IconTemplate(),
                Width = 28,
                Height = 30,
                FontSize = 17,
                Content = "⌃",
                Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255))
            };
            DockPanel.SetDock(foldButton, Dock.Right);
            foldButton.Click += delegate
            {
                ToggleCollapsed();
            };
            Header.Children.Add(foldButton);
            searchButton = new Button
            {
                Template = FluidUI.IconTemplate(),
                Content = new Border
                {
                    Width = 29,
                    Height = 29,
                    CornerRadius = new CornerRadius(15),
                    Background = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = "⌕",
                        FontSize = 20,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                },
                Width = 32,
                Height = 32,
                ToolTip = "搜索桌面项目"
            };
            DockPanel.SetDock(searchButton, Dock.Right);
            Header.Children.Add(searchButton);
            search = new TextBox
            {
                FontSize = 12,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            searchBox = new Border
            {
                Width = 0,
                Height = 30,
                ClipToBounds = true,
                CornerRadius = new CornerRadius(15),
                Background = new SolidColorBrush(Color.FromArgb(38, 0, 0, 0)),
                Margin = new Thickness(0, 0, 8, 0),
                Child = new Border
                {
                    Padding = new Thickness(12, 0, 10, 0),
                    Child = search
                }
            };
            DockPanel.SetDock(searchBox, Dock.Right);
            Header.Children.Add(searchBox);
            backButton = new Button
            {
                Template = FluidUI.IconTemplate(),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(13),
                    Padding = new Thickness(9, 3, 10, 3),
                    Margin = new Thickness(0, 0, 8, 0),
                    Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Child = Program.Text("← 返回", 11.5)
                },
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                ToolTip = "返回全部分类文件夹（也可按 Esc / Backspace）"
            };
            backButton.Click += delegate { ExitCategory(); };
            backButton.AllowDrop = true;
            backHoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            backHoverTimer.Tick += delegate
            {
                backHoverTimer.Stop();
                if (dragActive && activeCategory != null)
                    ExitCategory();
            };
            backButton.PreviewDragEnter += delegate (object s, DragEventArgs e)
            {
                if (activeCategory != null && AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects) != DragDropEffects.None)
                {
                    e.Effects = AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects);
                    backHoverTimer.Stop();
                    backHoverTimer.Start();
                    UpdateDropBanner("悬停返回全部分类文件夹…", true);
                    e.Handled = true;
                }
            };
            backButton.PreviewDragOver += delegate (object s, DragEventArgs e)
            {
                if (activeCategory != null && AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects) != DragDropEffects.None)
                {
                    e.Effects = AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects);
                    e.Handled = true;
                }
            };
            backButton.PreviewDragLeave += delegate { backHoverTimer.Stop(); };
            backButton.PreviewDrop += delegate (object s, DragEventArgs e)
            {
                backHoverTimer.Stop();
                if (activeCategory != null)
                {
                    ExitCategory();
                    EndDragVisuals(false);
                    e.Handled = true;
                }
            };
            DockPanel.SetDock(backButton, Dock.Left);
            Header.Children.Add(backButton);
            Header.Children.Add(Heading);
            chrome.Children.Add(Header);
            searchButton.Click += delegate { ToggleSearch(); };
            search.TextChanged += delegate
            {
                Filter();
            };
            search.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    search.Text = "";
                    searchOpen = false;
                    searchBox.BeginAnimation(WidthProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    if (filtered.Count > 0)
                    {
                        string target = filtered[0];
                        search.Text = "";
                        searchOpen = false;
                        searchBox.BeginAnimation(WidthProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
                        Program.OpenItem(target);
                    }
                    e.Handled = true;
                }
            };
            items.Margin = new Thickness(14, 0, 14, 0);
            Grid.SetRow(items, 1);
            chrome.Children.Add(items);
            items.Open = OpenEntry;
            items.MenuFor = ItemMenu;
            items.Reorder = Reorder;
            items.CanDropOnTile = delegate (string tilePath, DragEventArgs e)
            {
                if (!AppCategorizer.IsVirtualCategory(tilePath)) return false;
                return AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects) != DragDropEffects.None;
            };
            items.DropOnTile = delegate (string tilePath, DragEventArgs e)
            {
                string cid = AppCategorizer.ParseCategoryId(tilePath);
                var dropped = AppCategorizer.ExtractDroppedPaths(e.Data);
                EndDragVisuals(true);
                HandleDroppedPaths(dropped, cid, tilePath);
            };
            items.DropHoverChanged = delegate (string tilePath)
            {
                hoveredFolderVirtualPath = tilePath;
                if (!dragActive) return;
                if (!string.IsNullOrEmpty(tilePath))
                {
                    string cid = AppCategorizer.ParseCategoryId(tilePath);
                    string name = AppCategorizer.CategoryName(cid);
                    bool isRecent = string.Equals(cid, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
                    UpdateDropBanner(isRecent ? "松开以加入「" + name + "」" : "松开以移入「" + name + "」", isRecent);
                }
                else
                {
                    UpdateDropBannerForWindow();
                }
            };
            normalFrameBorder = Frame.BorderBrush;
            dropBannerText = Program.Text("", 11.5, "#F4FAFF");
            dropBannerText.FontWeight = FontWeights.SemiBold;
            dropBannerText.TextTrimming = TextTrimming.CharacterEllipsis;
            dropBanner = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(14, 0, 14, 10),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(Color.FromArgb(220, 16, 46, 68)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(215, 128, 224, 255)),
                BorderThickness = new Thickness(1.2),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Child = dropBannerText
            };
            Panel.SetZIndex(dropBanner, 85);
            Root.Children.Add(dropBanner);
            dragLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            dragLeaveTimer.Tick += delegate
            {
                dragLeaveTimer.Stop();
                EndDragVisuals(false);
            };
            autoExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
            autoExpandTimer.Tick += delegate
            {
                autoExpandTimer.Stop();
                if (dragActive && State.Collapsed && !WasClosed)
                {
                    autoExpandedForDrag = true;
                    State.Collapsed = false;
                    SetCollapsed();
                    UpdateDropBannerForWindow();
                }
            };
            PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (activeCategory != null && !searchOpen && (e.Key == Key.Escape || e.Key == Key.Back))
                {
                    ExitCategory();
                    e.Handled = true;
                }
            };
            AddResizeGrip(HorizontalAlignment.Right, VerticalAlignment.Stretch, 8, double.NaN, Cursors.SizeWE, true, false);
            AddResizeGrip(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 8, Cursors.SizeNS, false, true);
            AddResizeGrip(HorizontalAlignment.Right, VerticalAlignment.Bottom, 18, 18, Cursors.SizeNWSE, true, true);
            AllowDrop = true;
            DragEventHandler onWindowPreviewDrag = delegate (object s, DragEventArgs e)
            {
                if (AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects) == DragDropEffects.None) return;
                dragLeaveTimer.Stop();
                if (!dragActive)
                {
                    dragActive = true;
                    if (!IsFrameless)
                    {
                        Frame.BorderBrush = new SolidColorBrush(Color.FromArgb(215, 130, 226, 255));
                        Frame.BorderThickness = new Thickness(1.6);
                    }
                    UpdateDropBannerForWindow();
                }
                if (State.Collapsed && !autoExpandTimer.IsEnabled)
                    autoExpandTimer.Start();
            };
            PreviewDragEnter += onWindowPreviewDrag;
            PreviewDragOver += onWindowPreviewDrag;
            PreviewDragLeave += delegate
            {
                if (dragActive)
                {
                    dragLeaveTimer.Stop();
                    dragLeaveTimer.Start();
                }
            };
            DragOver += delegate (object s, DragEventArgs e)
            {
                var eff = AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects);
                if (eff != DragDropEffects.None)
                {
                    items.ClearDropHighlight();
                    e.Effects = eff;
                    UpdateDropBannerForWindow();
                    e.Handled = true;
                }
            };
            Drop += delegate (object s, DragEventArgs e)
            {
                var dropped = AppCategorizer.ExtractDroppedPaths(e.Data);
                EndDragVisuals(true);
                if (dropped.Count > 0)
                {
                    string targetCid = EffectiveDropCategoryId();
                    HandleDroppedPaths(dropped, targetCid, null);
                    e.Handled = true;
                }
            };
            ContextMenu.Items.Insert(1, Item("网格 / 列表模式", delegate
            {
                State.List = !State.List;
                Filter();
                Program.Save();
            }));
            ContextMenu.Items.Insert(2, Item("新建收纳格", delegate { Program.NewBox(PlaceMode.LastRightClick); }));
            ContextMenu.Items.Insert(3, Item("刷新桌面项目", Refresh));
            ContextMenu.Items.Insert(4, Item("恢复隐藏的引用", delegate
            {
                State.Excluded.Clear();
                Refresh();
                Program.Save();
            }));
            ContextMenu.Items.Insert(5, Item("重命名收纳格", Rename));
            systemMenu = new MenuItem { Header = "添加系统图标" };
            systemMenu.SubmenuOpened += delegate { FillSystemMenu(); };
            FillSystemMenu();
            ContextMenu.Items.Insert(6, systemMenu);
            filterMenu = new MenuItem { Header = "桌面自动分类" };
            filterMenu.SubmenuOpened += delegate { FillFilterMenu(); };
            FillFilterMenu();
            ContextMenu.Items.Insert(7, filterMenu);
            edgeItem = new MenuItem { Header = "贴边隐藏", IsCheckable = true, IsChecked = State.EdgeHide, ToolTip = "拖到屏幕边缘后自动缩进，只露出一条细边；鼠标移上去滑出，移开 0.6 秒后收回" };
            edgeItem.Click += delegate { SetEdgeHide(edgeItem.IsChecked); };
            ContextMenu.Items.Insert(8, edgeItem);
            searchItem = new MenuItem { Header = "显示搜索", IsCheckable = true, IsChecked = !Program.S.HideSearch, ToolTip = "收纳格和启动台的搜索框；隐藏后标题栏更窄，收纳格可以缩得更小（设置里也有这个开关）" };
            searchItem.Click += delegate { Program.SetSearchHidden(!searchItem.IsChecked); };
            ContextMenu.Items.Insert(9, searchItem);
            if (State.EdgeHide) Loaded += delegate { SetEdgeHide(true); };
            Tick(3000, CheckRecycleBin);
            var create = new MenuItem { Header = "新建" };
            create.Items.Add(Item("文件夹", delegate { OrganizerFiles.Prompt(this, State, "新建文件夹", true, Refresh); }));
            create.Items.Add(Item("文本文档", delegate { OrganizerFiles.Prompt(this, State, "新建文本文档.txt", false, Refresh); }));
            create.Items.Add(Item("Markdown 文档", delegate { OrganizerFiles.Prompt(this, State, "新建文档.md", false, Refresh); }));
            ContextMenu.Items.Add(create);
            ContextMenu.Items.Add(new Separator());
            ContextMenu.Items.Add(Item("删除收纳格", delegate
            {
                var entry = WidgetManager.List().FirstOrDefault(x => x.Kind == "box" && x.Data == State);
                if (entry != null) WidgetManager.Delete(entry, text => MessageBox.Show(text, "ClearDesk · 删除收纳格", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
            }));
            ContextMenu.Items.Add(Item("打开新建文件所在文件夹", delegate
            {
                string folder = OrganizerFiles.Folder(State); Directory.CreateDirectory(folder);
                Program.OpenItem(folder);
            }));
            ApplyChrome();
            ApplySearch();
            Refresh();
            Watch();
            Closed += delegate
            {
                if (debounce != null)
                    debounce.Stop();
                if (dragLeaveTimer != null)
                    dragLeaveTimer.Stop();
                if (autoExpandTimer != null)
                    autoExpandTimer.Stop();
                if (backHoverTimer != null)
                    backHoverTimer.Stop();
                foreach (var watcher in watchers)
                    watcher.Dispose();
            };
        }

        // ---- 2.3.1: small boxes. The header gets thinner, the title shorter, the tiles smaller, the search box out of the way.
        bool lastCompact; bool chromeApplied;
        internal bool SearchAvailable { get { return !Program.S.HideSearch && Width >= MinSearchW; } }

        /// <summary>Header height, corner, tile size and search availability from the box's size. Cheap: only acts when something changed.</summary>
        internal void ApplyChrome()
        {
            bool c = Compact;
            if (!chromeApplied || c != lastCompact)
            {
                chromeApplied = true; lastCompact = c;
                chrome.RowDefinitions[0].Height = new GridLength(HeaderH);
                chrome.RowDefinitions[2].Height = new GridLength(c ? 8 : 14);
                Header.Margin = c ? new Thickness(10, 0, 6, 0) : new Thickness(22, 0, 16, 0);
                Heading.FontSize = c ? 12 : 13;
                UpdateHeadingText();
                items.Margin = c ? new Thickness(6, 0, 6, 0) : new Thickness(14, 0, 14, 0);
                foldButton.Width = c ? 24 : 28; foldButton.Height = c ? 26 : 30;
                Frame.CornerRadius = new CornerRadius(c ? 14 : 22);
                items.SetMetrics(c ? 68 : 96, c ? 76 : 96, c ? 34 : 44);
            }
            ApplySearch();
        }

        /// <summary>Search button / box follow the setting and the width: hidden settings or too narrow = no search, and nothing is filtered.</summary>
        internal void ApplySearch()
        {
            if (searchButton == null) return;
            bool show = SearchAvailable;
            searchButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (searchItem != null) searchItem.IsChecked = !Program.S.HideSearch;
            if (!show && (searchOpen || searchBox.Width > 0 || (search.Text ?? "").Length > 0))
            {
                searchOpen = false; searchBox.BeginAnimation(WidthProperty, null); searchBox.Width = 0;
                if ((search.Text ?? "").Length > 0) search.Text = "";
            }
        }

        void ToggleSearch()
        {
            if (!SearchAvailable) return;
            searchOpen = !searchOpen;
            searchBox.BeginAnimation(WidthProperty, new DoubleAnimation(searchOpen ? Math.Min(190, Width - 180) : 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            if (searchOpen)
                search.Focus();
            else
                search.Text = "";
        }
        internal bool TestSearchVisible { get { return searchButton != null && searchButton.Visibility == Visibility.Visible; } }
        internal MenuItem TestSearchItem { get { return searchItem; } }
        internal double TestHeaderHeight { get { return chrome.RowDefinitions[0].Height.Value; } }

        protected override bool HeaderDoubleClickCollapses
        {
            get
            {
                return false;
            }
        }

        void ToggleCollapsed()
        {
            State.Collapsed = !State.Collapsed;
            SetCollapsed();
            Program.Save();
        }

        protected override void SetCollapsed()
        {
            if (items == null)
                return;
            if (foldButton != null)
            {
                foldButton.Content = State.Collapsed ? "⌄" : "⌃";
                foldButton.ToolTip = State.Collapsed ? "展开收纳，显示图标" : "收起收纳";
                System.Windows.Automation.AutomationProperties.SetName(foldButton, State.Collapsed ? "展开收纳" : "收起收纳");
            }

            double from = foldRunning ? Frame.ActualHeight : (ActualHeight > 0 ? ActualHeight : Height);
            double target = State.Collapsed ? HeaderH : Math.Max(MinH, State.Height);
            BeginAnimation(HeightProperty, null);
            EndFold(false);
            if (!IsLoaded || !AnimateFold || Math.Abs(from - target) < 1)
            {
                Height = target;
                items.Visibility = State.Collapsed ? Visibility.Collapsed : Visibility.Visible;
                return;
            }
            // 2.3.1: no window resize and no layout of the tiles per frame. The window is made big enough for the whole animation ONCE; the tiles keep one fixed size
            // (so they are not laid out again) and the frame's height is what moves (cheap: a handful of elements). The real height is set when it ends.
            double big = Math.Max(from, target);
            items.Visibility = Visibility.Visible;
            items.VerticalAlignment = VerticalAlignment.Top;
            items.Height = Math.Max(1, big - HeaderH - chrome.RowDefinitions[2].Height.Value);
            Frame.VerticalAlignment = VerticalAlignment.Top; Frame.ClipToBounds = true; Frame.Height = from;
            foldRunning = true;
            Height = big;
            var anim = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(210)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            anim.Completed += delegate { if (foldRunning) EndFold(true); };
            Frame.BeginAnimation(HeightProperty, anim);
        }

        bool foldRunning; internal static bool AnimateFold = true;
        /// <summary>Ends the fold animation (also when a new one starts): back to the normal layout at the final height.</summary>
        void EndFold(bool final)
        {
            if (!foldRunning) return;
            foldRunning = false;
            Frame.BeginAnimation(HeightProperty, null);
            Frame.ClearValue(HeightProperty); Frame.ClearValue(VerticalAlignmentProperty); Frame.ClipToBounds = false;
            items.ClearValue(HeightProperty); items.ClearValue(VerticalAlignmentProperty);
            double target = State.Collapsed ? HeaderH : Math.Max(MinH, State.Height);
            Height = target;
            items.Visibility = State.Collapsed ? Visibility.Collapsed : Visibility.Visible;
        }
        internal bool TestFoldRunning { get { return foldRunning; } }

        void AddResizeGrip(HorizontalAlignment ha, VerticalAlignment va, double w, double h, Cursor cursor, bool horizontal, bool vertical)
        {
            var grip = new Thumb
            {
                HorizontalAlignment = ha,
                VerticalAlignment = va,
                Width = w,
                Height = h,
                Cursor = cursor,
                Opacity = .06,
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'><Border Background='White'/></ControlTemplate>")
            };
            Point start = new Point(); double startW = 0, startH = 0;
            grip.DragStarted += delegate
            {
                BeginAnimation(HeightProperty, null);
                start = CursorInfo.Dip(this); startW = Width; startH = Height;
            };
            grip.DragDelta += delegate (object sender, DragDeltaEventArgs e)
            {
                if (State.Locked || State.Collapsed)
                    return;
                var work = SystemParameters.WorkArea;
                var now = CursorInfo.Dip(this);
                double w = horizontal ? startW + now.X - start.X : Width, h = vertical ? startH + now.Y - start.Y : Height;
                if (Program.S.Magnet && (Keyboard.Modifiers & ModifierKeys.Alt) == 0)
                {
                    var r = MagnetSnap.SnapResize(new Rect(Left, Top, Math.Max(1, w), Math.Max(1, h)), Program.SnapTargets(this), CursorInfo.Areas(this), MagnetSnap.Threshold, horizontal, vertical);
                    if (r.SnappedX) w = r.X - Left;
                    if (r.SnappedY) h = r.Y - Top;
                    GuideOverlay.Show(r.Guides);
                }
                else GuideOverlay.Hide();
                if (horizontal)
                    Width = Math.Max(MinW, Math.Min(Math.Max(MinW, work.Right - Left), w));
                if (vertical)
                    Height = Math.Max(MinH, Math.Min(Math.Max(MinH, work.Bottom - Top), h));
                State.Width = Width;
                State.Height = Height;
                ApplyChrome();
            };
            grip.DragCompleted += delegate
            {
                GuideOverlay.Hide();
                Program.Save();
            };
            Root.Children.Add(grip);
        }

        MenuItem systemMenu, filterMenu; bool? binFull;

        void FillFilterMenu()
        {
            if (filterMenu == null) return;
            filterMenu.Items.Clear();
            string cur = State.Desktop ? DesktopClassifier.NormalizeFilter(State.DesktopFilter) : "off";
            var byCat = Item("按软件类型自动分文件夹（开发 / 游戏 / 办公…）", delegate
            {
                State.GroupByCategory = !State.GroupByCategory;
                activeCategory = null;
                Program.Save();
                Filter();
                FillFilterMenu();
            }, State.GroupByCategory);
            filterMenu.Items.Add(byCat);
            bool capRecent = Program.S != null && Program.S.CaptureRecentItems;
            filterMenu.Items.Add(Item("显示「新增与下载」实时抓取分类", delegate
            {
                RecentCaptureService.SetCaptureEnabled(!capRecent);
                FillFilterMenu();
            }, capRecent));
            bool capDl = Program.S != null && Program.S.CaptureDownloadsFolder;
            filterMenu.Items.Add(Item("同时抓取系统「下载」文件夹", delegate
            {
                RecentCaptureService.SetDownloadsEnabled(!capDl);
                FillFilterMenu();
            }, capDl));
            filterMenu.Items.Add(Item("立即重新扫描并分类", delegate
            {
                activeCategory = null;
                AppCategorizer.ClearCacheAndReclassify();
                Refresh();
            }));
            filterMenu.Items.Add(new Separator());
            filterMenu.Items.Add(Item("仅软件（程序与快捷方式）", delegate { SetDesktopFilter(true, "apps"); }, cur == "apps"));
            filterMenu.Items.Add(Item("仅文件与文件夹（新建 / 下载）", delegate { SetDesktopFilter(true, "files"); }, cur == "files"));
            filterMenu.Items.Add(Item("全部桌面项目", delegate { SetDesktopFilter(true, "all"); }, cur == "all"));
            filterMenu.Items.Add(Item("关闭桌面同步（仅手动拖入）", delegate { SetDesktopFilter(false, ""); }, cur == "off"));
            filterMenu.Items.Add(new Separator());
            if (cur == "all")
                filterMenu.Items.Add(Item("一键拆分为「桌面软件」和「桌面文件」", delegate { Program.SplitDesktopBoxes(State); }));
            filterMenu.Items.Add(Item("一键按软件类型拆分为多个桌面收纳格", delegate { Program.SplitAppCategoryBoxes(State); }));
        }

        void SetDesktopFilter(bool desktop, string filter)
        {
            State.Desktop = desktop;
            State.DesktopFilter = desktop ? filter : "";
            if (desktop && (filter == "apps" || filter == "files"))
                State.Items.RemoveAll(p => !DesktopClassifier.Matches(p, filter));
            Program.Save();
            ApplyDesktopFilter();
        }

        internal void ApplyDesktopFilter()
        {
            StopWatch();
            Watch();
            Refresh();
            FillFilterMenu();
        }

        void FillSystemMenu()
        {
            systemMenu.Items.Clear();
            foreach (var item in SystemItems.All)
            {
                var entry = item;
                systemMenu.Items.Add(Item(entry.Name, delegate { SetSystemItem(entry.Path, !HasItem(entry.Path)); }, HasItem(entry.Path)));
            }
        }

        internal bool HasItem(string path) { return all != null && all.Contains(path, StringComparer.OrdinalIgnoreCase); }

        /// <summary>Adds (or removes) one of the system icons: 此电脑, 回收站, 控制面板, 用户文件夹, 网络.</summary>
        internal void SetSystemItem(string path, bool present)
        {
            if (!SystemItems.IsSystem(path)) return;
            if (present)
            {
                State.Excluded.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
                if (!State.Items.Contains(path, StringComparer.OrdinalIgnoreCase)) State.Items.Add(path);
            }
            else
            {
                State.Items.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
                if (State.Desktop && !State.Excluded.Contains(path, StringComparer.OrdinalIgnoreCase)) State.Excluded.Add(path);
            }
            Program.Save(); Refresh(); FillSystemMenu();
        }

        internal MenuItem TestSystemMenu { get { return systemMenu; } }
        internal ContextMenu TestItemMenu(string path) { return ItemMenu(path); }

        void CheckRecycleBin()
        {
            if (!HasItem(SystemItems.RecycleBin.Path)) { binFull = null; return; }
            bool full = SystemItems.RecycleBinFull();
            if (binFull.HasValue && binFull.Value != full) items.RefreshIcon(SystemItems.RecycleBin.Path);
            binFull = full;
        }

        internal void TestCheckRecycleBin() { CheckRecycleBin(); }

        bool IsRecentOnlyBox()
        {
            return string.Equals(State.CategoryFilter, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
        }

        bool ShouldShowRecentFolder()
        {
            return State.Desktop && State.GroupByCategory && string.IsNullOrEmpty(State.CategoryFilter) && RecentCaptureService.IsEnabled();
        }

        internal void RefreshLive()
        {
            if (WasClosed) return;
            if (!State.Desktop && !IsRecentOnlyBox()) return;
            if (debounce != null) debounce.Stop();
            Refresh();
        }

        void Refresh()
        {
            if (IsRecentOnlyBox())
            {
                all = RecentCaptureService.CollectRecentItems(State.Excluded);
                Filter();
                return;
            }
            string filter = DesktopClassifier.NormalizeFilter(State.DesktopFilter);
            IEnumerable<string> saved = Program.Preview
                ? State.Items
                : State.Items.Where(p => SystemItems.IsSystem(p) || p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || p.StartsWith("http", StringComparison.OrdinalIgnoreCase) || File.Exists(p) || Directory.Exists(p));
            if (State.Desktop && filter != "all")
                saved = saved.Where(p => DesktopClassifier.Matches(p, filter)
                    || (filter == "apps" && AppCategorizer.HasManualAppCategory(p)));
            IEnumerable<string> desktopItems = State.Desktop
                ? Program.DesktopItems().Concat(SystemItems.OnDesktop()).Where(p => DesktopClassifier.Matches(p, filter))
                : Enumerable.Empty<string>();
            all = saved.Concat(desktopItems).Distinct(StringComparer.OrdinalIgnoreCase).Where(p => !State.Excluded.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
            if (State.Desktop && filter == "apps")
                all = AppCategorizer.DeduplicateShortcuts(all);
            if (!string.IsNullOrWhiteSpace(State.CategoryFilter))
                all = all.Where(p => string.Equals(AppCategorizer.Classify(p), State.CategoryFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            Filter();
        }

        void OpenEntry(string path)
        {
            if (AppCategorizer.IsVirtualCategory(path))
            {
                activeCategory = AppCategorizer.ParseCategoryId(path);
                items.ResetScroll();
                Filter();
                return;
            }
            Program.OpenItem(path);
        }

        void ExitCategory()
        {
            if (activeCategory == null) return;
            activeCategory = null;
            activeCategoryTitle = null;
            items.ResetScroll();
            Filter();
        }

        void UpdateHeadingText()
        {
            bool c = Compact;
            if (activeCategory != null && !string.IsNullOrEmpty(activeCategoryTitle) && (search == null || string.IsNullOrEmpty(search.Text)))
            {
                Heading.Text = activeCategoryTitle;
                if (backButton != null) backButton.Visibility = Visibility.Visible;
            }
            else
            {
                Heading.Text = (c ? "" : "▦   ") + State.Title;
                if (backButton != null) backButton.Visibility = Visibility.Collapsed;
            }
        }

        internal void RefreshCategories()
        {
            Refresh();
        }

        string EffectiveDropCategoryId()
        {
            if (!string.IsNullOrWhiteSpace(activeCategory)) return activeCategory;
            if (!string.IsNullOrWhiteSpace(State.CategoryFilter)) return State.CategoryFilter;
            return null;
        }

        void UpdateDropBanner(string text, bool emerald = false)
        {
            if (dropBanner == null || dropBannerText == null) return;
            dropBannerText.Text = text ?? "";
            dropBanner.Background = emerald
                ? new SolidColorBrush(Color.FromArgb(226, 14, 68, 58))
                : new SolidColorBrush(Color.FromArgb(224, 16, 46, 68));
            dropBanner.BorderBrush = emerald
                ? new SolidColorBrush(Color.FromArgb(220, 108, 255, 210))
                : new SolidColorBrush(Color.FromArgb(220, 134, 224, 255));
            dropBanner.Visibility = string.IsNullOrEmpty(text) || State.Collapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        void UpdateDropBannerForWindow()
        {
            if (!dragActive) return;
            if (!string.IsNullOrEmpty(hoveredFolderVirtualPath)) return;
            if (State.Collapsed)
            {
                UpdateDropBanner(null);
                return;
            }
            string cid = EffectiveDropCategoryId();
            if (!string.IsNullOrWhiteSpace(cid))
            {
                bool isRecent = string.Equals(cid, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
                string name = AppCategorizer.CategoryName(cid);
                UpdateDropBanner(isRecent ? "松开以加入「" + name + "」" : "松开以移入「" + name + "」", isRecent);
                return;
            }
            if (State.GroupByCategory)
                UpdateDropBanner("松开自动分类 · 拖到文件夹上可指定分类");
            else
                UpdateDropBanner("松开以添加到「" + State.Title + "」");
        }

        void EndDragVisuals(bool dropped)
        {
            dragActive = false;
            hoveredFolderVirtualPath = null;
            if (dragLeaveTimer != null) dragLeaveTimer.Stop();
            if (autoExpandTimer != null) autoExpandTimer.Stop();
            if (backHoverTimer != null) backHoverTimer.Stop();
            items.ClearDropHighlight();
            if (dropBanner != null) dropBanner.Visibility = Visibility.Collapsed;
            if (Frame != null && !IsFrameless)
            {
                Frame.BorderBrush = normalFrameBorder;
                Frame.BorderThickness = new Thickness(Surface != null || State.MaterialSelected ? 1 : 0);
            }
            if (edge != null) edge.EndDrop();
            if (autoExpandedForDrag)
            {
                autoExpandedForDrag = false;
                if (!dropped && !WasClosed)
                {
                    State.Collapsed = true;
                    SetCollapsed();
                }
                else if (dropped)
                {
                    Program.Save();
                }
            }
        }

        void HandleDroppedPaths(IList<string> dropped, string targetCategoryId, string pulseVirtualPath)
        {
            if (dropped == null || dropped.Count == 0) return;
            string categoryLabel;
            int count = AppCategorizer.ApplyDropToBox(State, dropped, targetCategoryId, out categoryLabel);
            if (count <= 0) return;

            AppCategorizer.RefreshAllViews();

            if (!string.IsNullOrEmpty(pulseVirtualPath))
            {
                items.PulseTile(pulseVirtualPath);
            }
            else if (State.GroupByCategory && activeCategory == null && !string.IsNullOrWhiteSpace(targetCategoryId))
            {
                items.PulseTile(AppCategorizer.VirtualPathFor(targetCategoryId, State.Id ?? "box"));
            }
            else if (State.GroupByCategory && activeCategory == null && dropped.Count == 1)
            {
                string autoCid = AppCategorizer.Classify(dropped[0]);
                items.PulseTile(AppCategorizer.VirtualPathFor(autoCid, State.Id ?? "box"));
            }

            string suffix = count > 1 ? "（" + count + " 项）" : "";
            if (string.Equals(targetCategoryId, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase))
                Toast("\uE8B7", "已加入「" + categoryLabel + "」" + suffix);
            else if (!string.IsNullOrWhiteSpace(targetCategoryId))
                Toast("\uE8B7", "已移入「" + categoryLabel + "」" + suffix);
            else if (State.GroupByCategory && !string.IsNullOrEmpty(categoryLabel))
                Toast("\uE8B7", "已归入「" + categoryLabel + "」" + suffix);
            else if (State.GroupByCategory)
                Toast("\uE8B7", "已添加并自动分类" + suffix);
            else
                Toast("\uE710", "已添加到「" + State.Title + "」" + suffix);
        }

        void Filter()
        {
            string q = (search.Text ?? "").Trim();
            if (q.Length > 0)
            {
                IEnumerable<string> pool = all;
                if (ShouldShowRecentFolder())
                    pool = pool.Concat(RecentCaptureService.CollectRecentItems(State.Excluded)).Distinct(StringComparer.OrdinalIgnoreCase);
                filtered = pool.Where(p => Program.DisplayName(p).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                UpdateHeadingText();
                items.SetItems(filtered, State.List);
                return;
            }

            if (State.GroupByCategory)
            {
                var groups = ShouldShowRecentFolder()
                    ? AppCategorizer.BuildGroupsWithRecent(all, State.Id ?? "box", RecentCaptureService.CollectRecentItems(State.Excluded), true)
                    : AppCategorizer.BuildGroups(all, State.Id ?? "box");
                if (activeCategory != null)
                {
                    var match = groups.FirstOrDefault(g => string.Equals(g.Id, activeCategory, StringComparison.OrdinalIgnoreCase));
                    bool allowEmpty = match != null && string.Equals(match.Id, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
                    if (match != null && (match.Items.Count > 0 || allowEmpty))
                    {
                        activeCategoryTitle = match.Name + " (" + match.Items.Count + ")";
                        filtered = match.Items.ToList();
                        UpdateHeadingText();
                        items.SetItems(filtered, State.List);
                        return;
                    }
                    activeCategory = null;
                    activeCategoryTitle = null;
                }
                filtered = groups.Select(g => g.VirtualPath).ToList();
                UpdateHeadingText();
                items.SetItems(filtered, State.List);
                return;
            }

            activeCategory = null;
            activeCategoryTitle = null;
            UpdateHeadingText();
            filtered = all.ToList();
            items.SetItems(filtered, State.List);
        }

        void Reorder(string from, string to)
        {
            if (from == to || AppCategorizer.IsVirtualCategory(from) || AppCategorizer.IsVirtualCategory(to))
                return;
            // Cross-box drop onto an existing tile inside this box / open category folder
            if (!all.Contains(from, StringComparer.OrdinalIgnoreCase))
            {
                HandleDroppedPaths(new[] { from }, EffectiveDropCategoryId(), null);
                return;
            }
            var order = all.ToList();
            order.Remove(from);
            int index = order.IndexOf(to);
            if (index < 0)
                return;
            order.Insert(index, from);
            State.Items = order;
            Program.Save();
            Refresh();
        }

        MenuItem edgeItem; EdgeHider edge;
        internal EdgeHider TestEdge { get { return edge; } }
        internal MenuItem TestEdgeItem { get { return edgeItem; } }
        /// <summary>2.3.0: 贴边隐藏 on / off for this organizer.</summary>
        internal void SetEdgeHide(bool on)
        {
            State.EdgeHide = on; if (edgeItem != null) edgeItem.IsChecked = on;
            Program.Save();
            if (on) { if (edge == null) edge = new EdgeHider(this); edge.Start(); }
            else if (edge != null) edge.Stop();
        }

        ContextMenu ItemMenu(string path)
        {
            var menu = new ContextMenu();
            if (AppCategorizer.IsVirtualCategory(path))
            {
                string cid = AppCategorizer.ParseCategoryId(path);
                if (string.Equals(cid, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase))
                {
                    RecentCaptureService.PopulateRecentFolderMenu(
                        menu,
                        delegate { OpenEntry(path); },
                        delegate { Program.CreateCategoryBox(State, cid); },
                        delegate
                        {
                            State.GroupByCategory = false;
                            activeCategory = null;
                            Program.Save();
                            Filter();
                            FillFilterMenu();
                        });
                    return menu;
                }
                menu.Items.Add(Item("打开分类文件夹", delegate { OpenEntry(path); }));
                menu.Items.Add(Item("拆出为独立桌面收纳格", delegate { Program.CreateCategoryBox(State, cid); }));
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("切换为平铺显示全部项目", delegate
                {
                    State.GroupByCategory = false;
                    activeCategory = null;
                    Program.Save();
                    Filter();
                    FillFilterMenu();
                }));
                return menu;
            }

            bool inRecent = IsRecentOnlyBox() || string.Equals(activeCategory, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(Item("打开", delegate
            {
                Program.OpenItem(path);
            }));
            if (!SystemItems.IsSystem(path) && (File.Exists(path) || Directory.Exists(path)))
                menu.Items.Add(Item("打开所在文件夹", delegate { Program.RevealInExplorer(path); }));
            if (AdminRun.Supported(path)) { var admin = Item("以管理员身份运行", delegate { AdminRun.Run(path); }); admin.Tag = "admin"; menu.Items.Add(admin); }
            if (SystemItems.IsRecycleBin(path))
            {
                var empty = Item("清空回收站", delegate { if (SystemItems.Empty(new System.Windows.Interop.WindowInteropHelper(this).Handle)) { binFull = null; CheckRecycleBin(); } });
                empty.IsEnabled = SystemItems.RecycleBinFull();
                menu.Opened += delegate { empty.IsEnabled = SystemItems.RecycleBinFull(); };
                menu.Items.Add(empty);
            }
            if (DesktopClassifier.IsApp(path) || AppCategorizer.HasManualAppCategory(path) || State.GroupByCategory)
                menu.Items.Add(AppCategorizer.BuildMoveCategoryMenu(this, path, inRecent ? (Action)(delegate { RecentCaptureService.DismissItem(path, false); }) : null));
            if (!SystemItems.IsSystem(path)) menu.Items.Add(Item("固定到 Dock", delegate
            {
                if (!Program.S.Pins.Contains(path))
                {
                    Program.S.Pins.Add(path);
                    Program.Save();
                    Program.RefreshDock();
                }
            }));
            if (!SystemItems.IsSystem(path) && !LaunchpadStore.IsPinned(path)) menu.Items.Add(Item("固定到启动台", delegate { LaunchpadStore.Pin(new[] { path }); }));
            if (inRecent)
            {
                menu.Items.Add(Item("移出「新增与下载」（不删原文件）", delegate { RecentCaptureService.DismissItem(path); }));
            }
            else
            {
                menu.Items.Add(Item("从这个格子移除引用", delegate
                {
                    State.Items.Remove(path);
                    if (State.Desktop && !State.Excluded.Contains(path))
                        State.Excluded.Add(path);
                    Program.Save();
                    Refresh();
                }));
            }
            return menu;
        }

        internal void SetTitle(string title)
        {
            State.Title = title;
            UpdateHeadingText();
            Title = "ClearDesk · " + title;
        }

        internal string TestHeading { get { return Heading.Text; } }

        void Rename()
        {
            var dialog = new Window
            {
                Title = "收纳格名称",
                Width = 340,
                Height = 155,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = new SolidColorBrush(Color.FromRgb(25, 32, 43)),
                ResizeMode = ResizeMode.NoResize
            };
            var panel = new StackPanel
            {
                Margin = new Thickness(20)
            };
            var name = new TextBox
            {
                Text = State.Title
            };
            panel.Children.Add(name);
            panel.Children.Add(Program.Button("保存", delegate
            {
                if (!string.IsNullOrWhiteSpace(name.Text))
                {
                    SetTitle(name.Text.Trim());
                    Program.Save();
                }

                dialog.Close();
            }));
            dialog.Content = panel;
            dialog.ShowDialog();
        }

        void StopWatch()
        {
            if (debounce != null) debounce.Stop();
            foreach (var watcher in watchers)
                try { watcher.Dispose(); } catch { }
            watchers.Clear();
        }

        void Watch()
        {
            if (!State.Desktop)
                return;
            if (watchers.Count > 0)
                return;
            debounce = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            debounce.Tick += delegate
            {
                debounce.Stop();
                Refresh();
            };
            foreach (var path in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            }

            )
                try
                {
                    var watcher = new FileSystemWatcher(path)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    };
                    FileSystemEventHandler update = delegate
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (!WasClosed)
                            {
                                debounce.Stop();
                                debounce.Start();
                            }
                        }));
                    };
                    watcher.Created += update;
                    watcher.Deleted += update;
                    watcher.Renamed += delegate
                    {
                        update(null, null);
                    };
                    watcher.EnableRaisingEvents = true;
                    watchers.Add(watcher);
                }
                catch (Exception e)
                {
                    Program.Log(e);
                }
        }

        internal void RefreshReferences()
        {
            SetCollapsed(); Refresh();
        }

        internal FluidGrid TestGrid
        {
            get
            {
                return items;
            }
        }

        internal void TestToggleCollapsed()
        {
            ToggleCollapsed();
        }

        internal void TestResize(double w, double h)
        {
            BeginAnimation(HeightProperty, null);
            Width = w;
            Height = h;
            State.Width = w;
            State.Height = h;
        }
    }

    internal static class PointConversion
    {
        public static Point ToPoint(this System.Drawing.Point p)
        {
            return new Point(p.X, p.Y);
        }
    }
}
