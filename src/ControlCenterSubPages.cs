using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClearDesk
{
    internal sealed class WifiNetInfo
    {
        public string Ssid;
        public string ProfileName;
        public int Signal;
        public bool Connected;
        public bool HasProfile;
        public bool Secured;
        public uint AuthAlgo;
        public uint CipherAlgo;
    }

    internal static class NativeWlan
    {
        [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);
        [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr memory);
        [DllImport("wlanapi.dll")] static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);
        [DllImport("wlanapi.dll")] static extern uint WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, IntPtr reserved, out IntPtr networkList);
        [DllImport("wlanapi.dll")] static extern uint WlanScan(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr dot11Ssid, IntPtr ieData, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern uint WlanDisconnect(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern uint WlanConnect(IntPtr clientHandle, ref Guid interfaceGuid, ref WLAN_CONNECTION_PARAMETERS parameters, IntPtr reserved);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern uint WlanSetProfile(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, string profileXml, string allUserProfileSecurity, bool overwrite, IntPtr reserved, out uint reasonCode);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WLAN_INTERFACE_INFO
        {
            public Guid InterfaceGuid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DOT11_SSID
        {
            public uint Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Bytes;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WLAN_AVAILABLE_NETWORK
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProfileName;
            public DOT11_SSID Dot11Ssid;
            public uint Dot11BssType;
            public uint NumberOfBssids;
            [MarshalAs(UnmanagedType.Bool)] public bool NetworkConnectable;
            public uint NotConnectableReason;
            public uint NumberOfPhyTypes;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public uint[] Dot11PhyTypes;
            [MarshalAs(UnmanagedType.Bool)] public bool MorePhyTypes;
            public uint SignalQuality;
            [MarshalAs(UnmanagedType.Bool)] public bool SecurityEnabled;
            public uint DefaultAuthAlgorithm;
            public uint DefaultCipherAlgorithm;
            public uint Flags;
            public uint Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WLAN_CONNECTION_PARAMETERS
        {
            public int ConnectionMode;      // 0 = wlan_connection_mode_profile
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Dot11Ssid;
            public IntPtr DesiredBssidList;
            public int Dot11BssType;        // 1 = infrastructure
            public uint Flags;
        }

        const uint WLAN_AVAILABLE_NETWORK_CONNECTED = 0x00000001;
        const uint WLAN_AVAILABLE_NETWORK_HAS_PROFILE = 0x00000002;

        static bool TryFirstInterface(out IntPtr handle, out Guid guid)
        {
            handle = IntPtr.Zero;
            guid = Guid.Empty;
            uint neg;
            if (WlanOpenHandle(2, IntPtr.Zero, out neg, out handle) != 0 || handle == IntPtr.Zero) return false;
            IntPtr listPtr;
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out listPtr) != 0 || listPtr == IntPtr.Zero)
            {
                WlanCloseHandle(handle, IntPtr.Zero);
                handle = IntPtr.Zero;
                return false;
            }
            try
            {
                int count = Marshal.ReadInt32(listPtr, 0);
                if (count <= 0)
                {
                    WlanCloseHandle(handle, IntPtr.Zero);
                    handle = IntPtr.Zero;
                    return false;
                }
                var info = (WLAN_INTERFACE_INFO)Marshal.PtrToStructure(IntPtr.Add(listPtr, 8), typeof(WLAN_INTERFACE_INFO));
                guid = info.InterfaceGuid;
                return true;
            }
            finally { WlanFreeMemory(listPtr); }
        }

        internal static void TriggerScan()
        {
            IntPtr h; Guid g;
            if (!TryFirstInterface(out h, out g)) return;
            try { WlanScan(h, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        internal static List<WifiNetInfo> ListNetworks()
        {
            var result = new List<WifiNetInfo>();
            IntPtr h; Guid g;
            if (!TryFirstInterface(out h, out g)) return result;
            try
            {
                IntPtr netPtr;
                if (WlanGetAvailableNetworkList(h, ref g, 0, IntPtr.Zero, out netPtr) != 0 || netPtr == IntPtr.Zero)
                    return result;
                try
                {
                    int count = Marshal.ReadInt32(netPtr, 0);
                    int itemSize = Marshal.SizeOf(typeof(WLAN_AVAILABLE_NETWORK));
                    var map = new Dictionary<string, WifiNetInfo>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < count; i++)
                    {
                        var item = (WLAN_AVAILABLE_NETWORK)Marshal.PtrToStructure(IntPtr.Add(netPtr, 8 + i * itemSize), typeof(WLAN_AVAILABLE_NETWORK));
                        if (item.Dot11Ssid.Length == 0 || item.Dot11Ssid.Bytes == null) continue;
                        int len = (int)Math.Min(item.Dot11Ssid.Length, (uint)item.Dot11Ssid.Bytes.Length);
                        string ssid = Encoding.UTF8.GetString(item.Dot11Ssid.Bytes, 0, len).Trim();
                        if (ssid.Length == 0) continue;
                        bool connected = (item.Flags & WLAN_AVAILABLE_NETWORK_CONNECTED) != 0;
                        bool hasProfile = (item.Flags & WLAN_AVAILABLE_NETWORK_HAS_PROFILE) != 0 || !string.IsNullOrEmpty(item.ProfileName);
                        WifiNetInfo existing;
                        if (map.TryGetValue(ssid, out existing))
                        {
                            if (connected) existing.Connected = true;
                            if (hasProfile && !existing.HasProfile) { existing.HasProfile = true; existing.ProfileName = item.ProfileName; }
                            if ((int)item.SignalQuality > existing.Signal) existing.Signal = (int)item.SignalQuality;
                        }
                        else
                        {
                            map[ssid] = new WifiNetInfo
                            {
                                Ssid = ssid,
                                ProfileName = item.ProfileName ?? "",
                                Signal = (int)item.SignalQuality,
                                Connected = connected,
                                HasProfile = hasProfile,
                                Secured = item.SecurityEnabled,
                                AuthAlgo = item.DefaultAuthAlgorithm,
                                CipherAlgo = item.DefaultCipherAlgorithm
                            };
                        }
                    }
                    result = map.Values
                        .OrderByDescending(n => n.Connected)
                        .ThenByDescending(n => n.HasProfile)
                        .ThenByDescending(n => n.Signal)
                        .ToList();
                }
                finally { WlanFreeMemory(netPtr); }
            }
            catch (Exception e) { Program.Log(e); }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            return result;
        }

        internal static bool Disconnect()
        {
            IntPtr h; Guid g;
            if (!TryFirstInterface(out h, out g)) return false;
            try { return WlanDisconnect(h, ref g, IntPtr.Zero) == 0; }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        internal static bool ConnectProfile(string profileName)
        {
            if (string.IsNullOrEmpty(profileName)) return false;
            IntPtr h; Guid g;
            if (!TryFirstInterface(out h, out g)) return false;
            try
            {
                var p = new WLAN_CONNECTION_PARAMETERS { ConnectionMode = 0, Profile = profileName, Dot11BssType = 1, Flags = 0 };
                return WlanConnect(h, ref g, ref p, IntPtr.Zero) == 0;
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        internal static bool ConnectNew(WifiNetInfo net, string password, out string error)
        {
            error = null;
            if (net == null || string.IsNullOrEmpty(net.Ssid)) { error = "无效网络"; return false; }
            IntPtr h; Guid g;
            if (!TryFirstInterface(out h, out g)) { error = "未找到 WLAN 适配器"; return false; }
            try
            {
                string ssidEsc = SecurityElement.Escape(net.Ssid);
                string hex = BitConverter.ToString(Encoding.UTF8.GetBytes(net.Ssid)).Replace("-", "");
                string xml;
                if (!net.Secured)
                {
                    xml = "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">" +
                          "<name>" + ssidEsc + "</name><SSIDConfig><SSID><hex>" + hex + "</hex><name>" + ssidEsc + "</name></SSID></SSIDConfig>" +
                          "<connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security><authEncryption>" +
                          "<authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption></security></MSM></WLANProfile>";
                }
                else
                {
                    string auth = net.AuthAlgo == 9 ? "WPA3SAE" : "WPA2PSK";
                    string enc = "AES";
                    string pwdEsc = SecurityElement.Escape(password ?? "");
                    xml = "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">" +
                          "<name>" + ssidEsc + "</name><SSIDConfig><SSID><hex>" + hex + "</hex><name>" + ssidEsc + "</name></SSID></SSIDConfig>" +
                          "<connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security><authEncryption>" +
                          "<authentication>" + auth + "</authentication><encryption>" + enc + "</encryption><useOneX>false</useOneX></authEncryption>" +
                          "<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>" + pwdEsc + "</keyMaterial></sharedKey></security></MSM></WLANProfile>";
                }
                uint reason;
                uint rc = WlanSetProfile(h, ref g, 0, xml, null, true, IntPtr.Zero, out reason);
                if (rc != 0)
                {
                    error = "密码或加密方式不匹配（错误 " + rc + "）";
                    return false;
                }
                var p = new WLAN_CONNECTION_PARAMETERS { ConnectionMode = 0, Profile = net.Ssid, Dot11BssType = 1, Flags = 0 };
                rc = WlanConnect(h, ref g, ref p, IntPtr.Zero);
                if (rc != 0) { error = "连接失败（错误 " + rc + "）"; return false; }
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }
    }

    internal sealed class WifiSubPage : Grid
    {
        static readonly Brush RowBg = new SolidColorBrush(Color.FromRgb(40, 44, 49));
        static readonly Brush RowHover = new SolidColorBrush(Color.FromRgb(52, 57, 64));
        static readonly Brush RowConn = new SolidColorBrush(Color.FromRgb(24, 98, 111));
        static readonly Brush SubFg = new SolidColorBrush(Color.FromRgb(180, 189, 198));
        static readonly Brush AccentBtn = new SolidColorBrush(Color.FromRgb(31, 122, 138));

        readonly StackPanel list = new StackPanel();
        readonly TextBlock statusText;
        readonly Action onChanged;
        string expandedSsid;

        internal WifiSubPage(Action back, Action openSettings, Action changed)
        {
            onChanged = changed;
            Height = 382;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var backBtn = MakeIconBtn("\uE72B", "返回控制中心", back);
            DockPanel.SetDock(backBtn, Dock.Left);
            head.Children.Add(backBtn);
            var refreshBtn = MakeIconBtn("\uE72C", "刷新附近 Wi-Fi", delegate { Reload(true); });
            DockPanel.SetDock(refreshBtn, Dock.Right);
            head.Children.Add(refreshBtn);
            var title = new TextBlock { Text = "Wi-Fi 网络", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontFamily = new FontFamily("Microsoft YaHei UI"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            head.Children.Add(title);
            Children.Add(head);

            statusText = new TextBlock { Text = "正在扫描附近网络…", FontSize = 12, Foreground = SubFg, FontFamily = new FontFamily("Microsoft YaHei UI"), Margin = new Thickness(4, 8, 4, 8) };
            var host = new StackPanel();
            host.Children.Add(statusText);
            host.Children.Add(list);
            var scroll = new ScrollViewer { Content = host, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            Grid.SetRow(scroll, 1);
            Children.Add(scroll);

            var footer = new TextBlock { Text = "打开更多 Wi-Fi 设置", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(120, 195, 212)), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), FontFamily = new FontFamily("Microsoft YaHei UI") };
            footer.MouseLeftButtonUp += (s, e) => { openSettings(); e.Handled = true; };
            Grid.SetRow(footer, 2);
            Children.Add(footer);
        }

        internal void Reload(bool triggerScan)
        {
            statusText.Text = triggerScan ? "正在刷新附近网络…" : "正在读取网络列表…";
            statusText.Visibility = Visibility.Visible;
            Task.Run(() =>
            {
                if (triggerScan) NativeWlan.TriggerScan();
                var nets = NativeWlan.ListNetworks();
                Dispatcher.BeginInvoke(new Action(() => Render(nets)));
            });
        }

        void Render(List<WifiNetInfo> nets)
        {
            list.Children.Clear();
            if (nets == null || nets.Count == 0)
            {
                statusText.Text = "未发现可用 Wi-Fi（请确认 Wi-Fi 开关已开启）";
                statusText.Visibility = Visibility.Visible;
                return;
            }
            statusText.Visibility = Visibility.Collapsed;
            foreach (var net in nets)
                list.Children.Add(BuildRow(net));
        }

        Border BuildRow(WifiNetInfo net)
        {
            var outer = new StackPanel();
            var top = new Grid { Height = 46 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            int bars = net.Signal >= 80 ? 5 : net.Signal >= 60 ? 4 : net.Signal >= 40 ? 3 : net.Signal >= 20 ? 2 : 1;
            var icon = new TextBlock { Text = QuickLogic.WifiGlyph(true, bars), FontFamily = new FontFamily(MenuTheme.IconFont), FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            top.Children.Add(icon);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
            var name = new TextBlock { Text = net.Ssid, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontFamily = new FontFamily("Microsoft YaHei UI"), TextTrimming = TextTrimming.CharacterEllipsis };
            string subStr = (net.Connected ? "已连接" : net.HasProfile ? "已保存" : net.Secured ? "需要密码" : "开放网络") + " · " + net.Signal + "%";
            var sub = new TextBlock { Text = subStr, FontSize = 11, Foreground = net.Connected ? new SolidColorBrush(Color.FromRgb(215, 240, 244)) : SubFg, FontFamily = new FontFamily("Microsoft YaHei UI"), Margin = new Thickness(0, 1, 0, 0) };
            info.Children.Add(name);
            info.Children.Add(sub);
            Grid.SetColumn(info, 1);
            top.Children.Add(info);

            var actionBtn = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Background = net.Connected ? new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)) : AccentBtn,
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = net.Connected ? "断开" : "连接", FontSize = 11.5, Foreground = Brushes.White, FontFamily = new FontFamily("Microsoft YaHei UI") }
            };
            actionBtn.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (net.Connected)
                {
                    sub.Text = "正在断开…";
                    Task.Run(() => { NativeWlan.Disconnect(); System.Threading.Thread.Sleep(500); }).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { Reload(false); onChanged(); })));
                }
                else if (net.HasProfile && !string.IsNullOrEmpty(net.ProfileName))
                {
                    sub.Text = "正在连接…";
                    Task.Run(() => { NativeWlan.ConnectProfile(net.ProfileName); System.Threading.Thread.Sleep(900); }).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { Reload(false); onChanged(); })));
                }
                else if (!net.Secured)
                {
                    sub.Text = "正在连接…";
                    Task.Run(() => { string err; NativeWlan.ConnectNew(net, "", out err); System.Threading.Thread.Sleep(900); }).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { Reload(false); onChanged(); })));
                }
                else
                {
                    expandedSsid = expandedSsid == net.Ssid ? null : net.Ssid;
                    Reload(false);
                }
            };
            Grid.SetColumn(actionBtn, 2);
            top.Children.Add(actionBtn);
            outer.Children.Add(top);

            if (expandedSsid == net.Ssid && !net.Connected && net.Secured && !net.HasProfile)
            {
                var pwdGrid = new Grid { Margin = new Thickness(6, 2, 0, 8) };
                pwdGrid.ColumnDefinitions.Add(new ColumnDefinition());
                pwdGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var pwd = new PasswordBox { Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(26, 29, 33)), Foreground = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), BorderThickness = new Thickness(1) };
                var errTxt = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(255, 140, 140)), Margin = new Thickness(6, 0, 0, 6), Visibility = Visibility.Collapsed };
                Action doJoin = () =>
                {
                    string pass = pwd.Password;
                    sub.Text = "正在连接…";
                    Task.Run(() =>
                    {
                        string err;
                        bool ok = NativeWlan.ConnectNew(net, pass, out err);
                        if (ok) System.Threading.Thread.Sleep(1000);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!ok && err != null) { errTxt.Text = err; errTxt.Visibility = Visibility.Visible; sub.Text = "连接失败"; }
                            else { expandedSsid = null; Reload(false); onChanged(); }
                        }));
                    });
                };
                pwd.KeyDown += (s, e) => { if (e.Key == Key.Enter) { doJoin(); e.Handled = true; } };
                var okBtn = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(6, 0, 0, 0), Background = AccentBtn, Cursor = Cursors.Hand, Child = new TextBlock { Text = "加入", FontSize = 11.5, Foreground = Brushes.White } };
                okBtn.MouseLeftButtonUp += (s, e) => { doJoin(); e.Handled = true; };
                pwdGrid.Children.Add(pwd);
                Grid.SetColumn(okBtn, 1); pwdGrid.Children.Add(okBtn);
                outer.Children.Add(pwdGrid);
                outer.Children.Add(errTxt);
                pwd.Loaded += delegate { pwd.Focus(); };
            }

            var row = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = net.Connected ? RowConn : RowBg,
                Padding = new Thickness(8, 2, 10, 2),
                Margin = new Thickness(0, 0, 0, 6),
                Child = outer
            };
            if (!net.Connected)
            {
                row.MouseEnter += delegate { row.Background = RowHover; };
                row.MouseLeave += delegate { row.Background = RowBg; };
            }
            return row;
        }

        static Border MakeIconBtn(string glyph, string tip, Action click)
        {
            var b = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(10),
                Background = RowBg, Cursor = Cursors.Hand, ToolTip = tip,
                Child = new TextBlock { Text = glyph, FontFamily = new FontFamily(MenuTheme.IconFont), FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            b.MouseEnter += delegate { b.Background = RowHover; };
            b.MouseLeave += delegate { b.Background = RowBg; };
            b.MouseLeftButtonUp += (s, e) => { click(); e.Handled = true; };
            return b;
        }
    }

    internal sealed class BluetoothSubPage : Grid
    {
        static readonly Brush RowBg = new SolidColorBrush(Color.FromRgb(40, 44, 49));
        static readonly Brush RowHover = new SolidColorBrush(Color.FromRgb(52, 57, 64));
        static readonly Brush RowConn = new SolidColorBrush(Color.FromRgb(24, 98, 111));
        static readonly Brush SubFg = new SolidColorBrush(Color.FromRgb(180, 189, 198));

        readonly StackPanel list = new StackPanel();
        readonly TextBlock statusText;

        internal BluetoothSubPage(Action back, Action openSettings)
        {
            Height = 382;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var backBtn = MakeIconBtn("\uE72B", "返回控制中心", back);
            DockPanel.SetDock(backBtn, Dock.Left);
            head.Children.Add(backBtn);
            var refreshBtn = MakeIconBtn("\uE72C", "刷新蓝牙设备", delegate { Reload(); });
            DockPanel.SetDock(refreshBtn, Dock.Right);
            head.Children.Add(refreshBtn);
            var title = new TextBlock { Text = "蓝牙设备", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontFamily = new FontFamily("Microsoft YaHei UI"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            head.Children.Add(title);
            Children.Add(head);

            statusText = new TextBlock { Text = "正在读取已配对蓝牙设备…", FontSize = 12, Foreground = SubFg, FontFamily = new FontFamily("Microsoft YaHei UI"), Margin = new Thickness(4, 8, 4, 8) };
            var host = new StackPanel();
            host.Children.Add(statusText);
            host.Children.Add(list);
            var scroll = new ScrollViewer { Content = host, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            Grid.SetRow(scroll, 1);
            Children.Add(scroll);

            var footer = new TextBlock { Text = "添加新设备 / 打开系统蓝牙设置", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(120, 195, 212)), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), FontFamily = new FontFamily("Microsoft YaHei UI") };
            footer.MouseLeftButtonUp += (s, e) => { openSettings(); e.Handled = true; };
            Grid.SetRow(footer, 2);
            Children.Add(footer);
        }

        internal void Reload()
        {
            statusText.Text = "正在读取已配对蓝牙设备…";
            statusText.Visibility = Visibility.Visible;
            Task.Run(async () =>
            {
                var items = new List<Tuple<string, bool>>();
                try
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var selectors = new[]
                    {
                        Tuple.Create(Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected), true),
                        Tuple.Create(Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected), true),
                        Tuple.Create(Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromPairingState(true), false),
                        Tuple.Create(Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), false)
                    };
                    foreach (var sel in selectors)
                    {
                        var devs = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(sel.Item1).AsTask();
                        foreach (var d in devs)
                        {
                            string n = (d.Name ?? "").Trim();
                            if (n.Length == 0 || !seen.Add(n)) continue;
                            items.Add(Tuple.Create(n, sel.Item2));
                        }
                    }
                }
                catch (Exception e) { Program.Log(e); }
                Dispatcher.BeginInvoke(new Action(() => Render(items)));
            });
        }

        void Render(List<Tuple<string, bool>> items)
        {
            list.Children.Clear();
            if (items == null || items.Count == 0)
            {
                statusText.Text = "暂无已配对蓝牙设备";
                statusText.Visibility = Visibility.Visible;
                return;
            }
            statusText.Visibility = Visibility.Collapsed;
            foreach (var it in items.OrderByDescending(x => x.Item2).ThenBy(x => x.Item1))
            {
                var g = new Grid { Height = 44 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(new TextBlock { Text = "\uE702", FontFamily = new FontFamily(MenuTheme.IconFont), FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
                var name = new TextBlock { Text = it.Item1, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontFamily = new FontFamily("Microsoft YaHei UI"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(name, 1); g.Children.Add(name);
                var badge = new TextBlock { Text = it.Item2 ? "已连接" : "已配对", FontSize = 11.5, Foreground = it.Item2 ? new SolidColorBrush(Color.FromRgb(215, 240, 244)) : SubFg, FontFamily = new FontFamily("Microsoft YaHei UI"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(badge, 2); g.Children.Add(badge);
                list.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = it.Item2 ? RowConn : RowBg, Padding = new Thickness(8, 2, 12, 2), Margin = new Thickness(0, 0, 0, 6), Child = g });
            }
        }

        static Border MakeIconBtn(string glyph, string tip, Action click)
        {
            var b = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(10),
                Background = RowBg, Cursor = Cursors.Hand, ToolTip = tip,
                Child = new TextBlock { Text = glyph, FontFamily = new FontFamily(MenuTheme.IconFont), FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            b.MouseEnter += delegate { b.Background = RowHover; };
            b.MouseLeave += delegate { b.Background = RowBg; };
            b.MouseLeftButtonUp += (s, e) => { click(); e.Handled = true; };
            return b;
        }
    }
}
