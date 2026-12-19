<div align="center">

<p><img src="assets/ClearDesk.png" width="120" alt="ClearDesk Plus 图标"></p>

# ClearDesk Plus · Windows 桌面智能整理与增强 Dock

**基于 C# + WPF + .NET Framework 4.8 + Win32/WinRT 的桌面效率重构增强版**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20x64-0078D6?logo=windows11&logoColor=white)](#快速安装与构建)
[![Stack](https://img.shields.io/badge/Stack-C%23%20%7C%20WPF%20%7C%20.NET%204.8-512BD4?logo=dotnet&logoColor=white)](#技术架构与核心工程实现)
[![Build](https://img.shields.io/badge/Build-Roslyn%20Deterministic%20%2B%20Self%20Test-10B981)](#开发构建与自动化测试)
[![License](https://img.shields.io/badge/License-MIT-F59E0B)](LICENSE)

> 基于开源项目 [visual-life/ClearDesk](https://github.com/visual-life/ClearDesk)（v2.4.3，MIT License）深度增强（修改 20 个核心源码文件、新增 7 个独立模块与测试文件，累计 `+5,731 / -92` 行代码与测试）。
>
> 配套灵动岛：👉 **[Wisland Plus](https://github.com/knight9lin/wisland-plus)** ｜ 套装总览：👉 **[WinDesk-Suite](https://github.com/knight9lin/WinDesk-Suite)**

</div>

<p align="center"><img src="docs/images/desktop-showcase.jpg" width="880" alt="ClearDesk Plus 实机桌面效果：毛玻璃时钟、性能监控、折叠软件/文件收纳格与底部清透玻璃 Dock"></p>
<p align="center"><em>Windows 11 实机桌面效果：左右毛玻璃时钟/性能组件 + 折叠式「桌面软件 / 桌面文件」智能收纳栏 + 底部清透玻璃 Dock（搭配顶部 Wisland Plus 灵动岛）</em></p>

<p align="center"><img src="docs/images/overview.gif" width="880" alt="ClearDesk 桌面总览"></p>

---

## 相比原版 2.4.3 的核心增强与工程亮点

### 1. 无侵入式智能软件自动分类文件夹（`AppCategorizer.cs`）
- **零改动真实桌面文件**：不移动、不重命名用户桌面上的任何快捷方式或原文件，避免触发 UAC 权限弹窗或破坏游戏/软件更新器。
- **多维度自动归类引擎**：在 [src/AppCategorizer.cs](src/AppCategorizer.cs) 中融合解析快捷方式名称、`.lnk` 目标安装路径目录特征（如 `JetBrains`、`National Instruments`、`Steam\steamapps`、`Autodesk` 等）以及 `.url` 启动协议（`steam://rungameid/`、`com.epicgames.launcher://`、`uplay://`、`wegame://` 等），自动归入 8 大内置类别：
  - `开发与工程` · `游戏与娱乐` · `社交与办公` · `影音与创作` · `浏览与网络` · `系统与工具` · `其他软件` · `文件与资料`
- **同名 `.lnk` / `.url` 自动去重**：同一软件同时存在 `.lnk` 与 `.url` 时自动去重并优先保留高清 `.lnk` 图标；结合文件 `mtime` 缓存机制避免重复 IO 解析。
- **完整交互闭环**：在桌面收纳格（[OrganizerWindow.cs](src/OrganizerWindow.cs)）中离屏合成 **2×2 微缩应用图标毛玻璃文件夹**，支持文件夹下钻/返回导航、右键手动调整分类、**一键重新扫描分类**、按类拆分收纳格；在启动台（[DockAndLaunchpad.cs](src/DockAndLaunchpad.cs)）顶部接入**类别筛选胶囊栏**。

### 2. 实时捕获「新增与下载」智能收件箱（`RecentCaptureService.cs`）
- **双源实时监听**：通过 [src/RecentCaptureService.cs](src/RecentCaptureService.cs) 并发监听用户桌面、公共桌面与 Windows Known Folder「下载」目录（通过 `SHGetKnownFolderPath` 自动适配迁移至非系统盘的下载目录），新增快捷方式、文件或下载完成后自动按最新时间倒序汇入顶置毛玻璃文件夹 **「新增与下载」**（右上角绿点提示），零文件移动。
- **精准降噪与容错**：桌面扫描仅依据文件创建时间与实时监听捕获时间，避免软件自动更新改写旧快捷方式 `LastWriteTime` 造成误抓；自动过滤 Chrome / Edge / UC / 迅雷 / Aria2 / 百度网盘等 15+ 类未完成下载临时文件（`.crdownload`、`.ucdownloading`、`.part`、`.td.cfg`、`.aria2` 等），下载完成重命名后 350ms 防抖入列，并在 1.2s 后自动补刷新建图标缓存防止白板图标。
- **灵活整理闭环**：支持 1 / 3 / 7 / 30 天保留窗口配置、一键清空列表（不删原文件）、重新扫描、右键「打开所在文件夹」定位原文件以及单独拆出为独立桌面收纳格；同时在设置页「桌面收纳」中提供实时开关。

### 3. 桌面图标直拖归类与弹簧交互（`FluidGrid.cs` · `OrganizerWindow.cs` · `DockAndLaunchpad.cs`）
- **无侵入直拖归类**：支持从 Windows 桌面或资源管理器单选/多选图标，直接拖入毛玻璃收纳格中的指定 2×2 分类文件夹、已打开的分类视图、独立分类收纳格或启动台类别胶囊；外部 `FileDrop` 强制采用 `Link / Copy` 协议，绝不返回 `Move`，彻底杜绝系统误删或挪动原文件。
- **直观视觉与弹簧导航**：悬停目标文件夹时自动放大并高亮荧光毛玻璃描边，框底实时显示目标分类提示条；**折叠态收纳格**在拖拽悬停 380ms 后自动弹簧展开，未放下即离开则自动还原折叠；点进某分类后拖动内部图标悬停左上角 `← 返回` 按钮 320ms 自动退回全部分类视图，轻松跨分类重排。
- **跨框与收件箱联动**：支持在不同收纳格间互拖归类；将任意项目拖入具体软件分类后自动同步移出「新增与下载」收件箱，并兼容将绿色软件文件夹或脚本直接拖入指定分类保留。

### 4. 进程隔离防强杀任务栏自愈架构（`TaskbarRecoveryHost.cs`）
- **根因定位**：原版崩溃守护采用同名子进程（`ClearDesk.exe --guard`），在任务管理器点击“结束任务”或强杀进程树时会被一并终止；且原 `TopTaskbar.Restore()` 未重新置顶 Win11 Xaml Island 任务栏帧，也未广播工作区更新消息。
- **彻底修复**：新增独立守护程序 [scripts/TaskbarRecoveryHost.cs](scripts/TaskbarRecoveryHost.cs)（由 [build.ps1](build.ps1) 编译为独立 `TaskbarRecoveryHost.exe`），实现父子进程隔离与状态快照持久化。即使主进程异常崩溃或被强杀，守护进程也能瞬间还原原生任务栏、刷新 Windows 11 Xaml Island 层级并广播 `WM_SETTINGCHANGE(SPI_SETWORKAREA)`，确保工作区与最大化窗口边界立即恢复正常。

### 5. 零延迟开机自启与后台异步初始化
- 重构 [src/StartupManager.cs](src/StartupManager.cs) 与主程序初始化流程：接入**零延迟登录计划任务**，将非关键组件扫描与状态同步移至后台异步流水线，显著缩短开机登录后的白屏/等待耗时。

### 6. 快捷控制中心、Dock 多窗口切换与全屏状态栏协同
- **快捷控制中心与系统子页**（[ControlCenterPopup.cs](src/ControlCenterPopup.cs) · [ControlCenterSubPages.cs](src/ControlCenterSubPages.cs)）：新增独立弹出式控制中心，封装 DDC/CI / WMI 亮度调节、Native WLAN API Wi-Fi 列表子页、蓝牙设备管理子页与托盘集成。
- **Dock 同应用多窗口切换器**（[DockWindowSwitcher.cs](src/DockWindowSwitcher.cs)）：同一软件开启多个顶层窗口时，悬停/点击即可呼出多窗口切换浮层快速定位目标窗口。
- **全屏状态下 Dock 可见性优化**（[DockAutoHide.cs](src/DockAutoHide.cs) · [DockWindow.cs](src/DockWindow.cs)）：支持网页全屏与应用全屏下像原生状态栏一样保留可见，避免与全屏网页或顶部灵动岛产生遮挡冲突。

---

## 技术架构与核心工程实现

```mermaid
flowchart TB
    subgraph Boot["启动与自愈层"]
        TaskSched["零延迟登录计划任务\nStartupManager.cs"]
        MainProc["ClearDesk.exe\n(WPF 主进程)"]
        GuardProc["TaskbarRecoveryHost.exe\n(独立进程隔离守护)"]
    end

    subgraph Desktop["桌面整理与分类层"]
        Recent["RecentCaptureService.cs\n(桌面 + Known Folder 下载实时监听与临时文件过滤)"]
        Cat["AppCategorizer.cs\n(.lnk 路径 + .url 协议 + 直拖归类 + 去重)"]
        Org["OrganizerWindow.cs & FluidGrid.cs\n(2x2 玻璃文件夹 · 拖放高亮 · 折叠弹簧展开)"]
        LP["LaunchpadWindow\n(类别筛选胶囊 · 拖放归类)"]
    end

    subgraph DockSys["Dock 与系统控制层"]
        Dock["DockWindow.cs & DockAutoHide.cs\n(全屏保留 · 平滑过渡 · 托盘唤回)"]
        Switcher["DockWindowSwitcher.cs\n(同应用多窗口快速切换)"]
        CC["ControlCenterPopup & SubPages\n(亮度 · Native WLAN · 蓝牙 · 音量)"]
    end

    TaskSched --> MainProc
    MainProc -. "持久化恢复快照 & 存活监听" .-> GuardProc
    GuardProc -. "异常强杀即刻恢复 Win11 任务栏 & 工作区" .-> MainProc
    Recent --> Cat
    Cat --> Org & LP
    Dock --> Switcher & CC
```

---

## 原版核心特性完整保留

- **多材质桌面组件**：实时透明玻璃 / 静态壁纸磨砂 / 实时背景模糊，支持无边框模式、自定义背景图与磁吸对齐参考线。
- **丰富内置组件库**：桌面收纳格、文件夹映射、便签、时钟、性能监控、日历/农历、多源区县天气、QQ 音乐/网易云歌词与进度跳转、待办清单、番茄钟、日程、剪贴板、网速、快捷启动、相册、设备电量。
- **Windows 11 深度适配**：一级桌面右键菜单（`ClearDeskShell`）、可选独立 `TranslucentTB` 透明任务栏（SHA-256 信任锚点校验）、管理员权限窗口正常唤回、QQ/微信托盘优先唤回。

---

## 快速安装与构建

### 方式一：下载 Release 绿色发行包（推荐）

1. 前往本仓库右侧 **[Releases](https://github.com/knight9lin/ClearDesk-Plus/releases)** 下载最新版 `ClearDesk-Plus-v*-win-x64.zip` 并**完整解压**。
2. 保持目录内 `ClearDesk.exe`、`TaskbarRecoveryHost.exe`、`ClearDesk.exe.config` 及可选的 `taskbar/`、`taskbar-factory.zip`、`ClearDeskShell.*` 在同一文件夹。
3. 双击运行 **`ClearDesk.exe`**（需要 Windows 10/11 x64 与 .NET Framework 4.8；一级右键菜单需要 Windows 11）。

> 配置保存在 `%LOCALAPPDATA%\ClearDesk\settings.json`。退出建议使用托盘右键或设置页「退出并恢复」；意外崩溃或强杀时 `TaskbarRecoveryHost.exe` 会自动恢复原生任务栏。

### 方式二：从源码本地确定性构建

需要 Windows x64、PowerShell 5.1+、.NET Framework 4.8 与 Windows 10/11 SDK（17763 及以上）：

```powershell
git clone https://github.com/knight9lin/ClearDesk-Plus.git
cd ClearDesk-Plus
.\build.ps1
.\dist\ClearDesk.exe
```

`build.ps1` 会自动下载并校验固定版本 Roslyn 编译器（SHA-256），同时确定性编译产出 `dist\ClearDesk.exe` 与 `dist\TaskbarRecoveryHost.exe`。如需打包可选透明任务栏组件，可先运行 `.\scripts\prepare-taskbar.ps1`。

---

## 开发构建与自动化测试

仓库自带隔离配置环境的自检与桌面回归测试框架（运行于 `artifacts/` 临时目录，不覆盖正式用户配置）：

```powershell
# 运行无侵入基础自检（布局、农历、天气映射、Win32 Hook、桌面枚举等）
.\scripts\test.ps1 -Suite Self

# 运行完整交互式桌面回归测试
.\scripts\test.ps1 -Suite Regression
```

---

## 致谢与开源协议

- 原项目：**[visual-life/ClearDesk](https://github.com/visual-life/ClearDesk)**（版权所有者 **visual-life**，MIT License）
- 本仓库完整保留原 [LICENSE](LICENSE)（MIT License）与第三方组件声明 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。欢迎搭配 **[Wisland Plus](https://github.com/knight9lin/wisland-plus)** 打造完整 Windows 桌面效率工作流！
