# Display Brightness 1.0.0 · win-test 实测

2026 年 11 月 27 日（北京时间），在 Windows 11 Pro 26H2 x64（`26300.9711`）的交互式桌面上运行 x64 便携版。全局快捷键通过桌面键盘事件触发。屏幕结果通过实际桌面像素和亮度接口回读检查。

| 项目 | 结果 |
| --- | --- |
| CFORCE，DisplayPort | 物理屏的高层 DDC/CI 接口写入并回读 **31% → 25% → 31%**。状态浮层显示百分比和进度条，前台窗口保持焦点。 |
| DDC/CI 黑屏 | CFORCE 经过 **25% → 19% → 13% → 7% → 1% → 0%**。浮层消失后测得黑色像素。按一次调亮恢复画面及 **1%**，随后逐档回到测试起点。 |
| BIAZEK，HDMI | Windows 枚举到 HDMI EDID，软件后备路径实测通过。已核实 Windows 的连接类型和桌面输出，屏幕后方的设备形态未核实。 |
| 软件调光和恢复 | BIAZEK **100% → 94%**，测试色块从 RGB `224,144,80` 变为 `211,136,75`。在 **0%** 处为 `0,0,0`，调亮一次到 **6%** 恢复可见。紧急恢复组合键清除遮罩。 |
| 多屏 | Windows 在单屏与双屏扩展间切换时，运行中的程序自动加入、移除 BIAZEK。软件调光和黑屏期间 CFORCE 的测试像素保持原值。托盘固定 BIAZEK 后，即使指针在 CFORCE，全局快捷键仍调节 BIAZEK。 |
| 权限 | 交互式测试进程使用中等完整性受限令牌，管理员组处于禁用状态。程序注册了三个快捷键和 HID 监听，DDC/CI 实际读写通过。测试机使用自定义的 UAC 配置。 |
| 登录启动 | 使用真实托盘菜单打开和关闭 **Start with Windows**，确认 `HKCU` 启动项写入了带引号的可执行文件路径，关闭后该项移除。 |
| 构建 | .NET 10 SDK 交叉构建 x64 和 Arm64 两个自包含 Windows GUI 可执行文件，九项核心自动检查通过。x64 测试文件与交付包内可执行文件的 SHA-256 一致。发布包未做 Authenticode 签名。 |

待对应环境验证的项目包括标准亮度键的实体按键输入、带 WMI 亮度接口的内屏、物理拔插、开机或注销后实际登录触发、Windows 10 和 Windows Arm64。win-test 的 HID 原生监听注册成功，内屏亮度接口未返回设备。ToDesk 虚拟显示适配器已安装，本次没有活动的虚拟桌面输出。HDMI 上验证的软件回退与 ToDesk 虚拟显示适配器是两个独立记录。

2026 年 12 月 2 日使用同一个 x64 可执行文件验证了 Synergy 转发。测试机上的 Synergy 3.9.1 Windows 客户端使用本地补丁，把 Mac 键盘的调暗和调亮键转换为本应用的全局快捷键。两次按键均显示亮度浮层，通过 DDC/CI 把外屏亮度从 **43% → 37% → 43%**。这次测试覆盖 Synergy 转发后的全局快捷键路径。

x64 实测可执行文件 SHA-256

```text
a432292e2e5894707b9a80ba4224c1dc63563e247005cbd0a622418e022038e7
```

验证参考：[Windows DDC/CI 接口](https://learn.microsoft.com/windows/win32/api/_monitor/) · [Windows 显示路径查询](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-querydisplayconfig) · [HID 亮度键](https://learn.microsoft.com/windows-hardware/drivers/hid/display-brightness-control)
