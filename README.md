# 无线设备电量（WirelessBatteryTray）v2.8.0

一个轻量、离线的 Windows 任务栏小工具：自动识别通过 2.4G USB 接收器连接的无线鼠标、键盘、手柄等设备，并为每台设备显示一个环形电量图标。单击图标即可打开电量面板。

**Windows 10 1607+ / Windows 11** · 不需要管理员权限 · 不联网 · 无第三方运行时依赖

![电量面板：磨砂玻璃、设备电量与纯齿轮设置入口](screenshots/preview-live.png)

## 主要特性

- **一设备一图标**：任务栏外圈进度表示电量，中央是设备类型轮廓；颜色随电量和充电状态变化，悬停可看设备名与精确百分比。
- **磨砂玻璃面板**：逐像素圆角、实时背景模糊、浅色 / 深色主题；支持多设备列表滚动和 `F5` 立即刷新。
- **设置二级界面**：齿轮入口、设备概览、立即刷新、开机自启动、未覆盖设备日志、错误报告和退出；支持键盘与 `Esc`。
- **自动识别与刷新**：启动时、每 60 秒、插入 USB 设备后自动重扫，也可手动刷新。
- **轻量离线**：纯原生 Win32 + GDI+，不使用 Windows Forms 或浏览器内核；设置和日志只保存于本机。
- **图形化安装**：可自选安装位置、启动和自启动选项；升级时保留设置与缓存。

## 界面预览

| 电量面板 | 设置界面 |
|---|---|
| ![电量面板](screenshots/preview-live.png) | ![设置界面](screenshots/tray-menu.png) |
| **任务栏电量环** | **安装界面** |
| ![任务栏电量环](screenshots/tray-device-icons.png) | ![安装界面](screenshots/setup-wizard.png) |

## 下载与安装

