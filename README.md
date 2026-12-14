# DeskWidgets · 桌面小组件中心

一款原生、超轻量、零外部运行依赖的 Windows 10/11 桌面小组件管理软件（使用系统自带 .NET Framework 4.8 + WPF 编译成单文件 `.exe`，体积约 140 KB）。

## ✨ 核心特性

- **统一小组件中心 & 系统托盘常驻**：一个轻量进程统一管理多个桌面小组件，支持添加多个同类型实例（如不同城市天气）、一键定位、显示/隐藏、尺寸切换、锁定位置与开机自启。
- **贴合桌面层（防 `Win+D` 消失）**：采用 `WS_EX_TOOLWINDOW` + 系统前景窗口事件（`EVENT_SYSTEM_FOREGROUND`）贴合机制，不占任务栏与 `Alt+Tab`、不遮挡正常工作软件，按下 `Win+D` 显示桌面时依然稳稳停留在壁纸上方；同时支持对单个卡片独立开启置顶悬浮。
- **仿 iOS 日出日落自动切换深浅色主题**：基于当地经纬度与 NOAA 天文算法精准计算每日日出/日落时刻，到点自动切换 Windows 系统任务栏与应用深浅色模式（支持休眠唤醒自动校准与手动临时覆盖）。
- **代理友好型 IP 自动定位 & 全局 API 配置中心**：新建组件默认开启 IP 自动定位，优先通过国内直连接口获取本机真实宽带公网 IP（避免代理/TUN 模式下漂移到海外节点）；支持在「API 设置」弹窗中统一配置和风天气 Key 与自定义 IP 定位接口，并一键测试连通性（界面全程密文输入，本地使用 Windows DPAPI 加密存储，不以明文暴露）。
- **插件化架构（`IWidgetPlugin`）**：便于持续扩展时钟、日历、倒数日、系统监控、待办便签、番茄钟等新组件。

## 🧩 内置小组件

### 1. Mac 天气卡片 (`weather`)
- 实时温度、天气图标、最高/最低温、未来 6 小时逐时预报与 5 日气温范围彩色进度条
- 支持 **和风天气 API**（可在「API 设置」全局配置）并自动回退 **Open-Meteo**，零配置也能直接用
- 支持中尺寸（仅逐时）与大尺寸（逐时 + 5 日预报）

### 2. 太阳位置 · 3D 光影 (`sun`)
- 复刻 Sunlitt 风格的 **2× 超采样 3D 圆角白方块 + 实时物理软阴影渲染引擎**
- 根据当地太阳实时方位角与高度角动态切换天色（日出黄金时刻 / 晴日金黄 / 日落暖橙 / 蓝调时刻 / 星空夜景）
- 支持按台式机屏幕实际摆放角度固定罗盘朝向（`0°` 正北 / `90°` 正东 / `180°` 正南 / `270°` 正西）
- **交互**：滚轮前后 ±15 分钟预览全天光影（`Shift` + 滚轮 ±1 小时），双击卡片回到当前实时时间

### 3. 提醒事项 & 仿 macOS 通知弹窗 (`reminders`)
- 仿 Apple 提醒事项桌面清单，支持一键 `+` 新建提醒、勾选完成、设置定时与重复周期（每天 / 工作日 / 每周 / 每月）及外观自动跟随系统深浅色
- **仿 macOS 右上角毛玻璃滑入弹窗**：到点自动从屏幕右上角平滑滑入，**不抢占当前输入焦点**，支持悬停暂停收起、系统提示音，以及弹窗内直接点击 **「标记完成」** 或 **「稍后 10 分钟」**
- 后台全局定时调度：即使提醒事项卡片处于隐藏状态，到达提醒时间依然准时弹窗提示

### 4. 系统托盘「macOS 控制中心」浮层（不占桌面空间）
- **左键单击**右下角系统托盘图标，即在任务栏上方平滑弹出仿 macOS 控制中心浮层（点击空白处自动收起，任何全屏/最大化窗口下均可随时呼出）
- **一键关闭显示器**：点击后延迟 420ms 发送 `SC_MONITORPOWER` 熄屏信号，避免松开鼠标瞬间误唤醒屏幕
- **一键切换有线 / 无线网络**：自动通过 WMI 识别物理有线网卡与无线网卡，一键「切到无线（关有线 · 开无线）」或反向「切回有线」；在控制中心或管理器点击 **「提权免UAC」**（并配合管理员模式下「开机自启」注册官方登录计划任务）即可全程零 UAC、零黑框切换
- 附带 **外观深浅色一键切换** 与 **快捷新建提醒** 入口

## 🚀 快速开始

### 方式一：直接下载使用
前往 [Releases](../../releases) 下载最新版的 `DeskWidgets.exe`，双击即可运行（首次运行会自动在同目录生成 `widgets-config.json`）。

### 方式二：从源码一键编译（无需安装 Visual Studio / .NET SDK）
Windows 10/11 已自带 .NET Framework 4.8 C# 编译器，直接运行编译脚本即可：

```powershell
powershell -ExecutionPolicy Bypass -File .\src\build.ps1
```

编译完成后会在项目根目录生成 `DeskWidgets.exe`。

## ⚙️ 和风天气 API 配置（可选）

不配置 API Key 时天气卡片会自动使用 Open-Meteo 免费数据；若你拥有和风天气开发者 Key，可：
1. 右键天气卡片 → **组件设置…**，填入你的 **和风天气 Host** 与 **API Key**；
2. 或参考 [widgets-config.example.json](widgets-config.example.json) 创建本地 `widgets-config.json`（已被 `.gitignore` 忽略，不会泄露个人密钥）。

配置完成后，太阳位置小组件的「和风 IP 自动定位」与城市查坐标也会自动共享该 Key。

## 📁 项目结构

```text
DeskWidgets/
├── src/
│   ├── App.cs                     # 程序入口、单实例唤醒、系统托盘与开机自启
│   ├── Models.cs                  # 配置模型与 JSON 持久化
│   ├── ApiSettingsDialog.cs       # 全局 API 配置中心（和风天气 / 自定义定位与连通性测试）
│   ├── ControlCenterPopup.cs      # 仿 macOS 托盘控制中心浮层（熄屏 / 切网 / 深浅色 / 新建提醒）
│   ├── SystemControlHelper.cs     # 显示器熄屏与物理网卡识别/无窗口静默切换引擎
│   ├── MacNotificationPopup.cs    # 仿 macOS 右上角滑入消息通知弹窗引擎
│   ├── DesktopPinHelper.cs        # Win32 桌面层贴合与 Win+D 防隐藏引擎
│   ├── AutoThemeService.cs        # 日出日落自动切换 Windows 深浅色服务
│   ├── GeoLocateService.cs        # 国内直连 IP + 和风 GeoAPI / 自定义接口共享定位服务
│   ├── WidgetHostWindow.cs        # 通用无边框透明小组件宿主窗口（四边统一阻尼回弹）
│   ├── ManagerWindow.cs           # 桌面小组件中心管理界面
│   ├── build.ps1                  # 零依赖一键编译脚本
│   └── Widgets/
│       ├── IWidgetPlugin.cs       # 插件接口与注册表
│       ├── WeatherWidgetPlugin.cs # Mac 风格天气卡片插件
│       ├── SunWidgetPlugin.cs     # 3D 太阳位置光影插件
│       └── RemindersWidgetPlugin.cs # Apple 风格提醒事项卡片与后台定时调度器
├── widgets-config.example.json    # 配置文件示例（不含真实密钥）
├── LICENSE
└── README.md
```

## 📄 License

[MIT License](LICENSE)
