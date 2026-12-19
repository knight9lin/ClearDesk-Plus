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
using Microsoft.Win32;

namespace ClearDesk
{
    internal static class FluidUI
    {
        static ControlTemplate iconTemplate;
        public static ControlTemplate IconTemplate()
        {
            if (iconTemplate == null)
                iconTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></ControlTemplate>");
            return iconTemplate;
        }

        public static void Animate(UIElement element, double opacity, double scale, int duration)
        {
            element.RenderTransformOrigin = new Point(.5, .85);
            var t = element.RenderTransform as ScaleTransform;
            if (t == null)
            {
                t = new ScaleTransform(1, 1);
                element.RenderTransform = t;
            }

            var ease = new CubicEase
            {
                EasingMode = EasingMode.EaseOut
            };
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(duration)) { EasingFunction = ease });
            t.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, TimeSpan.FromMilliseconds(duration)) { EasingFunction = ease });
            t.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, TimeSpan.FromMilliseconds(duration)) { EasingFunction = ease });
        }
    }

    public class LaunchpadWindow : GlassWindow
    {
        FluidGrid icons = new FluidGrid
        {
            CellMinimum = 112,
            RowHeight = 112,
            IconSize = 56
        };
        TextBox search;
        Border searchBorder;
        StackPanel categoryBar;
        ScrollViewer categoryScroll;
        string activeViewMode; // "folders", "all", or "cat:<id>"
        MenuItem searchMenuItem;
        List<string> paths = new List<string>();
        List<string> shownPaths = new List<string>();
        bool dismissing;
        OutsideClickWatcher outside;
        DispatcherTimer deactivateTimer;
        DockBackdrop liveBackdrop;
        internal static DateTime AnimationUntil;
        internal static readonly List<string> Prof = new List<string>();
        System.Diagnostics.Stopwatch born = System.Diagnostics.Stopwatch.StartNew();
        static readonly string Variant = "C";
        public LaunchpadWindow() : base(CreateState(), "启动台")
        {
            AnimationUntil = DateTime.UtcNow.AddMilliseconds(350);
            // Launchpad overlays other windows: “磨砂” must blur what is behind it live
            // (same compositor host-backdrop as the Dock), not the wallpaper image.
            if (Surface != null) Root.Children.Remove(Surface);
            Surface = new GlassPane(State.Material, false);
            Root.Children.Insert(0, Surface);
            Frame.BorderThickness = new Thickness(1);
            // Prepare the blur host before the window is first shown, fully transparent; it fades in
            // together with the content in AnimatePopup instead of popping in after Loaded.
            SourceInitialized += delegate { UpdateBackdrop(true); };
            LocationChanged += delegate { SyncBackdrop(); };
            SizeChanged += delegate { SyncBackdrop(); };
            IsVisibleChanged += delegate { SyncBackdrop(); };
            if (Variant == "B" || Variant == "C" || Variant == "D") Opacity = 0; else Root.Opacity = 0;
            Root.RenderTransform = new TranslateTransform(0, 10);
            Topmost = true;
            ShowActivated = true;
            Header.Visibility = Visibility.Collapsed;
            Layout.Margin = new Thickness(28, 22, 28, 20);
            Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Body.RowDefinitions.Add(new RowDefinition());
            Body.Height = Height - 44;
            var bar = new Grid
            {
                Margin = new Thickness(30, 0, 30, 12)
            };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchBorder = new Border
            {
                CornerRadius = new CornerRadius(20),
                BorderBrush = new SolidColorBrush(Color.FromArgb(130, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Padding = new Thickness(14, 8, 14, 8)
            };
            var sg = new Grid();
            var hint = Program.Text("⌕  搜索桌面项目", 14, "#CEDAE6");
            hint.IsHitTestVisible = false;
            search = new TextBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                FontSize = 14,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            sg.Children.Add(hint);
            sg.Children.Add(search);
            searchBorder.Child = sg;
            bar.Children.Add(searchBorder);
            search.TextChanged += delegate
            {
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                Refresh();
            };
            search.PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    if (shownPaths.Count > 0 && icons.Open != null)
                        icons.Open(shownPaths[0]);
                    e.Handled = true;
                }
            };
            var add = Program.Button("＋", AddFiles);
            add.Template = FluidUI.IconTemplate();
            add.FontSize = 28;
            add.Width = 44;
            add.Height = 38;
            Grid.SetColumn(add, 1);
            bar.Children.Add(add);
            Body.Children.Add(bar);

            categoryBar = new StackPanel { Orientation = Orientation.Horizontal };
            categoryScroll = new ScrollViewer
            {
                Content = categoryBar,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(30, 0, 30, 14),
                Focusable = false
            };
            categoryScroll.PreviewMouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                categoryScroll.ScrollToHorizontalOffset(categoryScroll.HorizontalOffset - e.Delta * 0.5);
                e.Handled = true;
            };
            Grid.SetRow(categoryScroll, 1);
            Body.Children.Add(categoryScroll);

            activeViewMode = (!Program.Preview && Program.S != null && Program.S.LaunchpadGroupByCategory) ? "folders" : "all";

            Grid.SetRow(icons, 2);
            Body.Children.Add(icons);
            icons.Open = delegate (string path)
            {
                if (AppCategorizer.IsVirtualCategory(path))
                {
                    activeViewMode = "cat:" + AppCategorizer.ParseCategoryId(path);
                    icons.ResetScroll();
                    Refresh(true);
                    return;
                }
                dismissing = true;
                Program.OpenItem(path);
                Close();
            };
            icons.MenuFor = BuildItemMenu;
            icons.EnableTileDrag = true;
            icons.CanDropOnTile = delegate (string tilePath, DragEventArgs e)
            {
                if (!AppCategorizer.IsVirtualCategory(tilePath)) return false;
                return AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects) != DragDropEffects.None;
            };
            icons.DropOnTile = delegate (string tilePath, DragEventArgs e)
            {
                HandleLaunchpadDrop(AppCategorizer.ExtractDroppedPaths(e.Data), AppCategorizer.ParseCategoryId(tilePath), tilePath);
            };
            Prof.Add("ctor-before-items " + born.Elapsed.TotalMilliseconds.ToString("0.0"));
            paths = AppCategorizer.DeduplicateShortcuts(LaunchpadStore.Paths());
            restPending = activeViewMode == "all" && paths.Count > FirstBatch;
            Prof.Add("paths " + born.Elapsed.TotalMilliseconds.ToString("0.0") + " n=" + paths.Count);
            ApplySearch();
            Refresh();
            Prof.Add("refresh " + born.Elapsed.TotalMilliseconds.ToString("0.0"));
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    if (activeViewMode != null && activeViewMode.StartsWith("cat:", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(search.Text))
                    {
                        activeViewMode = (Program.S != null && Program.S.LaunchpadGroupByCategory) ? "folders" : "all";
                        icons.ResetScroll();
                        Refresh(true);
                        e.Handled = true;
                        return;
                    }
                    Dismiss();
                }
                else if (e.Key == Key.Back && (search == null || string.IsNullOrEmpty(search.Text))
                    && activeViewMode != null && activeViewMode.StartsWith("cat:", StringComparison.OrdinalIgnoreCase))
                {
                    activeViewMode = "folders";
                    icons.ResetScroll();
                    Refresh(true);
                    e.Handled = true;
                }
            };
            deactivateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            deactivateTimer.Tick += delegate
            {
                deactivateTimer.Stop();
                if (!dismissing && !IsActive && !OwnsPopup(Native.GetForegroundWindow()))
                    Dismiss();
            };
            Deactivated += delegate
            {
                if (!Program.Rendering)
                    deactivateTimer.Start();
            };
            AllowDrop = true;
            DragOver += delegate (object sender, DragEventArgs e)
            {
                var eff = AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects);
                if (eff != DragDropEffects.None)
                {
                    icons.ClearDropHighlight();
                    e.Effects = eff;
                    e.Handled = true;
                }
            };
            DragLeave += delegate { icons.ClearDropHighlight(); };
            Drop += delegate (object sender, DragEventArgs e)
            {
                icons.ClearDropHighlight();
                var dropped = AppCategorizer.ExtractDroppedPaths(e.Data);
                if (dropped.Count > 0)
                {
                    string targetCid = (activeViewMode != null && activeViewMode.StartsWith("cat:", StringComparison.OrdinalIgnoreCase))
                        ? activeViewMode.Substring(4)
                        : null;
                    HandleLaunchpadDrop(dropped, targetCid, null);
                    e.Handled = true;
                }
            };
            Loaded += async delegate
            {
                search.Focus();
                Activate();
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    if (!WasClosed && !dismissing)
                    {
                        Prof.Add("loaded-bg " + born.Elapsed.TotalMilliseconds.ToString("0.0"));
                        UpdateLayout();
                        icons.SettleLayout();
                        Prof.Add("settled " + born.Elapsed.TotalMilliseconds.ToString("0.0"));
                        AnimatePopup(true);
                    }
                }));
                if (!Program.Rendering)
                    try
                    {
                        var watcher = await System.Threading.Tasks.Task.Run(() => new OutsideClickWatcher(CheckOutside));
                        if (WasClosed)
                            await System.Threading.Tasks.Task.Run(() => watcher.Dispose());
                        else
                            outside = watcher;
                    }
                    catch (Exception e)
                    {
                        Program.Log(e);
                    }
            };
            Closed += delegate
            {
                if (liveBackdrop != null) { liveBackdrop.Dispose(); liveBackdrop = null; }
                deactivateTimer.Stop();
                if (outside != null)
                {
                    var watcher = outside;
                    outside = null;
                    System.Threading.Tasks.Task.Run(() => watcher.Dispose());
                }
            };
        }

        /// <summary>2.3.1: the search box follows 隐藏搜索 (a hidden box never filters).</summary>
        internal void ApplySearch()
        {
            if (searchBorder == null) return;
            bool hide = Program.S.HideSearch;
            searchBorder.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
            if (searchMenuItem != null) searchMenuItem.IsChecked = !hide;
            if (hide && search != null && (search.Text ?? "").Length > 0) search.Text = "";
        }
        internal bool TestSearchVisible { get { return searchBorder != null && searchBorder.Visibility == Visibility.Visible; } }
        internal MenuItem TestSearchItem { get { return searchMenuItem; } }

        internal void ReloadItems() { paths = AppCategorizer.DeduplicateShortcuts(LaunchpadStore.Paths()); Refresh(true); }
        internal FluidGrid TestGrid { get { return icons; } }
        internal IList<string> TestPaths { get { return paths; } }

        internal ContextMenu BuildItemMenu(string path)
        {
            var menu = new ContextMenu();
            if (AppCategorizer.IsVirtualCategory(path))
            {
                string cid = AppCategorizer.ParseCategoryId(path);
                if (string.Equals(cid, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase))
                {
                    RecentCaptureService.PopulateRecentFolderMenu(
                        menu,
                        delegate
                        {
                            activeViewMode = "cat:" + cid;
                            icons.ResetScroll();
                            Refresh(true);
                        },
                        null,
                        delegate
                        {
                            activeViewMode = "all";
                            if (Program.S != null) { Program.S.LaunchpadGroupByCategory = false; Program.Save(); }
                            icons.ResetScroll();
                            Refresh(true);
                        });
                    return menu;
                }
                menu.Items.Add(Item("打开分类文件夹", delegate
                {
                    activeViewMode = "cat:" + cid;
                    icons.ResetScroll();
                    Refresh(true);
                }));
                menu.Items.Add(Item("切换为全部平铺", delegate
                {
                    activeViewMode = "all";
                    if (Program.S != null) { Program.S.LaunchpadGroupByCategory = false; Program.Save(); }
                    icons.ResetScroll();
                    Refresh(true);
                }));
                return menu;
            }
            bool inRecent = string.Equals(activeViewMode, "cat:" + AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
            if (!SystemItems.IsSystem(path) && (File.Exists(path) || Directory.Exists(path)))
                menu.Items.Add(Item("打开所在文件夹", delegate { dismissing = true; Program.RevealInExplorer(path); Close(); }));
            var admin = Item("以管理员身份运行", delegate { dismissing = true; if (AdminRun.Run(path)) Close(); else dismissing = false; });
            admin.Tag = "admin";
            if (AdminRun.Supported(path)) { menu.Items.Add(admin); menu.Items.Add(new Separator()); }
            if (DesktopClassifier.IsApp(path))
                menu.Items.Add(AppCategorizer.BuildMoveCategoryMenu(this, path, inRecent ? (Action)(delegate { RecentCaptureService.DismissItem(path, false); }) : null));
            menu.Items.Add(Item("固定到 Dock", delegate
            {
                if (!Program.S.Pins.Contains(path)) { Program.S.Pins.Add(path); Program.Save(); Program.RefreshDock(); }
            }));
            var send = new MenuItem { Header = "发送至桌面收纳" };
            foreach (var box in Program.S.Boxes)
            {
                var target = box;
                send.Items.Add(Item(box.Title + (box.Enabled ? "" : "（已关闭）"), delegate { SendItem(path, target); }));
            }
            if (send.Items.Count > 0) send.Items.Add(new Separator());
            send.Items.Add(Item("新建收纳格并添加", delegate { SendItem(path, null); }));
            menu.Items.Add(send);
            // 2.2.9: edit the launchpad (only the entry; the real file stays where it is)
            menu.Items.Add(new Separator());
            if (LaunchpadStore.IsPinned(path))
            {
                var pinned = Program.S.LaunchpadItems; int i = pinned.FindIndex(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
                var left = Item("向前移动", delegate { LaunchpadStore.Move(path, -1); }); left.IsEnabled = i > 0; menu.Items.Add(left);
                var right = Item("向后移动", delegate { LaunchpadStore.Move(path, 1); }); right.IsEnabled = i >= 0 && i < pinned.Count - 1; menu.Items.Add(right);
            }
            if (inRecent)
                menu.Items.Add(Item("移出「新增与下载」（不删原文件）", delegate { RecentCaptureService.DismissItem(path); }));
            else
                menu.Items.Add(Item("从启动台移除", delegate { LaunchpadStore.Remove(path); }));
            return menu;
        }
        void SendItem(string path, BoxData box)
        {
            try { Program.SendToOrganizer(path, box); }
            catch (Exception error) { MessageBox.Show(error.Message, "未能添加到收纳"); }
        }

        protected override void Material(string material)
        {
            base.Material(material == "frosted" ? "frosted" : "liquid");
            UpdateBackdrop();
        }

        internal void TestMaterial2(string material) { Material(material); }
        internal string CurrentMaterial { get { return State.Material; } }
        internal bool TestLiveFrost { get { return liveBackdrop != null && liveBackdrop.Enabled; } }
        internal float TestBackdropOpacity { get { return liveBackdrop == null ? -1f : liveBackdrop.TargetOpacity; } }
        internal IntPtr TestBackdropHandle { get { return liveBackdrop == null ? IntPtr.Zero : liveBackdrop.Handle; } }

        void UpdateBackdrop(bool hidden = false)
        {
            if (WasClosed || new System.Windows.Interop.WindowInteropHelper(this).Handle == IntPtr.Zero) return;
            if (State.Material == "frosted" && liveBackdrop == null)
            {
                liveBackdrop = new DockBackdrop();
                liveBackdrop.Fade(hidden || Root.Opacity < 0.5 ? 0f : 1f, 0);
            }
            if (State.Material != "frosted" && liveBackdrop != null)
            {
                liveBackdrop.Dispose();
                liveBackdrop = null;
            }
            SyncBackdrop();
        }

        void SyncBackdrop()
        {
            if (liveBackdrop == null || WasClosed) return;
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (!IsVisible || Root.ActualWidth < 1 || Root.ActualHeight < 1 || PresentationSource.FromVisual(Root) == null)
            {
                liveBackdrop.Sync(handle, Rect.Empty, 1, false);
                return;
            }
            var topLeft = Root.PointToScreen(new Point());
            var bottomRight = Root.PointToScreen(new Point(Root.ActualWidth, Root.ActualHeight));
            liveBackdrop.Sync(handle, new Rect(topLeft, bottomRight), (bottomRight.X - topLeft.X) / Root.ActualWidth * 22.0 / 25.0, true);
        }

        protected override ContextMenu Menu()
        {
            // Only launchpad-relevant commands: no collapse / lock / restore / close-widget items.
            var menu = base.Menu();
            var materials = (MenuItem)menu.Items[0];
            ((MenuItem)materials.Items[0]).Header = "玻璃 · 实时清透";
            ((MenuItem)materials.Items[1]).Header = "磨砂 · 实时模糊";
            var settings = menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Header, "打开设置"));
            menu.Items.Clear();
            menu.Items.Add(materials);
            var add = new MenuItem { Header = "添加到启动台…", Icon = MenuTheme.Glyph("\uE710") };
            add.Click += delegate { AddFiles(); };
            menu.Items.Add(add);
            var restore = new MenuItem { Header = "恢复已移除的项目", Icon = MenuTheme.Glyph("\uE777") };
            restore.SubmenuOpened += delegate { FillRestore(restore); };
            FillRestore(restore);
            menu.Opened += delegate { FillRestore(restore); };
            menu.Items.Add(restore);
            searchMenuItem = new MenuItem { Header = "显示搜索", IsCheckable = true, IsChecked = !Program.S.HideSearch };
            searchMenuItem.Click += delegate { Program.SetSearchHidden(!searchMenuItem.IsChecked); };
            menu.Items.Add(searchMenuItem);
            if (settings != null)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(settings);
            }
            return menu;
        }

        internal static void FillRestore(MenuItem restore)
        {
            restore.Items.Clear();
            var removed = LaunchpadStore.Removed;
            foreach (var r in removed)
            {
                string target = r;
                string name = SystemItems.IsSystem(r) ? SystemItems.NameOf(r) : System.IO.Path.GetFileNameWithoutExtension(r);
                restore.Items.Add(new MenuItem { Header = string.IsNullOrEmpty(name) ? r : name, ToolTip = r });
                ((MenuItem)restore.Items[restore.Items.Count - 1]).Click += delegate { LaunchpadStore.Restore(target); };
            }
            if (removed.Count > 1) { restore.Items.Add(new Separator()); var all = new MenuItem { Header = "全部恢复" }; all.Click += delegate { LaunchpadStore.Restore(null); }; restore.Items.Add(all); }
            if (removed.Count == 0) restore.Items.Add(new MenuItem { Header = "（没有已移除的项目）", IsEnabled = false });
        }
        internal ContextMenu TestBlankMenu() { return Menu(); }

        bool OwnsPopup(IntPtr h)
        {
            if (h == IntPtr.Zero)
                return false;
            var own = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (h == own)
                return true;
            var source = System.Windows.Interop.HwndSource.FromHwnd(h);
            if (source != null && source.RootVisual != null)
            {
                if (source.RootVisual.GetType().Name == "PopupRoot") return true;
                var win = source.RootVisual as Window;
                if (win != null && win.Owner == this) return true;
            }
            for (int i = 0; i < 8 && h != IntPtr.Zero; i++)
            {
                h = Native.GetParent(h);
                if (h == own)
                    return true;
            }

            return false;
        }

        internal void CheckOutside(Native.POINT point)
        {
            if (dismissing || WasClosed || !IsVisible)
                return;
            Native.RECT rect;
            var own = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (!Native.GetWindowRect(own, out rect))
                return;
            if (point.X >= rect.L && point.X < rect.R && point.Y >= rect.T && point.Y < rect.B)
                return;
            if (!OwnsPopup(Native.WindowFromPoint(point)))
                Dismiss();
        }

        static BoxData CreateState()
        {
            var wa = SystemParameters.WorkArea;
            var dock = Program.App.Windows.OfType<DockWindow>().FirstOrDefault(w => !w.WasClosed);
            double bottom = dock == null ? wa.Bottom - 100 : dock.PlateTop - 14;
            bottom = Math.Max(wa.Top + 180, bottom);
            double width = Math.Min(880, wa.Width - 32), height = Math.Min(520, bottom - wa.Top - 24);
            double center = dock == null ? wa.Left + wa.Width / 2 : dock.Left + dock.Width / 2;
            var state = Program.Widget("launchpad", 0, 0, width, height);
            state.X = Math.Max(wa.Left + 16, Math.Min(wa.Right - width - 16, center - width / 2));
            state.Y = bottom - height;
            state.Width = width;
            state.Height = height;
            state.Collapsed = false;
            state.Locked = true;
            if (state.Material != "frosted") state.Material = "liquid";
            return state;
        }

        void AnimatePopup(bool show)
        {
            var move = Root.RenderTransform as TranslateTransform;
            if (move == null)
            {
                move = new TranslateTransform();
                Root.RenderTransform = move;
            }

            var ease = new CubicEase
            {
                EasingMode = EasingMode.EaseOut
            };
            var time = TimeSpan.FromMilliseconds(show ? 160 : 100);
            if (liveBackdrop != null)
            {
                SyncBackdrop();
                liveBackdrop.Fade(show ? 1f : 0f, (int)time.TotalMilliseconds);
            }
            var fade = new DoubleAnimation(show ? 1 : 0, time) { EasingFunction = ease };
            if (Variant != "0" && Variant != "D") Root.CacheMode = new BitmapCache();
            fade.Completed += delegate { if (show) { Root.CacheMode = null; FinishOpen(); } };
            if (Variant == "B" || Variant == "C" || Variant == "D") BeginAnimation(OpacityProperty, fade); else Root.BeginAnimation(OpacityProperty, fade);
            if (Variant == "C" || Variant == "D") { move.Y = show ? 0 : 6; }
            else move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : 6, time) { EasingFunction = ease });
        }

        void AddFiles()
        {
            dismissing = true;
            var d = new OpenFileDialog
            {
                Title = "添加到启动台",
                Multiselect = true,
                Filter = "所有文件|*.*"
            };
            if (d.ShowDialog(this) == true)
            {
                LaunchpadStore.Pin(d.FileNames);
            }

            dismissing = false;
        }

        internal bool TestGridSettled
        {
            get
            {
                return icons.PositionsSettled;
            }
        }

        public void Dismiss()
        {
            if (dismissing || WasClosed)
                return;
            dismissing = true;
            AnimatePopup(false);
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(110)
            };
            timer.Tick += delegate
            {
                timer.Stop();
                Close();
            };
            timer.Start();
        }

        // 2.3.1: the first screen of icons is laid out and drawn before the animation; the rest (below the fold) is added right after it, so opening is not slowed by 60+ tiles.
        internal const int FirstBatch = 35;
        bool restPending;
        internal bool TestRestPending { get { return restPending; } }
        void RebuildCategoryBar(List<AppCategoryGroup> groups)
        {
            if (categoryBar == null) return;
            categoryBar.Children.Clear();
            bool searching = (search.Text ?? "").Trim().Length > 0;
            AddCategoryPill("文件夹视图", !searching && activeViewMode == "folders", delegate
            {
                if (search != null && search.Text.Length > 0) search.Text = "";
                activeViewMode = "folders";
                if (Program.S != null && !Program.Preview) { Program.S.LaunchpadGroupByCategory = true; Program.Save(); }
                icons.ResetScroll();
                Refresh(true);
            });
            AddCategoryPill("全部平铺 (" + paths.Count + ")", !searching && activeViewMode == "all", delegate
            {
                if (search != null && search.Text.Length > 0) search.Text = "";
                activeViewMode = "all";
                if (Program.S != null && !Program.Preview) { Program.S.LaunchpadGroupByCategory = false; Program.Save(); }
                icons.ResetScroll();
                Refresh(true);
            });
            foreach (var g in groups)
            {
                string cid = g.Id;
                string mode = "cat:" + cid;
                AddCategoryPill(g.Name + " (" + g.Items.Count + ")", !searching && string.Equals(activeViewMode, mode, StringComparison.OrdinalIgnoreCase), delegate
                {
                    if (search != null && search.Text.Length > 0) search.Text = "";
                    activeViewMode = mode;
                    icons.ResetScroll();
                    Refresh(true);
                }, cid);
            }
        }

        void AddCategoryPill(string text, bool active, Action onClick, string dropCategoryId = null)
        {
            var bg = active
                ? new SolidColorBrush(Color.FromArgb(180, 38, 128, 158))
                : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            var border = active
                ? new SolidColorBrush(Color.FromArgb(210, 140, 225, 255))
                : new SolidColorBrush(Color.FromArgb(75, 255, 255, 255));
            var pill = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
                AllowDrop = !string.IsNullOrEmpty(dropCategoryId),
                Child = Program.Text(text, 12, active ? "#FFFFFF" : "#DCE6F2")
            };
            pill.MouseEnter += delegate { if (!active) pill.Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)); };
            pill.MouseLeave += delegate { if (!active) pill.Background = bg; };
            pill.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e) { onClick(); e.Handled = true; };
            if (!string.IsNullOrEmpty(dropCategoryId))
            {
                string cid = dropCategoryId;
                DragEventHandler onPillDrag = delegate (object s, DragEventArgs e)
                {
                    var eff = AppCategorizer.DropEffectFor(e.Data, e.AllowedEffects);
                    if (eff != DragDropEffects.None)
                    {
                        e.Effects = eff;
                        pill.Background = new SolidColorBrush(Color.FromArgb(185, 42, 168, 214));
                        pill.BorderBrush = new SolidColorBrush(Color.FromArgb(240, 168, 238, 255));
                        e.Handled = true;
                    }
                };
                pill.DragEnter += onPillDrag;
                pill.DragOver += onPillDrag;
                pill.DragLeave += delegate { pill.Background = bg; pill.BorderBrush = border; };
                pill.Drop += delegate (object s, DragEventArgs e)
                {
                    pill.Background = bg;
                    pill.BorderBrush = border;
                    HandleLaunchpadDrop(AppCategorizer.ExtractDroppedPaths(e.Data), cid, null);
                    e.Handled = true;
                };
            }
            categoryBar.Children.Add(pill);
        }

        void HandleLaunchpadDrop(IList<string> dropped, string targetCategoryId, string pulseVirtualPath)
        {
            if (dropped == null || dropped.Count == 0) return;
            bool isRecent = string.Equals(targetCategoryId, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
            bool hasConcreteCategory = !string.IsNullOrWhiteSpace(targetCategoryId) && !isRecent;

            if (isRecent)
            {
                foreach (var p in dropped)
                    RecentCaptureService.RecordCaptured(p, DateTime.UtcNow.Ticks);
            }
            else
            {
                LaunchpadStore.Pin(dropped);
                if (hasConcreteCategory)
                {
                    foreach (var p in dropped)
                    {
                        AppCategorizer.SetManualOverride(p, targetCategoryId, false);
                        RecentCaptureService.DismissItem(p, false);
                    }
                    Program.Save();
                }
            }
            AppCategorizer.RefreshAllViews();
            if (!string.IsNullOrEmpty(pulseVirtualPath))
                icons.PulseTile(pulseVirtualPath);
            string suffix = dropped.Count > 1 ? "（" + dropped.Count + " 项）" : "";
            if (isRecent)
                Toast("\uE8B7", "已加入「" + AppCategorizer.CategoryName(targetCategoryId) + "」" + suffix);
            else if (hasConcreteCategory)
                Toast("\uE8B7", "已移入「" + AppCategorizer.CategoryName(targetCategoryId) + "」" + suffix);
            else
                Toast("\uE710", "已添加到启动台" + suffix);
        }

        void Refresh(bool full = false)
        {
            bool showRecent = RecentCaptureService.IsEnabled();
            var recentItems = showRecent ? RecentCaptureService.CollectRecentItems(Program.S.LaunchpadHidden) : null;
            var groups = showRecent
                ? AppCategorizer.BuildGroupsWithRecent(paths, "launchpad", recentItems, true)
                : AppCategorizer.BuildGroups(paths, "launchpad");
            RebuildCategoryBar(groups);
            string q = (search.Text ?? "").Trim();
            if (q.Length > 0)
            {
                IEnumerable<string> pool = showRecent ? paths.Concat(recentItems).Distinct(StringComparer.OrdinalIgnoreCase) : (IEnumerable<string>)paths;
                shownPaths = pool.Where(p => Program.DisplayName(p).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                restPending = false;
                icons.SetItems(shownPaths);
                return;
            }
            if (activeViewMode == "folders")
            {
                shownPaths = groups.Select(g => g.VirtualPath).ToList();
                restPending = false;
                icons.SetItems(shownPaths);
                return;
            }
            if (activeViewMode != null && activeViewMode.StartsWith("cat:", StringComparison.OrdinalIgnoreCase))
            {
                string cid = activeViewMode.Substring(4);
                var match = groups.FirstOrDefault(g => string.Equals(g.Id, cid, StringComparison.OrdinalIgnoreCase));
                bool allowEmpty = match != null && string.Equals(match.Id, AppCategorizer.RecentCategoryId, StringComparison.OrdinalIgnoreCase);
                if (match != null && (match.Items.Count > 0 || allowEmpty))
                {
                    shownPaths = match.Items.ToList();
                    restPending = false;
                    icons.SetItems(shownPaths);
                    return;
                }
                activeViewMode = "folders";
                shownPaths = groups.Select(g => g.VirtualPath).ToList();
                restPending = false;
                icons.SetItems(shownPaths);
                return;
            }
            shownPaths = paths.ToList();
            if (full || shownPaths.Count <= FirstBatch || !restPending) { restPending = false; icons.SetItems(shownPaths); }
            else icons.SetItems(shownPaths.Take(FirstBatch));
        }
        void FinishOpen()
        {
            if (!restPending || WasClosed) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { if (restPending && !WasClosed) Refresh(true); }));
        }
    }
}
