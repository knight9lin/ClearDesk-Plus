using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClearDesk
{
    public sealed class DockWindowSwitcher : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PSIZE { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        struct DWM_THUMBNAIL_PROPERTIES
        {
            public uint dwFlags;
            public Native.RECT rcDestination;
            public Native.RECT rcSource;
            public byte opacity;
            [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
            [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
        }

        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out PSIZE size);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int count);

        const uint DWM_TNP_RECTDESTINATION = 0x00000001;
        const uint DWM_TNP_VISIBLE = 0x00000008;
        const uint DWM_TNP_OPACITY = 0x00000004;
        const uint DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

        static readonly Brush BgBrush = new SolidColorBrush(Color.FromRgb(26, 29, 33));
        static readonly Brush CardBrush = new SolidColorBrush(Color.FromRgb(38, 42, 48));
        static readonly Brush CardHoverBrush = new SolidColorBrush(Color.FromRgb(50, 56, 64));
        static readonly Brush CardActiveBorder = new SolidColorBrush(Color.FromRgb(42, 148, 168));
        static readonly Brush CardNormalBorder = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        static readonly Brush PreviewSlotBrush = new SolidColorBrush(Color.FromRgb(20, 23, 27));
        static readonly Brush CloseHoverBrush = new SolidColorBrush(Color.FromRgb(196, 43, 28));

        readonly StackPanel cardsPanel = new StackPanel { Orientation = Orientation.Horizontal };
        readonly ScrollViewer scroller;
        readonly List<Tuple<IntPtr, FrameworkElement, IntPtr>> thumbs = new List<Tuple<IntPtr, FrameworkElement, IntPtr>>();
        readonly DispatcherTimer hideTimer;
        RunningApps running;
        RunningApp currentApp;
        string currentKey;
        DateTime hiddenAt = DateTime.MinValue, shownAt = DateTime.MinValue;
        internal bool WasClosed { get; private set; }
        internal string CurrentKey { get { return IsVisible ? currentKey : null; } }
        internal bool RecentlyDismissedFor(string key) { return key == currentKey && (DateTime.UtcNow - hiddenAt).TotalMilliseconds < 260; }

        public DockWindowSwitcher()
        {
            Title = "ClearDesk · 窗口切换";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = BgBrush;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;

            scroller = new ScrollViewer
            {
                Content = cardsPanel,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Padding = new Thickness(10)
            };
            scroller.PreviewMouseWheel += (s, e) =>
            {
                scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta * 0.6);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateThumbnailRects));
                e.Handled = true;
            };
            scroller.ScrollChanged += delegate { UpdateThumbnailRects(); };
            Content = scroller;

            hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                if (!IsMouseOver) Dismiss();
            };

            MouseEnter += delegate { hideTimer.Stop(); };
            MouseLeave += delegate { ScheduleHide(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
            Deactivated += delegate { if (IsVisible && !IsMouseOver && (DateTime.UtcNow - shownAt).TotalMilliseconds > 220) Dismiss(); };

            SourceInitialized += delegate
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref round, 4);
                int border = 0x00524B45;
                DwmSetWindowAttribute(hwnd, 34, ref border, 4);
            };
            Closed += delegate
            {
                WasClosed = true;
                hideTimer.Stop();
                ClearThumbnails();
            };
        }

        internal void CancelHide() { hideTimer.Stop(); }
        internal void ScheduleHide()
        {
            if (!IsVisible) return;
            hideTimer.Stop();
            hideTimer.Start();
        }

        internal void ShowFor(DockWindow dock, FrameworkElement anchor, RunningApps apps, DockEntry entry, bool activate)
        {
            if (apps == null || entry == null || entry.Running == null) { Dismiss(); return; }
            var app = entry.Running;
            var wins = app.Windows.Where(h => Native.IsWindow(h) && Native.IsWindowVisible(h)).ToList();
            if (wins.Count < 2) { Dismiss(); return; }

            hideTimer.Stop();
            running = apps;
            currentApp = app;
            currentKey = app.Identity != null ? app.Identity.Key : entry.PinPath;
            BuildCards(app, wins);

            var geo = dock != null ? dock.Geometry() : DockPlacement.Provider(null);
            var wa = DockPlacement.WorkDip(geo);
            scroller.MaxWidth = Math.Max(260, wa.Width - 32);

            shownAt = DateTime.UtcNow;
            if (!IsVisible)
            {
                Opacity = 1;
                Show();
            }
            UpdateLayout();

            double w = ActualWidth > 10 ? ActualWidth : Math.Min(scroller.MaxWidth, wins.Count * 234 + 20);
            double h = ActualHeight > 10 ? ActualHeight : 176;
            double cx = wa.Left + wa.Width / 2;
            double bottom = wa.Bottom - 8;
            if (dock != null && dock.IsVisible)
            {
                bottom = dock.PlateTop - 8;
                if (anchor != null && anchor.ActualWidth > 0)
                {
                    try
                    {
                        var src = PresentationSource.FromVisual(dock);
                        var pt = anchor.PointToScreen(new Point(anchor.ActualWidth / 2, 0));
                        if (src != null && src.CompositionTarget != null)
                            pt = src.CompositionTarget.TransformFromDevice.Transform(pt);
                        cx = pt.X;
                    }
                    catch { cx = dock.Left + dock.Width / 2; }
                }
            }
            Left = Math.Max(wa.Left + 8, Math.Min(wa.Right - w - 8, cx - w / 2));
            Top = Math.Max(wa.Top + 8, bottom - h);

            if (activate) Activate();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RegisterThumbnails));
        }

        public void Dismiss()
        {
            hideTimer.Stop();
            ClearThumbnails();
            if (IsVisible)
            {
                hiddenAt = DateTime.UtcNow;
                Hide();
            }
        }

        void BuildCards(RunningApp app, List<IntPtr> wins)
        {
            ClearThumbnails();
            cardsPanel.Children.Clear();
            IntPtr fg = Native.GetForegroundWindow();

            foreach (var hwnd in wins)
            {
                IntPtr target = hwnd;
                string title = ReadTitle(target);
                bool active = target == fg || target == app.Preferred;

                var root = new Grid();
                root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
                root.RowDefinitions.Add(new RowDefinition());

                var header = new Grid { Margin = new Thickness(8, 2, 4, 2) };
                header.ColumnDefinitions.Add(new ColumnDefinition());
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleBlock = new TextBlock
                {
                    Text = title,
                    FontSize = 12,
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = title
                };
                header.Children.Add(titleBlock);

                var closeBtn = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    ToolTip = "关闭此窗口",
                    Child = new TextBlock { Text = "✕", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(200, 206, 214)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
                closeBtn.MouseEnter += delegate { closeBtn.Background = CloseHoverBrush; ((TextBlock)closeBtn.Child).Foreground = Brushes.White; };
                closeBtn.MouseLeave += delegate { closeBtn.Background = Brushes.Transparent; ((TextBlock)closeBtn.Child).Foreground = new SolidColorBrush(Color.FromRgb(200, 206, 214)); };
                closeBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
                closeBtn.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    if (running != null) running.CloseSingleWindow(app, target);
                    Dismiss();
                };
                Grid.SetColumn(closeBtn, 1);
                header.Children.Add(closeBtn);
                root.Children.Add(header);

                var previewSlot = new Border
                {
                    Width = 206, Height = 116,
                    CornerRadius = new CornerRadius(8),
                    Background = PreviewSlotBrush,
                    Margin = new Thickness(6, 0, 6, 6),
                    Child = new TextBlock
                    {
                        Text = Native.IsIconic(target) ? "已最小化 · 点击恢复" : title,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(135, 145, 158)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(8, 0, 8, 0)
                    }
                };
                Grid.SetRow(previewSlot, 1);
                root.Children.Add(previewSlot);

                var card = new Border
                {
                    Width = 220, Height = 154,
                    CornerRadius = new CornerRadius(12),
                    Background = CardBrush,
                    BorderBrush = active ? CardActiveBorder : CardNormalBorder,
                    BorderThickness = new Thickness(active ? 1.5 : 1),
                    Margin = new Thickness(4, 0, 4, 0),
                    Cursor = Cursors.Hand,
                    Child = root
                };
                card.MouseEnter += delegate { card.Background = CardHoverBrush; };
                card.MouseLeave += delegate { card.Background = CardBrush; };
                card.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    var r = running;
                    var a = currentApp;
                    Dismiss();
                    if (r != null && a != null) r.ActivateWindow(a, target);
                };

                cardsPanel.Children.Add(card);
                thumbs.Add(Tuple.Create(IntPtr.Zero, (FrameworkElement)previewSlot, target));
            }
        }

        void RegisterThumbnails()
        {
            if (WasClosed || !IsVisible) return;
            IntPtr dest = new WindowInteropHelper(this).Handle;
            if (dest == IntPtr.Zero) return;
            for (int i = 0; i < thumbs.Count; i++)
            {
                var item = thumbs[i];
                if (item.Item1 != IntPtr.Zero) continue;
                IntPtr hThumb;
                if (DwmRegisterThumbnail(dest, item.Item3, out hThumb) == 0 && hThumb != IntPtr.Zero)
                    thumbs[i] = Tuple.Create(hThumb, item.Item2, item.Item3);
            }
            UpdateThumbnailRects();
        }

        void UpdateThumbnailRects()
        {
            if (WasClosed || !IsVisible) return;
            var src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null) return;
            var toDevice = src.CompositionTarget.TransformToDevice;
            var viewRect = new Rect(0, 0, scroller.ViewportWidth > 0 ? scroller.ViewportWidth : ActualWidth, ActualHeight);

            foreach (var item in thumbs)
            {
                IntPtr hThumb = item.Item1;
                if (hThumb == IntPtr.Zero) continue;
                var slot = item.Item2;
                if (!slot.IsLoaded || slot.ActualWidth < 2 || slot.ActualHeight < 2) continue;
                Point tl = slot.TranslatePoint(new Point(0, 0), this);
                Point br = slot.TranslatePoint(new Point(slot.ActualWidth, slot.ActualHeight), this);
                bool visible = br.X > 4 && tl.X < viewRect.Width - 4;
                if (!visible)
                {
                    var hide = new DWM_THUMBNAIL_PROPERTIES { dwFlags = DWM_TNP_VISIBLE, fVisible = false };
                    DwmUpdateThumbnailProperties(hThumb, ref hide);
                    continue;
                }
                Point dtl = toDevice.Transform(tl);
                Point dbr = toDevice.Transform(br);
                int boxW = Math.Max(1, (int)Math.Round(dbr.X - dtl.X));
                int boxH = Math.Max(1, (int)Math.Round(dbr.Y - dtl.Y));

                PSIZE srcSize;
                int dstW = boxW, dstH = boxH;
                if (DwmQueryThumbnailSourceSize(hThumb, out srcSize) == 0 && srcSize.x > 0 && srcSize.y > 0)
                {
                    double scale = Math.Min((double)boxW / srcSize.x, (double)boxH / srcSize.y);
                    dstW = Math.Max(1, (int)Math.Round(srcSize.x * scale));
                    dstH = Math.Max(1, (int)Math.Round(srcSize.y * scale));
                }
                int ox = (int)Math.Round(dtl.X) + (boxW - dstW) / 2;
                int oy = (int)Math.Round(dtl.Y) + (boxH - dstH) / 2;

                var props = new DWM_THUMBNAIL_PROPERTIES
                {
                    dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
                    rcDestination = new Native.RECT { L = ox, T = oy, R = ox + dstW, B = oy + dstH },
                    opacity = 255,
                    fVisible = true,
                    fSourceClientAreaOnly = false
                };
                DwmUpdateThumbnailProperties(hThumb, ref props);
            }
        }

        void ClearThumbnails()
        {
            foreach (var item in thumbs)
                if (item.Item1 != IntPtr.Zero)
                    try { DwmUnregisterThumbnail(item.Item1); } catch { }
            thumbs.Clear();
        }

        static string ReadTitle(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            return sb.Length > 0 ? sb.ToString() : "窗口";
        }
    }
}