前往 [GitHub Releases](https://github.com/Eloch007/WirelessBatteryTray/releases/latest) 下载最新 **v2.8.0** 安装包 **`WirelessBatteryTray-Setup-v2.8.0.zip`**。发布页还提供 `WirelessBatteryTray-Source-v2.8.0.zip` 源码包和 `SHA256SUMS.txt` 校验和。

1. 下载并完整解压 `WirelessBatteryTray-Setup-v2.8.0.zip`。
2. 打开解压得到的 `无线设备电量` 文件夹，双击 **`安装.cmd`**，在图形界面中确认或修改安装位置，点击「安装」。
   - 默认安装位置：`%LOCALAPPDATA%\Programs\WirelessBatteryTray`，当前用户即可写入，无需管理员权限。
   - 也可点击「浏览...」或直接填写路径，例如 `D:\Apps\WirelessBatteryTray`。
   - 安装器只会替换空文件夹或旧版安装目录，不会覆盖无关的非空文件夹。
   - 可勾选「安装完成后启动程序」和「随 Windows 自动启动」。
3. Windows 11 若把新图标收进任务栏右下角的 `^`，请在 **设置 → 个性化 → 任务栏 → 其他系统托盘图标** 中启用「无线设备电量」，或直接从 `^` 面板把图标拖到任务栏。

也可以从 [Build and test 工作流](https://github.com/Eloch007/WirelessBatteryTray/actions/workflows/build.yml) 最新成功运行的底部 **Artifacts** 下载 `wireless-battery-tray-unsigned`（开发构建，未签名）；该产物包含同样的安装包 zip。

**升级旧版本**：直接运行新版 `安装.cmd` 即可。安装器会关闭旧进程、替换旧安装目录，并保留 `%LOCALAPPDATA%\WirelessBatteryTray` 中的设置、设备缓存和日志。

**静默安装**（自动化 / 脚本）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 `
  -InstallDir "D:\Apps\WirelessBatteryTray" -Quiet -NoStart -NoAutoStart
```

**签名状态**：v2.8.0 尚未获得 SignPath 签名，是未签名构建。Windows SmartScreen 可能提示确认来源；确认文件来源和 SHA-256 校验和可信后，可选择「更多信息 → 仍要运行」，或从源码自行构建。Smart App Control 也可能阻止未签名程序。代码签名申请流程见 [docs/SIGNPATH.md](docs/SIGNPATH.md)。

## 使用

- **左键任一设备图标**：打开或关闭电量面板；`Esc` 关闭，`F5` 立即刷新。
- **右键任一设备图标**：打开设置界面（面板已打开时也可用右上角齿轮进入）。
- 设置界面可点击「打开电量面板」返回；也支持方向键、`Enter` / 空格、`Esc` 和失焦自动收起。
- 面板中：绿色 ≥50%、橙色 20–49%、红色 <20%、蓝色表示充电中、灰色表示离线、休眠或上次缓存。
- 设备超过 4 台时，在面板设备列表区域滚动鼠标滚轮。

## 支持的设备

| 系列 | 识别方式 / 覆盖范围 |
|---|---|
| **Razer** | VID `1532`，91 字节 Feature Report；本机 Razer Viper V2 Pro（`1532:00A6`）实测 95%–97% |
| **VXE / VGN / ATK（Evision）** | VID `320F`，优先线缆集合，其次 2.4G 接收器；本机 VXE V87（`320F:5088`）实测 100% |
| **GameSir 2.4G 手柄** | VID `3537`，`FF7A:0001` 状态报告；PID `1098 / 10BD / 100F / 1040 / 1141 / 105A / 10BE`。本机 `3537:1098` 实测 52% |
| **CompX report 8 鼠标** | `FF02:0002`，`08 03` / `08 04` 查询；覆盖 BatteryHub 表中的 101 个 VID/PID，包含 `373B:10C9`。依据用户报告新增，未在开发机对应真机验证 |
| **AULA / MCHOSE / Redragon / Cyberlynx BY 键盘** | `FF02/FF04:0002`，`13 4A` 请求；覆盖 `3554:FA09` 等接收器。依据公开协议 / 用户报告新增，未在开发机对应真机验证 |
| **Logitech HID++ 2.0 / 1.0** | `FF00:0001/0002`；自动发现 UnifiedBattery、BatteryStatus、BatteryVoltage 或 HID++ 1.0 电量寄存器。开发机无 Logitech 真机，仅通过协议辅助逻辑单元测试 |

- 蓝牙耳机、蓝牙键鼠不在支持范围内；只支持 2.4G USB 接收器或直连无线设备。
- 已支持设备、内置 HIDI2C 触摸板和 DJP 虚拟多点触控设备不会进入“未覆盖设备”报告。
- 部分共享同一接收器 PID 的键盘不响应 `13 4A` 电量请求；GameSir 的 `FFF0:0040` 系列和 Logitech G 系列部分耳机的 ADC 电压曲线尚未实现。

## 数据、诊断与隐私

程序不访问网络，不收集或上传使用数据。数据默认保存在 `%LOCALAPPDATA%\WirelessBatteryTray\`：

| 文件 | 用途 |
|---|---|
| `settings.json` | 偏好设置 |
| `cache.json` | 设备上次读数（启动时仅作灰色缓存显示） |
| `app.log` | 运行日志（超过 1 MB 自动轮换） |

若 `%LOCALAPPDATA%` 不可写，会依次回退到程序旁的 `data\` 或 `%TEMP%\WirelessBatteryTray\`；也可以用环境变量 `WIRELESS_BATTERY_TRAY_DATA` 指定数据目录。

**未覆盖设备日志**：每次扫描后，未匹配到电量协议但具有厂商 HID 或无线接收器特征的设备会写入 `uncovered-devices.txt` 与 `uncovered-devices.json`。内容只包含 VID/PID、产品/厂商字符串、HID 集合及报告长度、实例 ID，不包含按键、鼠标移动或报告内容。可在托盘右键菜单选择「查看未覆盖设备日志」；提交新设备适配时请附上报告和品牌型号。

**错误报告**：右键托盘图标 →「生成错误报告...」，会在 `%LOCALAPPDATA%\WirelessBatteryTray\reports\` 生成报告并打开所在文件夹。

## 常见问题

- **没有出现设备**：确认设备使用 2.4G USB 接收器且处于唤醒状态；查看「未覆盖设备日志」是否有候选。蓝牙设备不受支持。
- **电量显示灰色或“等待设备响应”**：设备可能在休眠、接收器不回应查询，或该型号不提供可读电量；唤醒后会自动重试。
- **任务栏看不到图标**：可能是被 Windows 11 收进了 `^`，按上面的“其他系统托盘图标”设置启用。
- **设置开机自启动失败**：安装器会优先写当前用户 Run 项，失败时回退为启动文件夹快捷方式；两者都不可写时不会导致安装失败。
- **卸载**：设置 → 应用 → 已安装的应用 → 无线设备电量 → 卸载；或运行 `卸载.cmd`。`Uninstall.ps1 -Quiet` 可静默卸载，`-KeepData` 可保留设置与缓存。
- **刷新频率**：自动每 60 秒，F5 /「立即刷新」随时手动刷新；接收器发现和轮询间隔由程序自动控制以省电。

### 已知局限

- 2.4G 无线设备没有统一的电量协议，只有上表列出的系列可读取；其他品牌需要逐个增加驱动。
- Logitech、CompX、AULA/MCHOSE 部分新增驱动尚未在开发机真机验证；以实际设备测试为准。
- 不支持 Windows 7 / 8.1（需要 Windows 10 1607+ 的原生 DPI API）。
- 未签名构建可能被 Smart App Control 或 SmartScreen 拦截。

## 更新记录

### v2.8.0

- 精简可执行文件和源码：把两个界面重复的背景模糊、圆角 alpha 蒙版、文本布局和字体选择逻辑合并为共享实现。
- 删除未使用的旧 Win32 原生菜单 API、常量和辅助函数，并清理不再需要的 `using`。
- 本机构建对比：`WirelessBatteryTray.exe` 从 189,440 字节降到 185,344 字节（约 2.2%）。
- 发布 v2.8.0 的 GitHub Release，附安装包、源码包、`SHA256SUMS.txt` 和安装教程；README 的下载入口同步切换到 `Releases/latest`。
- 本版本为未签名构建，尚未获得 SignPath 签名；签名工作流会保留，待申请和凭据配置完成后再启用。
- 只做体积与代码结构整理；界面、设备支持、安装与使用方式均不变。

### v2.7 更新合集（v2.7.0 → v2.7.1）

- 新增**设置二级界面**与「打开电量面板」返回入口，支持键盘操作、`Esc` 和失焦收起。
- 文字改用 **ClearType**，浅色主题二级文字对比度提高；设置界面与面板统一为 **36 逻辑像素 / 5 轮模糊** 和更通透的玻璃着色（浅色 58 / 深色 126）。
- 圆角描边改为顶部渐隐的柔和玻璃边；设备概览图标放大至 **16 逻辑像素**（底板 24）。
- 界面切换改为**错峰交接**：旧界面先以 160ms ease-out 淡出并横向滑出 18 逻辑像素，新界面延迟 60ms 后以 220ms ease-out 淡入，从另一侧 22 逻辑像素滑入；约 280ms 完成，返回方向镜像。
- 普通打开 / 关闭面板保持约 260ms / 180ms 动画；`FrameTicker` 约每 8ms 投递一帧（动画期间 1ms 时钟精度），模糊使用并行处理。
- 切换背景快照在面板显示前预先捕获，避免上一界面残影进入毛玻璃；修复设置界面切换时的旧画面重影。

### v2.6 更新合集（v2.6.0 → v2.6.1）

- 新增**环形任务栏电量图标**：每台设备一个，外圈进度表示电量、内部为设备轮廓，4× 超采样；圆环颜色随电量、充电和离线状态变化。
- 新增圆润的**磨砂玻璃面板**（逐像素抗锯齿圆角、背景模糊）以及约 260ms 入场 / 180ms 关闭动画。
- 加入安装与运行时**错误报告**，修复勾选“开机自动启动”时可能安装失败的问题。
- 优化内存占用和刷新 / 缓存 / 省电轮询。

### v2.1 – v2.5

- 扩展 GameSir、CompX、AULA/MCHOSE、Logitech HID++ 等 2.4G 设备协议；支持插入设备后自动重扫。
- 增加未覆盖设备诊断日志。
- 安装器支持替换升级旧版本、保留设置和缓存；新增图形安装界面与自定义安装路径。
- 移除 Windows Forms 等依赖，改为单 exe 原生 Win32 界面，降低内存占用；支持 Windows 10 1607+ / Windows 11。

## 从源码构建

只需要 Windows 自带的 .NET Framework 4.x `csc.exe` 和 PowerShell，无需 Visual Studio 或 .NET SDK。

```powershell
pwsh -NoProfile -File .\build.ps1      # 编译并运行 131 项单元测试
pwsh -NoProfile -File .\package.ps1    # 生成安装包和源码包到 release\
```

Windows PowerShell 5.1 下使用：`powershell -ExecutionPolicy Bypass -File .\build.ps1`

| 路径 | 内容 |
|---|---|
| `src/TrayWindow.cs`、`src/TrayMenuWindow.cs` | 电量面板、设置界面、托盘窗口与动画 |
| `src/BatteryScanner.cs` + `*Driver.cs` | 各品牌协议扫描、轮询、缓存 |
| `src/Drawing.cs`、`src/TrayIconFactory.cs` | 矢量图标、主题、环形托盘图标 |
| `src/FrameTicker.cs` | 高精度动画帧定时 |
| `tests/DriverTests.cs` | 131 项单元测试 |
| `Install.ps1`、`SetupWizard.ps1`、`Uninstall.ps1`、`ErrorReport.ps1` | 安装、图形向导、卸载与错误报告 |
| `build.ps1`、`package.ps1` | 构建和打包脚本 |
| `docs/SIGNPATH.md` | SignPath 代码签名申请与流程 |
| `.github/workflows/` | GitHub Actions 构建 / 测试 / 签名工作流 |

添加新协议时，在 `BatteryScanner.Scan` 中增加扫描步骤并把读到的设备加入 `found`；`BatteryDevice` 需要 `Key`、`Name`、`Kind`、`Transport`、`Percent`、`Charging`、`Online`、`Stale`、`StatusLine`、`UpdatedUtcTicks`。托盘、面板、排序、缓存和刷新会自动接入。

## 许可与致谢

本项目以 **GPL-3.0** 发布，见 [LICENSE](LICENSE)、[LICENSES.md](LICENSES.md)。

协议参考：BatteryHub（GPL-3.0）、OpenRazer、HaloBattery（MIT）、Solaar（GPL-2.0+）、BrimDeck（Apache-2.0）、mouse_tray。Logitech HID++ 与 GameSir 的格式和功能定义来自这些开源项目的协议事实，详见 `LICENSES.md`。

本项目使用 [SignPath Foundation](https://signpath.org/) 的代码签名支持。发布前的构建为未签名版本。
