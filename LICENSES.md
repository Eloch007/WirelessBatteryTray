# 许可与致谢 / Licenses and acknowledgements

## 本项目

Copyright © 2026 WirelessBatteryTray contributors.

本项目以 **GNU General Public License v3.0** 发布。完整许可文本见 [LICENSE](LICENSE)。

This project is distributed under the **GNU General Public License v3.0**. See `LICENSE` for the full text.

## 协议参考与致谢

2.4G 无线接收器使用各家厂商的私有 HID 协议。本项目的驱动代码依据以下公开实现所记录的协议事实重新编写，并按 GPL-3.0 的要求在此致谢：

- **[BatteryHub / Wireless-Device-Battery-Monitor](https://github.com/ferloom/Wireless-Device-Battery-Monitor)** — GPL-3.0。
  Razer 90 字节 Feature Report 协议（class `0x07` / id `0x80` 电量、`0x84` 充电，TID、校验与重试逻辑）；
  Evision/VGN/VXE/ATK 2.4G 键盘协议（`04 SL SH 1A VV`，回复 `04 SL SH 1A .. PP ST`，接收器与线缆 PID，型号列表及 10 分钟/2 分钟轮询节奏）。
  本项目的 Razer 与 Evision 驱动因此按 GPL-3.0 发布。
- **[HaloBattery](https://github.com/HeyOkay/HaloBattery)** — MIT。
  Evision 键盘电量请求/回复格式的开源观察记录。
- **[BrimDeck](https://github.com/MoFeng2223/BrimDeck)** — Apache-2.0。
  GameSir `FF7A:0001` 状态手柄的电量报告格式与周期请求资料。
- **[Device-Battery-Info](https://github.com/PyFlat/Device-Battery-Info)**（PR 6）、
  **[womier-l65-linux](https://github.com/deepan-alve/womier-l65-linux)**、**[sanshoku](https://github.com/ushineko/sanshoku)**。
  AULA/MCHOSE/Redragon/Cyberlynx BY 接收器的 `13 4A` 电量请求、回复、校验和与接收器 PID 资料；
  BatteryHub 的 `aula.rs` 汇总了这些协议事实。
- **Linux kernel `hid-pulsar` 驱动** — GPL-2.0+；
  **[vxe-r1-pro-max-battery](https://github.com/S1berla/vxe-r1-pro-max-battery)** — MIT；HaloBattery。
  CompX report-8 鼠标的 `08 03` / `08 04` 查询帧、校验和与 101 个产品 VID/PID 表（经 BatteryHub `compx.rs` 整理）。
- **[OpenRazer](https://github.com/openrazer/openrazer)** — GPL-2.0。
  Razer 无线设备 Feature Report 电量协议及设备列表的原始公开实现。
- **[Solaar](https://github.com/pwr-Solaar/Solaar)** — GPL-2.0+。
  Logitech Unifying / Bolt / LIGHTSPEED 接收器的 HID++ 设备索引、配对与功能发现协议资料。
  `LogitechDriver.cs` 依据 HID++ 的 `0x1004` UnifiedBattery、`0x1000` BatteryStatus、`0x1001`
  BatteryVoltage 和 HID++ 1.0 的 `0x0D`/`0x07` 寄存器规范实现；锂离子电压曲线取自 BatteryHub。
- **[mouse_tray](https://github.com/Fan4Metal/mouse_tray)**。
  用于交叉核对 Razer 的 Transaction ID、电池原始值换算（0–255）与型号 PID；本项目未复制其 Python 代码。
- **[bluetooth_classic_battery_windows](https://github.com/SpartanX1/bluetooth_classic_battery_windows)**。
  早期调研阶段阅读过经典蓝牙 HFP 电量实现；最终版本按需求只保留 2.4G 接收器支持，未包含蓝牙代码。

协议名称、USB VID/PID 和产品名称属于其各自的权利人。本项目与 Razer、VGN、VXE、ATK、Telink 等厂商无关联，也未获得其背书。

## 运行库

本程序使用 Windows 自带的 .NET Framework 4.x、Win32/GDI+、SetupAPI 与 HID API，不随安装包分发任何第三方 DLL 或运行库。

The application uses only components built into Windows (.NET Framework 4.x, Win32/GDI+, SetupAPI and the HID API). No third-party runtime binaries are bundled.
