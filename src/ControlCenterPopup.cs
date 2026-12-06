using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClearDesk
{
    internal static class BrightnessControl
    {
        static readonly object WriteLock = new object();
        static int pending = -1;
        static bool writing;
        static string cachedMonitorName;

        internal static bool TryRead(out int percent)
        {
            percent = 100;
            try
            {
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                using (var col = s.Get())
                {
                    foreach (ManagementObject obj in col)
                    {
                        using (obj)
                        {
                            percent = Convert.ToInt32(obj["CurrentBrightness"]);
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        internal static void SetAsync(int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            lock (WriteLock)
            {
                pending = percent;
                if (writing) return;
                writing = true;
            }
            Task.Run(FlushLoop);
        }

        static void FlushLoop()
        {
            while (true)
            {
                int val;
                lock (WriteLock)
                {
                    if (pending < 0) { writing = false; return; }
                    val = pending;
                    pending = -1;
                }
                try
                {
                    using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    using (var col = s.Get())
                    {
                        foreach (ManagementObject obj in col)
                            using (obj)
                                obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)val });
                    }
                }
                catch { }
            }
        }

        internal static string PrimaryMonitorName()
        {
            if (cachedMonitorName != null) return cachedMonitorName;
            try
            {
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT UserFriendlyName FROM WmiMonitorID"))
                using (var col = s.Get())
                {
                    foreach (ManagementObject obj in col)
                    {
                        using (obj)
                        {
                            var arr = obj["UserFriendlyName"] as ushort[];
                            if (arr != null && arr.Length > 0)
                            {
                                var chars = arr.TakeWhile(c => c != 0).Select(c => (char)c).ToArray();
                                string name = new string(chars).Trim();
                                if (name.Length > 0) return cachedMonitorName = name;
                            }
                        }
                    }
                }
            }
            catch { }
            try
            {
                var p = System.Windows.Forms.Screen.PrimaryScreen;
                if (p != null && !string.IsNullOrEmpty(p.DeviceName)) return cachedMonitorName = p.DeviceName.Replace(@"\\.\", "");
            }
            catch { }
            return cachedMonitorName = "显示器";
        }
    }

    public sealed class ControlCenterPopup : Window
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        static readonly Brush PanelBg = new SolidColorBrush(Color.FromRgb(26, 29, 33));
        static readonly Brush CardOffBg = new SolidColorBrush(Color.FromRgb(42, 45, 50));
        static readonly Brush CardOffHover = new SolidColorBrush(Color.FromRgb(54, 58, 64));
        static readonly Brush CardOnBg = new SolidColorBrush(Color.FromRgb(24, 98, 111));
        static readonly Brush CardOnHover = new SolidColorBrush(Color.FromRgb(30, 116, 131));
        static readonly Brush CircleOffBg = new SolidColorBrush(Color.FromRgb(62, 66, 72));
        static readonly Brush CircleOnBg = new SolidColorBrush(Color.FromRgb(48, 125, 138));
        static readonly Brush PillBg = new SolidColorBrush(Color.FromRgb(42, 45, 50));
        static readonly Brush PillHover = new SolidColorBrush(Color.FromRgb(56, 60, 67));
        static readonly Brush TrackBg = new SolidColorBrush(Color.FromRgb(68, 73, 79));
        static readonly Brush AccentTeal = new SolidColorBrush(Color.FromRgb(31, 122, 138));
        static readonly Brush SubTextBrush = new SolidColorBrush(Color.FromRgb(184, 192, 200));
        static readonly Brush SubOnBrush = new SolidColorBrush(Color.FromRgb(215, 240, 244));
        static readonly Brush DividerBrush = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
        static readonly Brush ThumbBorder = new SolidColorBrush(Color.FromArgb(65, 0, 0, 0));

        readonly Grid pages = new Grid();
        readonly StackPanel mainPage = new StackPanel();
        readonly TextBlock netPillText, batteryText;
        readonly Border wifiCard, wifiCircle, btCard, btCircle, hotspotCard, hotspotCircle, airplaneCard, airplaneCircle;
        readonly TextBlock wifiSub, btSub, hotspotSub, airplaneSub;
        readonly TextBlock volPct, brightPct, audioDevText, monitorText;
        readonly Path volSpeaker;
        readonly Grid volBar, brightBar;
        readonly Border volFill, volThumb, brightFill, brightThumb, brightRow;

        OutputVolume volume;
        RadioSwitch wifi, bluetooth;
        Task wifiStartTask, btStartTask;
        WifiSubPage wifiPage;
        BluetoothSubPage btPage;
        Windows.Devices.Enumeration.DeviceWatcher[] btWatchers;
        readonly HashSet<string> btConnected = new HashSet<string>();
        DockWindow lastDock;
        FrameworkElement lastAnchor;
        bool servicesReady, netHooked, menuOpen, wifiConnected, hotspotOn, airplaneOn, brightnessAvailable;
        string wifiSsid;
        int brightnessVal = 100;
        DateTime dismissedAt = DateTime.MinValue, shownAt = DateTime.MinValue;
        internal bool WasClosed { get; private set; }
        internal bool RecentlyDismissed { get { return (DateTime.UtcNow - dismissedAt).TotalMilliseconds < 280; } }

        public ControlCenterPopup()
        {
            Title = "ClearDesk · 控制中心";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;   // Native DWM rounded corners + GPU shadow, 0% CPU under SoftwareOnly!
            Background = PanelBg;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.Height;
            Width = 368;

            // ---- Header ----
            var header = new Grid { Margin = new Thickness(2, 0, 2, 14) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = Text("控制中心", 16.5, Brushes.White, FontWeights.Bold);
            title.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(title);

            netPillText = Text("网络", 12.5, new SolidColorBrush(Color.FromRgb(220, 226, 232)), FontWeights.Medium);
            netPillText.TextTrimming = TextTrimming.CharacterEllipsis;
            netPillText.MaxWidth = 132;
            var netPill = new Border
            {
                Background = PillBg,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(14, 0, 10, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "打开网络和 Internet 设置",
                Child = netPillText
            };
            AttachHover(netPill, PillBg, PillHover);
            netPill.MouseLeftButtonUp += (s, e) => { Dismiss(); QuickControlWindow.Open("ms-settings:network"); e.Handled = true; };
            Grid.SetColumn(netPill, 1);
            header.Children.Add(netPill);

            batteryText = Text("", 13.5, new SolidColorBrush(Color.FromRgb(215, 221, 228)), FontWeights.Medium);
            batteryText.VerticalAlignment = VerticalAlignment.Center;
            batteryText.Margin = new Thickness(0, 0, 10, 0);
            batteryText.Cursor = Cursors.Hand;
            batteryText.ToolTip = "打开电源和电池设置";
            batteryText.MouseLeftButtonUp += (s, e) => { Dismiss(); QuickControlWindow.Open("ms-settings:powersleep"); e.Handled = true; };
            Grid.SetColumn(batteryText, 2);
            header.Children.Add(batteryText);

            var gearBtn = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
                ToolTip = "左键：ClearDesk 设置 · 右键：Windows 系统设置",
                Child = Glyph("\uE713", 17, Brushes.White)
            };
            AttachHover(gearBtn, Brushes.Transparent, PillHover);
            gearBtn.MouseLeftButtonUp += (s, e) => { Dismiss(); Program.ShowSettings(); e.Handled = true; };
            gearBtn.MouseRightButtonUp += (s, e) => { Dismiss(); QuickControlWindow.Open("ms-settings:"); e.Handled = true; };
            Grid.SetColumn(gearBtn, 3);
            header.Children.Add(gearBtn);
            mainPage.Children.Add(header);

            // ---- 2x2 Toggle Tiles ----
            var tiles = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            wifiCard = CreateToggleTile("\uE701", "Wi-Fi", true, out wifiCircle, out wifiSub,
                async delegate { await ToggleRadio(wifi, wifiStartTask, wifiSub); },
                delegate { ShowSubPage("wifi"); });
            btCard = CreateToggleTile("\uE702", "蓝牙", true, out btCircle, out btSub,
                async delegate { await ToggleRadio(bluetooth, btStartTask, btSub); },
                delegate { ShowSubPage("bt"); });
            hotspotCard = CreateToggleTile("\uE704", "移动热点", false, out hotspotCircle, out hotspotSub,
                async delegate { await ToggleHotspot(); }, null);
            airplaneCard = CreateToggleTile("\uE709", "飞行模式", false, out airplaneCircle, out airplaneSub,
                delegate { Dismiss(); QuickControlWindow.Open("ms-settings:network-airplanemode"); }, null);

            Grid.SetRow(wifiCard, 0); Grid.SetColumn(wifiCard, 0); tiles.Children.Add(wifiCard);
            Grid.SetRow(btCard, 0); Grid.SetColumn(btCard, 2); tiles.Children.Add(btCard);
            Grid.SetRow(hotspotCard, 2); Grid.SetColumn(hotspotCard, 0); tiles.Children.Add(hotspotCard);
            Grid.SetRow(airplaneCard, 2); Grid.SetColumn(airplaneCard, 2); tiles.Children.Add(airplaneCard);
            mainPage.Children.Add(tiles);

            // ---- Volume Slider ----
            volSpeaker = new Path
            {
                Stroke = Brushes.White, StrokeThickness = 1.5,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Width = 18, Height = 16, Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            var volRow = CreateSliderRow(volSpeaker, "点击静音 / 取消静音", delegate { if (volume != null && volume.Available) { volume.SetMuted(!volume.Muted); UpdateVolumeUI(); } },
                out volBar, out volFill, out volThumb, out volPct);
            volBar.MouseLeftButtonDown += (s, e) => { volBar.CaptureMouse(); SeekVolume(e.GetPosition(volBar).X); e.Handled = true; };
            volBar.MouseMove += (s, e) => { if (volBar.IsMouseCaptured) { SeekVolume(e.GetPosition(volBar).X); e.Handled = true; } };
            volBar.MouseLeftButtonUp += (s, e) => { volBar.ReleaseMouseCapture(); e.Handled = true; };
            volBar.MouseWheel += (s, e) => { if (volume != null && volume.Available) { volume.SetLevel(volume.Level + (e.Delta > 0 ? 0.02f : -0.02f)); UpdateVolumeUI(); } e.Handled = true; };
            volBar.SizeChanged += delegate { UpdateVolumeUI(); };
            mainPage.Children.Add(volRow);

            // ---- Brightness Slider ----
            var sunGlyph = Glyph("\uE706", 16, Brushes.White);
            brightRow = CreateSliderRow(sunGlyph, "屏幕亮度", null, out brightBar, out brightFill, out brightThumb, out brightPct);
            brightBar.MouseLeftButtonDown += (s, e) => { if (!brightnessAvailable) return; brightBar.CaptureMouse(); SeekBrightness(e.GetPosition(brightBar).X); e.Handled = true; };
            brightBar.MouseMove += (s, e) => { if (brightBar.IsMouseCaptured) { SeekBrightness(e.GetPosition(brightBar).X); e.Handled = true; } };
            brightBar.MouseLeftButtonUp += (s, e) => { brightBar.ReleaseMouseCapture(); e.Handled = true; };
            brightBar.MouseWheel += (s, e) => { if (!brightnessAvailable) return; SetBrightness(brightnessVal + (e.Delta > 0 ? 5 : -5)); e.Handled = true; };
            brightBar.SizeChanged += delegate { UpdateBrightnessUI(); };
            mainPage.Children.Add(brightRow);

            // ---- Device Pills Row ----
            var devices = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            devices.ColumnDefinitions.Add(new ColumnDefinition());
            devices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            devices.ColumnDefinitions.Add(new ColumnDefinition());

            var audioPill = CreateDevicePill("音频输出", "点击切换音频输出设备", out audioDevText, ShowAudioDeviceMenu);
            var monitorPill = CreateDevicePill("显示器", "点击打开系统显示设置", out monitorText, delegate { Dismiss(); QuickControlWindow.Open("ms-settings:display"); });
            Grid.SetColumn(audioPill, 0); devices.Children.Add(audioPill);
            Grid.SetColumn(monitorPill, 2); devices.Children.Add(monitorPill);
            mainPage.Children.Add(devices);

            // ---- Bottom Tray Icons Button ----
            var trayBtnGrid = new Grid();
            var dotsIcon = new Border
            {
                Width = 22, Height = 16, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromRgb(165, 173, 182)),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "•••", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = PanelBg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) }
            };
            var trayLabel = Text("系统托盘图标", 13.5, Brushes.White, FontWeights.Medium);
            trayLabel.HorizontalAlignment = HorizontalAlignment.Center;
            trayLabel.VerticalAlignment = VerticalAlignment.Center;
            trayBtnGrid.Children.Add(dotsIcon);
            trayBtnGrid.Children.Add(trayLabel);

            var trayBtn = new Border
            {
                Height = 44, CornerRadius = new CornerRadius(14),
                Background = PillBg, Padding = new Thickness(14, 0, 14, 0),
                Cursor = Cursors.Hand,
                ToolTip = "查看并操作后台系统托盘图标",
                Child = trayBtnGrid
            };
            AttachHover(trayBtn, PillBg, PillHover);
            trayBtn.MouseLeftButtonUp += (s, e) => { OpenTrayAtSameSpot(); e.Handled = true; };
            mainPage.Children.Add(trayBtn);

            pages.Children.Add(mainPage);
            Content = new Border { Padding = new Thickness(16), Background = PanelBg, Child = pages };

            SourceInitialized += delegate
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
                int round = 2; // DWMWCP_ROUND: native Win11 rounded corners + native shadow
                DwmSetWindowAttribute(hwnd, 33, ref round, 4);
                int border = 0x00524B45;
                DwmSetWindowAttribute(hwnd, 34, ref border, 4);
            };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    if ((wifiPage != null && wifiPage.Visibility == Visibility.Visible) || (btPage != null && btPage.Visibility == Visibility.Visible))
                        ShowSubPage(null);
                    else
                        Dismiss();
                    e.Handled = true;
                }
            };
            Deactivated += delegate
            {
                if (!menuOpen && IsVisible && (DateTime.UtcNow - shownAt).TotalMilliseconds > 220) Dismiss();
            };
            Closed += delegate
            {
                WasClosed = true;
                CleanupServices();
            };
        }

        void EnsureServices()
        {
            if (servicesReady) return;
            servicesReady = true;
            volume = new OutputVolume(Dispatcher);
            volume.Changed += UpdateVolumeUI;
            UpdateVolumeUI();

            wifi = new RadioSwitch(Windows.Devices.Radios.RadioKind.WiFi, Dispatcher);
            bluetooth = new RadioSwitch(Windows.Devices.Radios.RadioKind.Bluetooth, Dispatcher);
            wifi.Changed += UpdateWifiUI;
            bluetooth.Changed += UpdateBluetoothUI;
            wifiStartTask = wifi.Start();
            btStartTask = bluetooth.Start();

            try
            {
                Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += OnNetworkChanged;
                netHooked = true;
            }
            catch { }

            WatchBluetooth();
        }

        void CleanupServices()
        {
            if (netHooked) try { Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged -= OnNetworkChanged; } catch { }
            if (volume != null) { volume.Dispose(); volume = null; }
            if (wifi != null) { wifi.Dispose(); wifi = null; }
            if (bluetooth != null) { bluetooth.Dispose(); bluetooth = null; }
            if (btWatchers != null)
                foreach (var w in btWatchers)
                    try { if (w.Status == Windows.Devices.Enumeration.DeviceWatcherStatus.Started || w.Status == Windows.Devices.Enumeration.DeviceWatcherStatus.EnumerationCompleted) w.Stop(); } catch { }
        }

        public void ShowAbove(DockWindow dock, FrameworkElement anchor)
        {
            lastDock = dock;
            lastAnchor = anchor;
            EnsureServices();
            ShowSubPage(null);
            RefreshStatesAsync();
            UpdateVolumeUI();

            var geo = dock != null ? dock.Geometry() : DockPlacement.Provider(null);
            var wa = DockPlacement.WorkDip(geo);
            double w = Width;
            double h = ActualHeight > 10 ? ActualHeight : 418;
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
                else cx = dock.Left + dock.Width / 2;
            }
            Left = Math.Max(wa.Left + 8, Math.Min(wa.Right - w - 8, cx - w / 2));
            Top = Math.Max(wa.Top + 8, bottom - h);
            shownAt = DateTime.UtcNow;
            Show();
            UpdateLayout();
            if (ActualHeight > 10 && Math.Abs(ActualHeight - h) > 1)
                Top = Math.Max(wa.Top + 8, bottom - ActualHeight);
            Activate();
            Focus();
        }

        public void Dismiss()
        {
            if (!IsVisible) return;
            dismissedAt = DateTime.UtcNow;
            Hide();
        }

        void OpenTrayAtSameSpot()
        {
            var geo = lastDock != null ? lastDock.Geometry() : DockPlacement.Provider(null);
            double scale = geo.Scale > 0 ? geo.Scale : 1;
            double w = ActualWidth > 10 ? ActualWidth : Width;
            double h = ActualHeight > 10 ? ActualHeight : 418;
            int centerPxX = (int)Math.Round((Left + w / 2) * scale);
            int bottomPxY = (int)Math.Round((Top + h) * scale);
            var mon = geo.Monitor;
            Dismiss();
            Task.Run(() => TrayAccess.OpenNativeOverflowAt(centerPxX, bottomPxY, mon));
        }

        void RefreshStatesAsync()
        {
            if (SystemBattery.IsPortable())
            {
                var r = SystemBattery.Read();
                batteryText.Text = r.Label;
                batteryText.ToolTip = r.Description;
                batteryText.Visibility = Visibility.Visible;
            }
            else batteryText.Visibility = Visibility.Collapsed;

            try
            {
                object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState", "", 0);
                airplaneOn = Convert.ToInt32(v ?? 0) == 1;
            }
            catch { airplaneOn = false; }
            ApplyTileState(airplaneCard, airplaneCircle, airplaneSub, airplaneOn, airplaneOn ? "已开启" : "已关闭");

            Task.Run(() =>
            {
                string netLabel = "未连接";
                bool isWifi = false;
                string ssid = null;
                bool hs = false;
                try
                {
                    var profiles = Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles();
                    var inet = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                    if (inet != null && inet.GetNetworkConnectivityLevel() != Windows.Networking.Connectivity.NetworkConnectivityLevel.None)
                    {
                        if (inet.IsWlanConnectionProfile)
                        {
                            isWifi = true;
                            try { ssid = inet.WlanConnectionProfileDetails.GetConnectedSsid(); } catch { }
                            netLabel = string.IsNullOrEmpty(ssid) ? "Wi-Fi" : ssid;
                        }
                        else if (inet.NetworkAdapter != null && inet.NetworkAdapter.IanaInterfaceType == 6)
                            netLabel = "以太网";
                        else
                            netLabel = string.IsNullOrEmpty(inet.ProfileName) ? "已连接" : inet.ProfileName;
                        try
                        {
                            var tm = Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager.CreateFromConnectionProfile(inet);
                            if (tm != null) hs = tm.TetheringOperationalState == Windows.Networking.NetworkOperators.TetheringOperationalState.On;
                        }
                        catch { }
                    }
                    if (!isWifi)
                    {
                        foreach (var p in profiles)
                        {
                            if (p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != Windows.Networking.Connectivity.NetworkConnectivityLevel.None)
                            {
                                isWifi = true;
                                try { ssid = p.WlanConnectionProfileDetails.GetConnectedSsid(); } catch { }
                                if (string.IsNullOrEmpty(ssid)) ssid = p.ProfileName;
                                break;
                            }
                        }
                    }
                }
                catch { }
                int bVal;
                bool hasB = BrightnessControl.TryRead(out bVal);
                string mon = BrightnessControl.PrimaryMonitorName();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (WasClosed) return;
                    netPillText.Text = netLabel;
                    wifiConnected = isWifi;
                    wifiSsid = ssid;
                    hotspotOn = hs;
                    ApplyTileState(hotspotCard, hotspotCircle, hotspotSub, hotspotOn, hotspotOn ? "已开启" : "已关闭");
                    UpdateWifiUI();
                    UpdateBluetoothUI();
                    brightnessAvailable = hasB;
                    if (hasB && !brightBar.IsMouseCaptured) brightnessVal = bVal;
                    brightRow.Opacity = hasB ? 1.0 : 0.45;
                    UpdateBrightnessUI();
                    monitorText.Text = mon;
                }));
            });
        }

        void OnNetworkChanged(object sender) { if (IsVisible) Dispatcher.BeginInvoke(new Action(RefreshStatesAsync)); }

        void ShowSubPage(string which)
        {
            if (wifiPage != null) wifiPage.Visibility = Visibility.Collapsed;
            if (btPage != null) btPage.Visibility = Visibility.Collapsed;
            if (which == "wifi")
            {
                if (wifiPage == null)
                {
                    wifiPage = new WifiSubPage(delegate { ShowSubPage(null); }, delegate { Dismiss(); QuickControlWindow.Open("ms-settings:network-wifi"); }, RefreshStatesAsync);
                    pages.Children.Add(wifiPage);
                }
                mainPage.Visibility = Visibility.Collapsed;
                wifiPage.Visibility = Visibility.Visible;
                wifiPage.Reload(true);
            }
            else if (which == "bt")
            {
                if (btPage == null)
                {
                    btPage = new BluetoothSubPage(delegate { ShowSubPage(null); }, delegate { Dismiss(); QuickControlWindow.Open("ms-settings:bluetooth"); });
                    pages.Children.Add(btPage);
                }
                mainPage.Visibility = Visibility.Collapsed;
                btPage.Visibility = Visibility.Visible;
                btPage.Reload();
            }
            else
            {
                mainPage.Visibility = Visibility.Visible;
            }
        }

        async Task ToggleRadio(RadioSwitch sw, Task startTask, TextBlock sub)
        {
            if (sw == null) return;
            if (sw.View == RadioView.Loading && startTask != null)
            {
                sub.Text = "正在读取…";
                try { await Task.WhenAny(startTask, Task.Delay(2500)); } catch { }
            }
            if (sw.View == RadioView.Denied) { sub.Text = "无无线电权限"; return; }
            if (sw.View == RadioView.Missing || sw.View == RadioView.Disabled) { sub.Text = "适配器不可用"; return; }
            sub.Text = "切换中…";
            string err = await sw.Toggle();
            if (err != null) { sub.Text = "切换受限"; return; }
            RefreshStatesAsync();
        }

        async Task ToggleHotspot()
        {
            try
            {
                var inet = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (inet == null) { Dismiss(); QuickControlWindow.Open("ms-settings:network-mobilehotspot"); return; }
                var tm = Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager.CreateFromConnectionProfile(inet);
                if (tm == null) { Dismiss(); QuickControlWindow.Open("ms-settings:network-mobilehotspot"); return; }
                hotspotSub.Text = hotspotOn ? "正在关闭…" : "正在开启…";
                if (tm.TetheringOperationalState == Windows.Networking.NetworkOperators.TetheringOperationalState.On)
                    await tm.StopTetheringAsync().AsTask();
                else
                    await tm.StartTetheringAsync().AsTask();
                RefreshStatesAsync();
            }
            catch
            {
                Dismiss();
                QuickControlWindow.Open("ms-settings:network-mobilehotspot");
            }
        }

        void UpdateWifiUI()
        {
            bool on = wifi != null && wifi.View == RadioView.On;
            string sub = on ? (wifiConnected && !string.IsNullOrEmpty(wifiSsid) ? wifiSsid : "已开启") : (wifi == null || wifi.View == RadioView.Loading ? "读取中…" : "已关闭");
            ApplyTileState(wifiCard, wifiCircle, wifiSub, on, sub);
        }

        void UpdateBluetoothUI()
        {
            bool on = bluetooth != null && bluetooth.View == RadioView.On;
            string sub = on ? (btConnected.Count > 0 ? "已连接 " + btConnected.Count + " 台" : "已开启") : (bluetooth == null || bluetooth.View == RadioView.Loading ? "读取中…" : "已关闭");
            ApplyTileState(btCard, btCircle, btSub, on, sub);
        }

        void WatchBluetooth()
        {
            try
            {
                var classic = Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected);
                var le = Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected);
                btWatchers = new[] { classic, le }.Select(sel =>
                {
                    var w = Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(sel);
                    w.Added += (s, d) => Dispatcher.BeginInvoke(new Action(() => { btConnected.Add(d.Id); UpdateBluetoothUI(); }));
                    w.Removed += (s, d) => Dispatcher.BeginInvoke(new Action(() => { btConnected.Remove(d.Id); UpdateBluetoothUI(); }));
                    w.Updated += (s, d) => { };
                    w.Start();
                    return w;
                }).ToArray();
            }
            catch { }
        }

        void SeekVolume(double x)
        {
            if (volume == null || !volume.Available || volBar.ActualWidth <= 0) return;
            volume.SetLevel((float)(x / volBar.ActualWidth));
            UpdateVolumeUI();
        }

        void UpdateVolumeUI()
        {
            bool ok = volume != null && volume.Available;
            double level = ok ? volume.Level : 0;
            bool muted = ok && volume.Muted;
            volSpeaker.Data = Geometry.Parse("M2,5.5 H5 L9,2 V14 L5,10.5 H2 Z" + (muted ? " M11.5,5.5 L16,10 M16,5.5 L11.5,10" : level <= 0.001 ? "" : level < 0.5 ? " M11.5,5.5 Q13,8 11.5,10.5" : " M11.5,5.5 Q13,8 11.5,10.5 M13.8,3.5 Q16.6,8 13.8,12.5"));
            volPct.Text = ok ? (muted ? "静音" : QuickLogic.Percent(level)) : "—";
            audioDevText.Text = ok ? (volume.DeviceName ?? "默认输出设备") : "无输出设备";
            audioDevText.ToolTip = ok ? volume.DeviceName : "无可用输出设备";
            PositionSlider(volBar, volFill, volThumb, level, muted ? 0.35 : 1.0);
        }

        void SeekBrightness(double x)
        {
            if (!brightnessAvailable || brightBar.ActualWidth <= 0) return;
            int pct = (int)Math.Round(Math.Max(0, Math.Min(1, x / brightBar.ActualWidth)) * 100);
            SetBrightness(pct);
        }

        void SetBrightness(int pct)
        {
            brightnessVal = Math.Max(0, Math.Min(100, pct));
            UpdateBrightnessUI();
            BrightnessControl.SetAsync(brightnessVal);
        }

        void UpdateBrightnessUI()
        {
            brightPct.Text = brightnessAvailable ? brightnessVal + "%" : "—";
            PositionSlider(brightBar, brightFill, brightThumb, brightnessAvailable ? brightnessVal / 100.0 : 0, 1.0);
        }

        static void PositionSlider(Grid bar, Border fill, Border thumb, double ratio, double fillOpacity)
        {
            double w = Math.Max(0, bar.ActualWidth);
            ratio = Math.Max(0, Math.Min(1, ratio));
            fill.Width = w * ratio;
            fill.Opacity = fillOpacity;
            thumb.Margin = new Thickness(Math.Max(0, Math.Min(w - 18, w * ratio - 9)), 0, 0, 0);
        }

        void ShowAudioDeviceMenu()
        {
            if (volume == null) return;
            var menu = new ContextMenu();
            foreach (var d in volume.Outputs())
            {
                string id = d.Key;
                var item = new MenuItem { Header = d.Value, IsChecked = id == volume.DeviceId };
                item.Click += delegate { if (!CoreAudio.SetDefault(id)) QuickControlWindow.Open("ms-settings:sound"); };
                menu.Items.Add(item);
            }
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var s = new MenuItem { Header = "声音设置…" };
            s.Click += delegate { Dismiss(); QuickControlWindow.Open("ms-settings:sound"); };
            menu.Items.Add(s);
            menuOpen = true;
            menu.Closed += delegate { menuOpen = false; };
            menu.PlacementTarget = audioDevText;
            menu.IsOpen = true;
        }

        Border CreateToggleTile(string glyph, string title, bool hasChevron, out Border circle, out TextBlock sub, Action onToggle, Action onChevron)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            if (hasChevron)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            }

            var left = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(12, 0, 6, 0) };
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            left.ColumnDefinitions.Add(new ColumnDefinition());

            circle = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(19),
                Background = CircleOffBg, VerticalAlignment = VerticalAlignment.Center,
                Child = Glyph(glyph, 16, Brushes.White)
            };
            left.Children.Add(circle);

            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0) };
            txt.Children.Add(Text(title, 13.5, Brushes.White, FontWeights.SemiBold));
            sub = Text("已关闭", 11.5, SubTextBrush, FontWeights.Normal);
            sub.Margin = new Thickness(0, 2, 0, 0);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            txt.Children.Add(sub);
            Grid.SetColumn(txt, 1);
            left.Children.Add(txt);
            left.MouseLeftButtonUp += (s, e) => { if (onToggle != null) onToggle(); e.Handled = true; };
            g.Children.Add(left);

            if (hasChevron)
            {
                var div = new Border { Background = DividerBrush, Margin = new Thickness(0, 12, 0, 12) };
                Grid.SetColumn(div, 1);
                g.Children.Add(div);

                var chev = new Border
                {
                    Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    CornerRadius = new CornerRadius(0, 18, 18, 0),
                    Child = Glyph("\uE76C", 11, Brushes.White)
                };
                chev.MouseLeftButtonUp += (s, e) => { if (onChevron != null) onChevron(); e.Handled = true; };
                Grid.SetColumn(chev, 2);
                g.Children.Add(chev);
            }

            var card = new Border
            {
                Height = 76, CornerRadius = new CornerRadius(18),
                Background = CardOffBg, BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
                Tag = false,
                Child = g
            };
            card.MouseEnter += delegate { card.Background = (bool)card.Tag ? CardOnHover : CardOffHover; };
            card.MouseLeave += delegate { card.Background = (bool)card.Tag ? CardOnBg : CardOffBg; };
            return card;
        }

        static void ApplyTileState(Border card, Border circle, TextBlock sub, bool on, string text)
        {
            card.Tag = on;
            card.Background = on ? (card.IsMouseOver ? CardOnHover : CardOnBg) : (card.IsMouseOver ? CardOffHover : CardOffBg);
            circle.Background = on ? CircleOnBg : CircleOffBg;
            sub.Text = text;
            sub.Foreground = on ? SubOnBrush : SubTextBrush;
        }

        Border CreateSliderRow(UIElement icon, string iconTip, Action iconClick, out Grid bar, out Border fill, out Border thumb, out TextBlock pct)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

            var iconWrap = new Border { Background = Brushes.Transparent, Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Cursor = iconClick != null ? Cursors.Hand : Cursors.Arrow, ToolTip = iconTip, Child = icon };
            if (iconClick != null) iconWrap.MouseLeftButtonUp += (s, e) => { iconClick(); e.Handled = true; };
            g.Children.Add(iconWrap);

            bar = new Grid { Height = 28, Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = TrackBg });
            fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = AccentTeal, HorizontalAlignment = HorizontalAlignment.Left };
            thumb = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = Brushes.White, BorderBrush = ThumbBorder, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            bar.Children.Add(fill);
            bar.Children.Add(thumb);
            Grid.SetColumn(bar, 1);
            g.Children.Add(bar);

            pct = Text("—", 13, new SolidColorBrush(Color.FromRgb(220, 226, 232)), FontWeights.Medium);
            pct.HorizontalAlignment = HorizontalAlignment.Right;
            pct.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pct, 2);
            g.Children.Add(pct);

            return new Border
            {
                Height = 46, CornerRadius = new CornerRadius(16),
                Background = PillBg, Padding = new Thickness(12, 0, 14, 0),
                Margin = new Thickness(0, 0, 0, 10),
                Child = g
            };
        }

        Border CreateDevicePill(string initial, string tip, out TextBlock label, Action click)
        {
            label = Text(initial, 12.5, new SolidColorBrush(Color.FromRgb(226, 232, 238)), FontWeights.Normal);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            var b = new Border
            {
                Height = 40, CornerRadius = new CornerRadius(14),
                Background = PillBg, Padding = new Thickness(12, 0, 12, 0),
                Cursor = Cursors.Hand, ToolTip = tip,
                Child = label
            };
            AttachHover(b, PillBg, PillHover);
            b.MouseLeftButtonUp += (s, e) => { if (click != null) click(); e.Handled = true; };
            return b;
        }

        static void AttachHover(Border b, Brush normal, Brush hover)
        {
            b.MouseEnter += delegate { b.Background = hover; };
            b.MouseLeave += delegate { b.Background = normal; };
        }

        static TextBlock Text(string s, double size, Brush fg, FontWeight w)
        {
            return new TextBlock { Text = s, FontSize = size, Foreground = fg, FontWeight = w, FontFamily = new FontFamily("Microsoft YaHei UI") };
        }

        static TextBlock Glyph(string g, double size, Brush fg)
        {
            return new TextBlock { Text = g, FontFamily = new FontFamily(MenuTheme.IconFont), FontSize = size, Foreground = fg, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }
}
