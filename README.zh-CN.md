# BT Charge Indicator

[English](README.md) · [Русский](README.ru.md) · [设备兼容性](docs/COMPATIBILITY.md)

在 Windows 10/11 的系统托盘中查看蓝牙耳机、鼠标、键盘和手柄的电量。[下载最新稳定版](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest)。以下介绍的是 2.0 预览版。

## 快速开始

1. 先退出旧版本，再运行 BTChargeIndicator.exe。
2. 单击托盘图标打开设备面板，右键打开菜单，双击打开 Windows 蓝牙设置。
3. 在「设置 → 常规 → 语言」中选择简体中文、Русский、English 或跟随系统。

![设备设置示例](docs/settings-zh-CN.png)

## 桌面小组件和外观

从托盘菜单打开桌面小组件。拖动标题栏可移动窗口，点击图钉可置顶。设置中可以开启紧凑模式或重置位置。灰色电量表示上次的读数。外观支持跟随系统、浅色、深色、森林、紫莓和晨曦。

## 历史记录和提醒

历史记录在本机最多保留 90 天。可按时间查看充放电曲线、每小时平均耗电、左右耳耗电和最近使用时长。预计剩余时间和充满时间取决于最近的测量数据。导出 CSV 包含所选时段的全部读数。

在「通知」中可以开启剩余 30 分钟提醒、左右耳电量差达到 15 个百分点时的提醒和定时免打扰。起止时间相同表示全天免打扰。在「设备」中可以分别设置各设备的提醒声音。

感谢 [kewell6688](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/pull/12) 提供简体中文翻译初稿。
