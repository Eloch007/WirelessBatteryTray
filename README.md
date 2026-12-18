# 无线设备电量（WirelessBatteryTray）v2.7.1

一个轻量、离线的 Windows 任务栏通知区域小工具：**自动识别 2.4G USB 接收器连接的无线鼠标、键盘、耳机等设备，并为每台设备在任务栏显示一个环形电量图标：外圈是电量进度，内部是设备图标**。左键单击图标打开电量面板。

![磨砂玻璃电量面板：Razer Viper V2 Pro 86% / VXE V87 100%，右上角为齿轮设置入口](screenshots/preview-live.png)

> v2.7.1 面板实测：外圆角更大更圆润（约 48px @175%），圆角逐像素抗锯齿；更强的高斯模糊背景透出柔和的后方色彩；Razer Viper V2 Pro 86%，VXE V87 100%。右上角为纯齿轮设置入口。

![任务栏实测：两个环形设备电量图标，分别对应键盘 100% 和鼠标 92%](screenshots/tray-actual.png)

> 任务栏实测：VXE V87 键盘 100%（绿色满环 + 键盘图标）与 Razer Viper V2 Pro 鼠标 92%（绿环 + 鼠标图标）各显示一个图标，环的进度表示电量，内部是设备类型轮廓。

![环形任务栏图标局部放大：键盘 100% / 鼠标 92%](screenshots/tray-device-icons.png)

> 局部放大：外圈进度表示电量，内部是设备轮廓；充电中为蓝色环，休眠/离线缓存为灰色环。图标内不写数字，精确百分比在悬停提示和面板中显示。

![设置界面：设备概览、立即刷新、开机自动启动与次级操作](screenshots/tray-menu.png)

> 设置界面（v2.7.1 实测）：圆角磨砂玻璃、紧凑的设备电量概览、打开电量面板主按钮、开关式自动启动，以及图标化操作项。

## Download

