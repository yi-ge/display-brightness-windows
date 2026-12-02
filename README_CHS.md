# Display Brightness Windows 版

[English](README.md) · [macOS 版](https://github.com/yi-ge/display-brightness)

在 Windows 通知区域运行，默认调节鼠标指针所在的显示器。支持 Windows 内屏亮度接口、外接屏 DDC/CI 和逐屏软件调光。

## 启动

在[最新发行页](https://github.com/yi-ge/display-brightness-windows/releases/latest)下载 x64 或 Arm64 便携包，解压到固定目录，双击 `DisplayBrightness.exe`。便携包内含 .NET 桌面运行时，使用当前 Windows 帐户运行。在通知区域或「隐藏的图标」中可以找到黄色太阳。需要登录后自动运行时，在菜单中开启 **Start with Windows**。移除程序前关闭该选项，选择 **Exit** 后删除解压目录即可。

在 win-test 的 Windows 11 x64 桌面上完成实测。各功能的验证范围见 [win-test 实测记录](WIN_TEST.md)。Arm64 已构建，Windows 10 LTSC 和 Arm64 的运行验证需对应设备。[微软 .NET 10 系统要求](https://learn.microsoft.com/dotnet/core/install/windows#supported-versions)

## 操作

| 操作 | 用途 |
| --- | --- |
| 键盘原生亮度键 | 默认开启。Windows 传递给应用的标准 HID 亮度键可调光。部分笔记本由系统直接处理厂商专用亮度键。 |
| **Ctrl + Alt + ↓ / ↑** | 全局调暗或调亮。连续按键可逐档调节。 |
| **Ctrl + Alt + Shift + ↑** | 清除所有屏幕的黑屏遮罩和软件调光。 |
| **Controlled display** | 跟随指针或固定到指定显示器。固定屏幕断开时临时使用自动选择，重新接入后恢复固定选择。 |
| 双击托盘图标 | 显示亮度百分比和进度条。 |

最低可见档再调暗会显示全黑桌面，按调亮即可恢复。黑屏时保留显示连接和最后的背光设置。光标、受保护内容或独占全屏画面可能仍可见。镜像输出共用一个桌面，会一起变暗。

外接屏的硬件控制取决于显示器菜单中的 DDC/CI 设置、线材、扩展坞和驱动。软件亮度以当前背光为基准。Windows 仍会接收原生亮度键，笔记本内屏可能和所选外屏同时变化。只调节所选外屏时，可用备用组合键。快捷键冲突会在托盘菜单中标出。

构建命令见 [开发说明](README.md#build)。项目采用 [MIT 许可证](LICENSE)。