Download the latest Windows release from [GitHub Releases](https://github.com/Eloch007/WirelessBatteryTray/releases/latest).

This project uses the SignPath Foundation for code signing. Releases published before SignPath Foundation approval are unsigned; signed releases will be published through the signed-release workflow after the application is approved.

## 这个版本改进了什么

1. **更多 2.4G 协议自动识别**
   - 原有：Razer、VXE / VGN / ATK（Evision 2.4G 键盘）。
   - 新增：**Logitech HID++ 2.0 / 1.0**，通过探查设备支持的功能自动读取，不依赖型号表：
     - UnifiedBattery（`0x1004`）
     - BatteryStatus（`0x1000`）
     - BatteryVoltage（`0x1001`，按锂离子电压曲线换算）
     - HID++ 1.0 电量寄存器（`0x0D` 精确百分比、`0x07` 电量档位）
     - 接收器配对设备（逐个索引探测）与直连 HID++ 设备（索引 `0xFF`）。
   - 接入 USB 设备时监听 `WM_DEVICECHANGE`，约 1 秒内自动重新扫描，无需手工刷新或配置。
   - v2.1.0 新增：**GameSir 2.4G 手柄**（`FF7A:0001`，65 字节非编号输入/输出报告）。本机新接入的 `3537:1098`（Nova 2 一类）实测读到 **52%**；状态请求 `00 01 01`，电量位于完整回复的第 19 字节，`0xFF` 表示正在充电。支持 `1098 / 10BD / 100F / 1040 / 1141 / 105A / 10BE` 这组状态 PID。
   - v2.3.0 根据你提供的未覆盖报告新增：
     - **AULA / MCHOSE / Redragon / Cyberlynx BY 键盘**：`3554:FA09`、`3554:FB40`、`41E4:2001`、`41E4:2004`、`258A:01BB`、`05AC:024F` 接收器，`FF02/FF04:0002` 的 20 字节报告，`13 4A` 电量请求。报告中的 `3554:FA09` 已加入。
     - **CompX report 8 鼠标**：17 字节 `FF02:0002` 报告，命令 `08 03`（连接状态）与 `08 04`（电量/充电）。支持 BatteryHub CompX 表中的 101 个 VID/PID（ATK、VXE、VGN、Pulsar、LAMZU、Kysona、Redragon 等），包括报告中的 `373B:10C9`（产品串 `NK mouse NANO dongle`，显示为 ATK 无线鼠标）。
     - 将 DJP 的 `001F:BA1C`、`00FF:BACC` 虚拟多点触控设备从候选中排除（误报）。
2. **更低内存占用**
   - 移除了 Windows Forms、System.Web、System.Web.Extensions 依赖；界面改为一个原生 Win32 窗口 + GDI+ 自绘，JSON 也由内置的小型读写器处理。
   - 本机实测（Windows 11 Build 26300，2560×1600 @175%，GameSir 与 Razer 两台真实设备在线）：

     | 状态 | 专用工作集（任务管理器“内存”） | 总工作集 | Private Bytes |
     |---|---:|---:|---:|
     | v1.0.0，隐藏到托盘 | 13.03 MB | 59.71 MB | 32.39 MB |
     | **v2.1.0，安装版后台运行（GameSir + Razer）** | **4.75 MB** | **29.67 MB** | **18.39 MB** |
     | **v2.1.0，面板打开 + 两台在线设备** | **约 5.7 MB** | **约 36.7 MB** | **约 19.5 MB** |

     即任务管理器口径的专用工作集下降约 **56%–63%**。实际数值随机型、系统字体、设备数量和系统版本变化。
   - v2.6.0 本轮进一步优化（本机实测，2560×1600 @175%，Razer Viper V2 Pro + VXE V87）：后台扫描完成、入场动画结束和面板隐藏时都会释放临时缓冲、压缩大对象堆并修剪工作集。以任务管理器“内存”口径，空闲及入场动画结束后的专用工作集可降到 **0.6–0.7 MB**（上一轮约 4.9 MB）；面板打开期间随扫描/重绘时机约 5.8–17.5 MB；隐藏后约 1–3 MB（最初基线 13.4 MB）。工作集数值随系统调度和测量时刻有波动。渲染表面、圆角蒙版与 HBITMAP 在重绘间复用；移除了废弃的 `ShowTrayNumber` 设置、未用字段及 Win32 声明。
3. **更广的 Windows 兼容性**
   - 仍是 AnyCPU 单 exe；Windows 10 1607 及以上、Windows 11 可运行（x64 实测；32 位 x86 与 Windows 11 ARM64 在具备 .NET Framework 4.x 时同样使用此 exe）。
   - 只依赖 Windows 自带的 .NET Framework 4.6.2+（推荐 4.8）和系统 DLL；安装时不联网、不需要管理员权限。
   - 运行不再依赖 Windows Forms 的 DPI 配置；原生 Per-Monitor V2、深色/浅色主题和 Windows 11 圆角均保留。
4. **未覆盖设备自动生成诊断日志（v2.2.0 新增）**
   - 每次扫描后，没有匹配到任何电量驱动、但具有厂商自定义 HID 集合或 `2.4G / Wireless / Receiver / Dongle / 无线 / 接收器` 等特征的设备会被列为“未覆盖候选”，并生成：
     - `%LOCALAPPDATA%\WirelessBatteryTray\uncovered-devices.txt`（供人阅读）
     - `%LOCALAPPDATA%\WirelessBatteryTray\uncovered-devices.json`（供脚本读取）
   - 报告包含 VID/PID、产品/厂商字符串、每个顶层 HID 集合的 UsagePage / Usage / Input / Output / Feature 报告长度和实例 ID；**不包含按键、鼠标移动或报告内容**。
   - 新增候选首次出现时写入 `app.log`；右键托盘菜单会出现「查看未覆盖设备日志」。
   - 内置的 HIDI2C 触摸板和 DJP 虚拟多点触控设备会被过滤；已由 Razer / Evision / GameSir / CompX / AULA / Logitech 驱动处理的设备不会进入报告。

5. **替换安装旧版本（v2.4.0 新增）**
   - 运行新版安装包时先检测已安装版本，提示当前版本并尝试关闭旧版进程。
   - 先在安装目录旁准备完整的新版本临时目录，再把旧安装目录整体移走、换入新目录；如果换入失败会自动恢复旧目录，不会出现新旧两份并存的半安装状态。
   - 设置、缓存和日志位于 `%LOCALAPPDATA%\WirelessBatteryTray`，升级时保留；旧版安装目录里不再使用的旧文件会随目录替换一起清除（安装目录内的 fallback `data\` 也会保留）。
   - 替换后重新写入开始菜单快捷方式、开机自启动项和卸载信息，卸载列表中的版本会更新为当前版本。

6. **图形安装界面与自选安装路径（v2.5.0 新增）**
   - 双击 `安装.cmd` 打开图形安装界面：可直接编辑路径或点「浏览...」选择文件夹，并选择是否安装后启动、是否随 Windows 自动启动。
   - 默认安装到 `%LOCALAPPDATA%\Programs\WirelessBatteryTray`；也可以安装到例如 `D:\Apps\WirelessBatteryTray`。
   - 只会替换空文件夹或旧版本安装目录，不会用安装包覆盖无关的非空文件夹；选择没有写入权限的路径（如未提权时的 `Program Files`）会提示失败，请换一个用户可写目录。
   - 从旧位置安装到新位置时，旧进程会先关闭，成功后清理旧安装目录并保留设置与缓存，不会留下两份安装。

7. **v2.6.0 更新合集**
   - **环形任务栏图标**
     - 每台设备一个图标：透明背景的空心圆环，**外圈进度表示电量**（从 12 点方向顺时针增长），**内部是设备类型图标**（鼠标、键盘、手柄、耳机）。
     - 图标经过放大：圆环几乎占满 28px 托盘槽位，并以 4× 超采样后缩小，让圆弧和圆头端点更平滑；环内使用专用的加粗简化图形（鼠标保留轮廓和滚轮，键盘减少为两排大按键，耳机和手柄只保留主要轮廓）。
     - 圆环颜色随状态变化：绿色 ≥50%、橙色 20–49%、红色 <20%、蓝色充电中、灰色离线/缓存；圆环轨道和设备图标在浅色/深色任务栏上自动适配对比色。
     - 图标内不显示数字；鼠标悬停会显示设备名、电量与状态，左键点击图标打开面板，右键菜单对图标生效。
     - Windows 11 会在设备图标第一次创建时把它加入“其他系统托盘图标”的显示项；如果系统仍把它收进 `^`，可在 设置 → 个性化 → 任务栏 → 其他系统托盘图标 中手动打开。没有设备时仍保留一个应用图标用于打开面板。
   - **圆润的磨砂玻璃面板**
     - 外圆角由 16 逻辑像素增大到 27.5（175% DPI 下约 48px），并叠加顶部渐隐的柔和玻璃高光边（不再是一圈明显的实线）；轮廓由逐像素 alpha 的分层窗口和抗锯齿蒙版生成（不再使用二值窗口区域），圆角边缘平滑过渡。
     - 窗口类不再使用旧式 `CS_DROPSHADOW`；逐像素 alpha 的分层窗口与它不兼容，会在圆角面板下方留下一圈矩形阴影边线，现已移除。
     - 面板每次显示前捕获其下方的屏幕画面，做 3 遍可分离盒式模糊后作为背景，再叠加半透明白色窗底；设备卡片也使用半透明白色。
     - 文字、图标、百分比和刷新按钮保持清晰；离屏表面、圆角蒙版与模糊背景在多次重绘间复用，面板隐藏时释放并执行大对象堆压缩/工作集修剪。无法捕获背景时自动回退到原来的纯色背景；深色主题使用深色半透明底。
   - **错误报告**
     - **安装失败**：安装器在顶层捕获错误，自动生成 `%LOCALAPPDATA%\WirelessBatteryTray\logs\WBT-error-install-<时间>-<编号>.log`（若该目录不可写则回退到 `%TEMP%\WirelessBatteryTray\logs`）。报告包含时间、版本、系统/PowerShell 版本、命令行、请求的安装路径、错误记录/堆栈，以及最近 80 行 `app.log`。
     - 图形安装向导会显示报告路径；直接脚本调用时错误输出包含 `ERROR_REPORT=<路径>`，退出码为 1。缺少安装脚本或主程序等早期失败同样会生成报告；若子安装器未能生成报告，向导自己写入 `setup-wizard` 报告。
     - **运行时**：右键任务栏图标 →「生成错误报告…」→ 在 `%LOCALAPPDATA%\WirelessBatteryTray\reports\` 写入 `WBT-report-manual-*.txt`（含设备摘要、状态、最后 120 行日志）并打开所在文件夹。启动异常自动写 `startup` 报告；界面消息异常限频写入 `ui-message` 报告。
   - **更自然的面板入场**
     - 点击任务栏图标后面板以约 **260 ms 的 ease-out cubic 缓出动画** 出现：透明度从 0 过渡到 255，同时从下方约 7 逻辑像素处滑入到最终位置。计时从窗口真正显示后开始，不会因为截图/预渲染耗时导致第一帧跳跃。
     - 面板停靠在工作区右下角，与任务栏边缘留出 12 逻辑像素；每帧以记录的最终位置为锚点计算位移，`UpdateLayeredWindow` 的坐标不会逐帧累计，因此动画结束后不会压住任务栏。
     - 约 60 fps（15 ms 定时器）；每帧复用一张缓存的 HBITMAP，只把新的透明度和位置提交给系统，不重复绘制文字和卡片。单实例启动器重复发送的显示消息不会重启动画。动画结束后会释放截图临时缓冲并修剪工作集。
   - **修复勾选“开机自动启动”时安装失败**
     - 不再用 PowerShell 的 `New-Item -Path HKCU:\...\Run -Force`：在部分机器上即使 Run 项存在也会抛 `IOException`，导致勾选自动启动后安装失败。
     - 改为用 .NET 注册表 API 直接写当前用户的 Run 值；若不可写，自动回退为当前用户“启动”文件夹中的 `WirelessBatteryTray.lnk` 快捷方式；两者都不可写时只提示“开机自动启动未设置”，不再让安装失败。
     - 托盘菜单的 `StartupManager` 同时识别并管理这两种自动启动方式，卸载脚本也会清理启动文件夹快捷方式。

8. **面板关闭动画（v2.6.1）**
   - 关闭时执行约 **180 ms 的 ease-in 动画**：透明度从 255 淡出到 0，同时向下滑约 5 逻辑像素；约 60fps，复用缓存的 HBITMAP，不重绘文字和卡片。
   - 关闭按钮、`Esc`、再次点击任务栏图标、失去焦点都会走同一动画；从托盘右键直接打开设置界面时仍立即隐藏，避免淡出窗口挡住设置界面。若在入场动画中途关闭，则立即完成隐藏。
   - 动画结束后才真正隐藏窗口、释放渲染资源并修剪工作集；关闭后再次打开仍会按正确位置显示。

9. **设置界面与二级导航（v2.7.0）**
   - 电量面板右上角新增纯齿轮「设置」入口（不显示文字；悬停时高亮）。点击后主面板 180ms 淡出并向左滑出 18 逻辑像素，设置界面 260ms 淡入并从右侧 22 逻辑像素滑入，**同时开始（交叉过渡）**；设置界面的蓝色「打开电量面板」主按钮反向同样并发。托盘右键也可直接打开设置界面。
   - 设置界面沿用自绘玻璃视觉：圆角 20 逻辑像素、磨砂玻璃与顶部渐隐高光边、紧凑的设备电量概览（最多显示 2 台）、立即刷新、开关式开机自动启动、未覆盖设备日志、生成错误报告与退出。
   - 设置窗口同样使用分层窗口：每次显示前捕获背景、模糊并着色；普通打开时以 260ms ease-out cubic 淡入并向上滑约 7 逻辑像素，关闭时 180ms ease-in 淡出并下滑约 5 逻辑像素；切换界面时走上述横向滑动。复用缓存的 HBITMAP。
   - 设置界面与电量面板停靠在工作区右下角，并保持同一 12 逻辑像素边距。支持鼠标悬停高亮、`Esc` 关闭、失焦自动收起、方向键选择、`Enter` / 空格执行。

10. **字体显示与背景高斯模糊增强（v2.7.1）**
   - 文字渲染由 `AntiAliasGridFit` 改为 **ClearType 子像素抗锯齿**；浅色主题的二级文字对比度提高，百分比等数字保持在固定宽度的右对齐列中。
   - 背景模糊从 **16 → 36 逻辑像素**、3 → 5 轮可分离模糊；设置界面也统一到 36 逻辑像素（此前为 14），并使用与面板相同的玻璃着色透明度（浅色 58 / 深色 126，背景更通透）和顶部渐隐高光边。
   - 两个界面的圆角外框由 220/85 白色实线改为顶部较亮、向下渐隐的柔和玻璃边，减弱线条感，同时保留玻璃轮廓。
   - 设置界面设备概览中的鼠标 / 键盘图标：底板 20 → 24 逻辑像素、图标 12 → 16、圆角 5.5 → 7，图标轮廓更粗更清晰，名称起点同步右移 2 逻辑像素。
   - 只调整渲染参数，不改变布局、功能或窗口尺寸；文字仍保持清晰，背景只作为玻璃材质参与模糊。

11. **动画流畅度优化（v2.7.1）**
   - Windows USER 定时器即使用 `timeBeginPeriod(1)` 仍停在约 15.6ms；新增 `FrameTicker` 后台线程约每 8ms 投递原动画 `WM_TIMER`，仅动画期间启用 1ms 时钟精度。动画进度仍按真实经过时间计算，180 / 260ms 时长保持不变；切换横向位移为 22 / 18 逻辑像素，普通打开仍用 7 / 5 上下位移；进场改为 ease-out cubic 更利落。
   - 设置界面在背景捕获与渲染前先以**全透明帧**显示并开始计时，准备耗时被开头几乎不可见的淡入阶段吸收，不再在切换时出现明显停顿；模糊的逐行 / 逐列处理改用并行循环。
   - 切换所有背景快照都在面板尚未显示时预先捕获并模糊；设置界面直接使用对应尺寸的干净快照，返回主面板也复用先前留存的背景，旧界面不会作为残影混入毛玻璃。
   - 实测设置界面入场约 27 帧 / 266ms（优化前约 15 帧）；双向切换均并发过渡并带横向滑动：主面板→设置时约 30ms 设置界面出现、199ms 主面板隐藏；设置→主面板约 29ms 主面板出现、185ms 设置界面隐藏。131 项测试通过。

## 支持设备与真实边界

**2.4G 无线设备没有统一的系统电量接口。** 每个品牌使用自己的 USB HID 私有协议，有些廉价接收器根本不提供电量数据。因此没有任何程序能在不针对协议实现的情况下保证“识别所有品牌”；本工具的策略是：

- 用 SetupAPI 枚举全部 HID 顶层集合，不要求用户选择接收器；
- 对已知协议自动握手。设备/协议支持则显示；不支持的品牌不会出现（也不会误报电量）；
- **当前支持列表**：

| 系列 | 识别方式 | 说明 |
|---|---|---|
| **Razer** | VID `1532`，91 字节 Feature Report，`07/80` 电量、`07/84` 充电 | 含 Viper V2 Pro（`1532:00A6`）等使用该协议的无线鼠标/键盘。本机真机读到 96%–97% |
| **VXE / VGN / ATK（Evision）** | VID `320F`，接收器 `320F:5088` 或线缆 `320F:5055`，`FF1C:0092` 报告 `04 SL SH 1A VV` | VXE V87、V87 RGB、VXE75/V2、VGN S99、V98pro V2 / V98 PRO / V98pro、N75 PRO、ATK V75X 等；本机 VXE V87 真机读到 100% |
| **GameSir 2.4G 手柄** | VID `3537`，`FF7A:0001`，65 字节输入/输出报告，请求 `00 01 01` | PID `1098`（如 Nova 2）、`10BD`（Nova Vision 接收器）、`100F`、`1040`、`1141`、`105A`、`10BE`；本机新接入的 `3537:1098` 真机读到 **52%** |
| **CompX report 8 鼠标** | VID `3554` / `373B` 等，`FF02:0002`，17 字节输入/输出报告，`08 03`、`08 04` | BatteryHub CompX 表中的 **101 个 VID/PID**（包括 `373B:10C9` / NK mouse NANO，显示为 ATK 无线鼠标）；依据用户报告新增，**未在开发机对应真机验证** |
| **AULA / MCHOSE / Redragon / Cyberlynx BY 键盘** | `3554:FA09`、`3554:FB40`、`41E4:2001`、`41E4:2004`、`258A:01BB`、`05AC:024F`，`FF02/FF04:0002`，20 字节报告，`13 4A` | 报告中的 `3554:FA09`（`2.4G Wireless Receiver`）已加入；依据公开协议实现，**未在开发机对应真机验证** |
| **Logitech HID++ 2.0 / 1.0** | VID `046D`，`FF00:0001/0002` 短/长报告，根功能发现电量功能 | 支持带 UnifiedBattery / BatteryStatus / BatteryVoltage 的接收器或直连鼠标/键盘，以及 HID++ 1.0 寄存器设备；**开发机无 Logitech 硬件，未做真机验证**，只通过协议辅助逻辑单元测试 |

> 蓝牙设备（包括蓝牙耳机/蓝牙键鼠）不在本版本范围内，按最初要求只针对 2.4G USB 接收器设备。Logitech G 系列部分游戏耳机使用 ADC 电压曲线（`0x1F20`）等专用换算，本版本不读取这些设备。

### 自动识别流程

1. 启动时、每 60 秒、点击“立即刷新”或 `F5` 时全量枚举 HID。
2. Razer：找 91 字节 Feature 集合，自动探测有效 Transaction ID。
3. VXE/VGN/ATK：通过产品名识别已知 Evision 型号，优先使用线缆集合，其次使用 2.4G 接收器。
4. Logitech：遍历 `FF00:0001/0002` 集合，向接收器索引 `1..6` 发送 HID++ ping，若无响应再试直连索引 `0xFF`，然后发现电量功能。
5. GameSir：查找 `3537` 且 PID 属于状态手柄列表、`FF7A:0001` 且 I/O 至少 64 字节的集合，发送 `00 01 01` 并等待最多 650 ms。
6. CompX：对 CompX 表内 VID/PID 的 17 字节厂商集合发送 `08 03`（查询鼠标是否连接）和 `08 04`（电量/充电）。
7. AULA/MCHOSE：对 BY 接收器的 20 字节 `FF02/FF04:0002` 集合发送 `13 4A`，1.3 秒无回复则更换 PK 位重发，最多等 4 秒。
8. 插入/拔出 USB 设备触发 `WM_DEVICECHANGE`，900 ms 去抖后自动重扫。新接收器不需要预先登记。
9. 若发现不属于以上驱动的无线/厂商 HID 候选，写入未覆盖设备诊断报告（见下）。

## 本机测试记录

开发机：Windows 11 Build 26300，2560×1600 @175% 缩放。

- **Razer Viper V2 Pro（`1532:00A6`）**：真机成功读取到 **95%–97%**，设备休眠时正确退回“当前未连接或已休眠”。
- **VXE V87（`320F:5088`）**：真机成功读取到 **100%**；早期键盘休眠时曾正确显示“等待设备唤醒”，随后唤醒后自动读到。
- **GameSir 无线手柄（`3537:1098`，产品字符串 `XBOX 360 For Windows`，厂商 `2.4G`）**：换入新接收器后被自动发现，真机成功读取到 **52%**（完整 65 字节状态回复的第 19 字节为 `0x34`）。
- **按用户报告新增的 CompX（`373B:10C9`）与 AULA/MCHOSE（`3554:FA09`）驱动**：这两台设备在另一台 Windows 11 电脑上，尚未在开发机真机验证。用报告里的真实 JSON 回放验证：更新后 4 个候选全部处理完毕（2 个已加入驱动，2 个 DJP 虚拟设备被过滤），剩余未覆盖候选数为 **0**。
- 智能刷新：两台设备同时响应时一次扫描约 0.15 秒；Evision 接收器默认 10 分钟内不重复询问（无响应/充电时 2 分钟后重试，手动刷新有 15 秒冷却），避免把键盘唤醒或耗电。
- **131 项单元测试全部通过**（Razer、Evision、GameSir、CompX、AULA、Logitech 协议辅助逻辑、未覆盖设备报告、JSON、缓存与设置）。
- 界面在 175% 缩放下经 CUA 截图验证；刷新、关闭、再次唤起正常。
- 最终安装版运行在用户目录中，多设备托盘图标已实际注册并显示（见上方任务栏截图）；系统托盘设置中这些图标为显示状态（`IsPromoted=1`）。
- 实际替换安装测试：在旧版本运行中直接运行安装程序，旧进程被关闭，人为放置的旧版遗留文件被清除，`settings.json` 哈希保持不变，缓存保留；只运行一个新版进程，卸载项版本、开始菜单快捷方式和 Run 启动项均指向当前安装目录，未留下 stage/backup 目录。
- v2.5.0 图形安装界面实测（175% DPI）：在界面中输入 `D:\Apps\WirelessBatteryTray` 并点击「安装」；旧 `%LOCALAPPDATA%` 安装目录被清理，新版安装到新路径，注册表 `InstallLocation`、Run 启动项和快捷方式全部指向新路径，设置和缓存保留。使用自定义路径下的 `Uninstall.ps1 -KeepData` 成功卸载：安装目录、快捷方式、卸载项和启动项被清理，数据保留。
- v2.6.0 任务栏实测（2560×1600 @175%）：同时接入 Razer Viper V2 Pro（鼠标 92%）与 VXE V87（键盘 100%）时，任务栏显示两个环形电量图标；键盘为绿色满环、鼠标为约 92% 的绿环，圆环中央分别是对应的设备轮廓。图标内不显示数字，悬停提示仍给出完整百分比。v2.6.0 之前新增的 UID 3/4 已设为 `IsPromoted=1`；切回一个设备一个图标后仅使用 UID 1/2，其余托盘图标被移除。
- v2.6.0 磨砂面板实测（2560×1600 @175%）：面板 693×546，外圆角约 48px，分层窗口逐像素抗锯齿；打开时背景画面模糊透出且文字/卡片清晰；隐藏后重新打开正常，无异常日志。131 项单元测试通过。
- v2.6.0 错误报告实测：用无关非空临时目录运行 `Install.ps1 -Quiet`，退出码 1，stderr 含 `ERROR_REPORT=`，生成的日志包含系统/PowerShell 版本、安装路径、异常和堆栈，原临时文件未被改动；应用侧报告写入函数通过反射烟雾测试。
- v2.6.0 入场动画实测：计时日志为 15–16ms/帧，约 17 帧、260ms 结束；重复显示消息不再重置起点。动画结束后和隐藏后工作集均被修剪。
- v2.6.0 关闭动画实测：`WM_CLOSE` 后窗口保持可见约 216ms（180ms 动画加定时精度）并淡出下滑，随后隐藏；重新打开后的窗口矩形仍为 `1846,949–2539,1495`。
- v2.7.0 设置界面实测（2560×1600 @175%）：点击主面板齿轮后约 201ms 主面板隐藏、262ms 设置界面开始显示；设置界面为 651×786，与面板右/下边对齐（同 12 逻辑像素边距）。点击「打开电量面板」后约 204ms 设置隐藏、235ms 主面板显示。悬停刷新行高亮、`Esc` 关闭、失焦自动收起、`↓` + `Enter` 键盘打开、点击「立即刷新」触发手动扫描、自动启动开关往返切换均正常。
- v2.7.1 视觉实测（2560×1600 @175%）：文字使用 ClearType 子像素抗锯齿，浅色主题的二级文字对比度提高；背景模糊进一步加强至 36 逻辑像素、5 轮，实机截图确认背景更柔和，文字和卡片保持清晰。131 项单元测试通过。
- v2.7.1 动画实测（2560×1600 @175%）：设置界面入场由约 15 帧提升到约 27 帧（266ms 完成）；双向切换并发交叉过渡，主面板→设置 30ms 设置出现 / 199ms 主面板隐藏，设置→主面板 29ms 主面板出现 / 185ms 设置隐藏；180 / 260ms 时长与位移保持不变。
- v2.7.1 切换滑动实测（175%）：点击齿轮后设置窗口左边缘从 `1926 → 1888`（由右向左滑入约 22 逻辑像素），主面板 `1846 → 1817`（向左滑出）；返回时方向镜像，主面板右上角齿轮与设置界面「打开电量面板」往返均正常。
- v2.7.1 图标与背景实测：设置概览的鼠标 / 键盘图标为 16 逻辑像素（底板 24），轮廓清晰；对话框背景改为在窗口隐藏时预先捕获，重新进入设置与返回主面板均未再把旧界面残影带入毛玻璃。
- v2.6.0 任务栏避让实测（2560×1600 @175%）：面板最终矩形 `1846,949–2539,1495`，工作区底部 1516，保留 21px 间隔；修正后动画位移不累计，窗口不再落到任务栏上。
- v2.6.0 自动启动修复实测：`Install.ps1 -Quiet`（不传 `-NoAutoStart`）退出码 0，`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WirelessBatteryTray` 正确指向安装位置；启动文件夹快捷方式回退创建路径也通过反射烟雾测试并清理。
- 安装/卸载流程验证通过；安装包、源码包均从零解压/构建验证。

## 安装与使用

1. 完整解压 `无线设备电量-安装包-v2.7.1.zip`。
2. 双击 **`安装.cmd`**，在弹出的安装界面里确认或修改安装位置，然后点击「安装」。
   - 默认位置：`%LOCALAPPDATA%\Programs\WirelessBatteryTray`（当前用户可写，无需管理员权限）。
   - 点击「浏览...」选择空文件夹或新建子文件夹；也可以直接编辑路径，例如 `D:\Apps\WirelessBatteryTray`。
   - 安装器不会覆盖非空且不是旧版本的其他文件夹；若选择 `C:\Program Files` 等需要管理员权限的目录，普通权限下会提示失败，请改用可写目录或右键以管理员身份运行安装器。
   - 可勾选「安装完成后启动程序」和「随 Windows 自动启动」。
   - **已安装旧版本时直接运行新版 `安装.cmd` 即可**：会先关闭旧版、替换旧安装目录或清理旧位置，并保留设置/缓存，然后启动新版本；在“设置 → 应用”的已安装应用中仍是同一个「无线设备电量」条目，不会多出一个版本。
   - 需要先退出旧版时，可在旧版托盘图标右键菜单选择「退出」后重新运行安装程序。

   ![v2.7.1 安装界面：可以自由选择安装路径](screenshots/setup-wizard.png)

   > 示例图：在路径框中直接填 `D:\Apps\WirelessBatteryTray`，或点击「浏览...」选择文件夹；两个复选框控制安装后启动与开机自启动。

   静默安装（自动化/脚本）：`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -InstallDir "D:\Apps\WirelessBatteryTray" -Quiet -NoStart -NoAutoStart`。

3. 在 SignPath 签名尚未生效前，首次运行可能遇到 Windows SmartScreen 提示；确认来源可信后选择「更多信息 → 仍要运行」，或使用源码自行构建。正式签名的申请与工作流配置见 [docs/SIGNPATH.md](https://github.com/Eloch007/WirelessBatteryTray/blob/main/docs/SIGNPATH.md)。
4. **Windows 11 常把新托盘图标放进任务栏右下角的 `^`**：
   - 打开 **设置 → 个性化 → 任务栏 → 其他系统托盘图标**，启用「无线设备电量」；或
   - 点开 `^`，把「无线设备电量」拖到任务栏。

### 操作

- **左键任一设备图标**：打开/关闭电量面板（`Esc` 关闭，`F5` 立即刷新）。
- **右键任一设备图标**：打开/关闭面板、立即刷新、开机自动启动、查看未覆盖设备日志（有报告时可用）、退出。
- 面板底部“立即刷新”；设备超过 4 台时在列表区滚轮滚动。
- 面板中：绿色/橙色/红色分别对应 ≥50% / 20–49% / <20%；灰色表示休眠、缓存或等待；蓝色表示充电中。
- 每台设备显示一个环形图标：外圈进度表示该设备上次/当前电量，中央是设备类型轮廓；悬停可看到设备名、完整百分比和状态。

### 未覆盖设备日志（v2.2.0 起）

当接入一个尚未支持电量协议的 2.4G 设备时，程序会自动生成两个诊断文件：

- `%LOCALAPPDATA%\WirelessBatteryTray\uncovered-devices.txt`
- `%LOCALAPPDATA%\WirelessBatteryTray\uncovered-devices.json`

内容包括设备 `VID:PID`、产品与厂商字符串、所有相关顶层 HID 集合（UsagePage、Usage、输入/输出/Feature 报告长度）及实例 ID。它只记录协议识别所需的设备元数据，不采集使用数据。右键托盘图标选择 **查看未覆盖设备日志** 可直接打开文本版；把这两个文件连同设备品牌/型号发给开发者，就能按报告中的 VID/PID 和 HID 集合添加电量协议。

没有遇到未覆盖设备时不会生成新的报告；之前生成的报告会保留，便于回看。已支持的设备、内置 HIDI2C 触摸板和 DJP 虚拟多点触控设备（`001F:BA1C`、`00FF:BACC`）不会被误记为未覆盖设备。

### 数据与隐私

程序不访问网络，不收集或上传数据。数据默认保存在 `%LOCALAPPDATA%\WirelessBatteryTray\`：
- `settings.json`：偏好设置
- `cache.json`：设备上次读数（启动时只作灰色缓存显示，不会当作在线值）
- `app.log`：日志（超过 1 MB 自动轮换）

若 `%LOCALAPPDATA%` 不可写，会依次改用程序旁的 `data\`、`%TEMP%\WirelessBatteryTray\`；可用环境变量 `WIRELESS_BATTERY_TRAY_DATA` 显式覆盖。

### 卸载

- **设置 → 应用 → 已安装的应用 → 无线设备电量 → 卸载**；或
- 运行 `卸载.cmd` / `Uninstall.ps1`（`-Quiet` 静默，`-KeepData` 保留设置缓存）。
- `Uninstall.ps1` 会从卸载注册项的 `InstallLocation` 读取安装位置，因此安装到自定义路径后也能正常卸载。

## 已知限制

- 只支持上表列出的协议；**不存在能读取所有 2.4G 品牌的通用方法**。Logitech、CompX、AULA/MCHOSE 的新增驱动尚未在开发机对应真机验证；其他品牌/协议需继续逐个加入驱动。
- GameSir 目前只实现了 `FF7A:0001` 状态的 7 个 PID；GameSir 的 Cyclone 2、G7 Pro 等使用 `FFF0:0040` 报告 12 的型号尚未加入。
- 某些共享 `3554:FA09` 等接收器的键盘型号不响应 `13 4A` 电量请求（例如 Redragon K673 使用独立的 0x0A 通知）；这类型号会显示「等待设备响应」，需要按型号继续适配。
- “未覆盖设备日志”只记录**候选**设备及 HID 集合摘要，不读取或记录按键/报告载荷，也不代表该设备一定能加入支持；某些接收器本身没有可用的电量接口。
- 不支持蓝牙设备；不支持 Windows 7/8.1 等已停止支持的旧系统（Win32 的 `GetDpiForWindow` 等接口自 Windows 10 1607 起可用）。
- Logitech G 游戏耳机的 `0x1F20` ADC 电压曲线未实现，因此部分耳机不会显示；Logitech 休眠设备若接收器不回应 ping，本次扫描不会列出它（唤醒后下一轮自动出现）。
- 设备休眠时电量是上次缓存，会在界面中用灰色和“休眠/上次读数”明确区分。
- 多台设备时任务栏会相应多出多个图标；如果 Windows 将某个图标收进 `^`，请在任务栏设置中启用（首次出现时程序会自动尝试启用）。
- 当前 Release 仍是未签名构建；仓库已加入 SignPath Foundation 签名工作流和 artifact configuration（见 [docs/SIGNPATH.md](https://github.com/Eloch007/WirelessBatteryTray/blob/main/docs/SIGNPATH.md)）。需要你在 SignPath 完成申请并配置 GitHub Secret/变量后，由 `.github/workflows/signpath-release.yml` 生成签名版本。签名范围内的文件是 `WirelessBatteryTray.exe`、`Install.ps1`、`SetupWizard.ps1`、`Uninstall.ps1`；`安装.cmd` / `卸载.cmd` 目前不在签名清单中。在签名生效前，Smart App Control 仍可能阻止运行。

## 从源码构建

无需 Visual Studio 或 .NET SDK：只需要 Windows 自带的 .NET Framework 4.x `csc.exe` 和 PowerShell。

```powershell
pwsh -NoProfile -File .\build.ps1          # 编译 exe + 运行 131 项单元测试
pwsh -NoProfile -File .\package.ps1         # 生成安装包与源码包到 release\
```

Windows PowerShell 5.1：`powershell -ExecutionPolicy Bypass -File .\build.ps1`。

### 目录

| 路径 | 内容 |
|---|---|
| `src/TrayWindow.cs` | 原生 Win32 窗口、托盘图标、菜单、自动刷新、自绘面板 |
| `src/Win32.cs`、`src/Native.cs` | Win32 / Shell / DWM / SetupAPI / HID 的 P/Invoke 封装 |
| `src/BatteryScanner.cs` | Razer、Evision、GameSir、CompX、AULA、Logitech 自动识别、去重、缓存与省电轮询 |
| `src/GameSirDriver.cs` | GameSir `FF7A:0001` 状态手柄电量请求与解析 |
| `src/CompXDriver.cs`、`src/CompXProducts.cs` | CompX report-8 鼠标协议、101 个 VID/PID 名称表 |
| `src/AulaDriver.cs` | AULA / MCHOSE / Redragon / Cyberlynx BY 接收器 `13 4A` 协议 |
| `src/UnsupportedDeviceTracker.cs` | 未覆盖 HID 候选筛选，生成 `uncovered-devices.txt/json` |
| `src/LogitechDriver.cs` | Logitech HID++ 短/长报文、功能发现、电量功能读取 |
| `src/Drawing.cs`、`src/TrayIconFactory.cs` | 矢量设备图标、环形电量托盘图标与主题适配 |
| `src/Json.cs`、`src/AppSettings.cs` | 无第三方依赖的 JSON、设置与缓存读写 |
| `src/ErrorReport.cs`、`ErrorReport.ps1` | 运行时与安装失败时的错误报告写入 |
| `src/Program.cs`、`src/StartupManager.cs`、`src/Models.cs` 等 | 入口、单实例、启动项、模型 |
| `tests/DriverTests.cs` | 131 项单元测试 |
| `tools/make_icon.py` | 生成 `assets/app.ico`（Pillow，仅开发时） |
| `build.ps1`、`package.ps1` | 构建与打包 |
| `SetupWizard.ps1` | 图形安装界面：选择安装路径、启动/自启动选项，调用 `Install.ps1 -InstallDir` |
| `Install.ps1`、`Uninstall.ps1` | 支持自定义安装位置的安装/卸载脚本；`Install.ps1` 需要 `-InstallDir` 可静默指定目录 |
| `.github/workflows/build.yml` | GitHub Actions CI：构建、测试并上传未签名安装包 artifact |
| `.github/workflows/signpath-release.yml` | GitHub Actions：提交 SignPath 签名、验证签名、重新打包并在 tag 时创建 Release |
| `.signpath/artifact-configurations/windows-authenticode.xml` | SignPath 对 EXE 与三个 PowerShell 脚本的 Authenticode 签名配置 |
| `docs/SIGNPATH.md` | SignPath Foundation 申请、Secret/变量配置与签名发布步骤 |

### 添加新协议

在 `BatteryScanner.Scan` 中新增一个扫描步骤，把读到的设备加入 `found`。`BatteryDevice` 需要 `Key`、`Name`、`Kind`、`Transport`、`Percent`、`Charging`、`Online`、`Stale`、`StatusLine`、`UpdatedUtcTicks`。托盘、面板、排序、缓存和刷新都会自动接入。私有协议请记录资料来源并补充到 `LICENSES.md`。

## 许可与致谢

本项目以 **GPL-3.0** 发布，见 [LICENSE](LICENSE)、[LICENSES.md](LICENSES.md)。
协议参考：BatteryHub（GPL-3.0）、OpenRazer、HaloBattery（MIT）、Solaar（GPL-2.0+）、BrimDeck（Apache-2.0）、mouse_tray。Logitech HID++ 与 GameSir 的格式和功能定义来自这些开源项目的协议事实；详见 `LICENSES.md`。
