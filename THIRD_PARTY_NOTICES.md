# 来源、改动与授权

MiRemote 2.3.2 · 2026-12-14 · Windows x64

本仓库的程序沿用 [GNU GPL v3.0 only](LICENSE.md)。项目以 RC003 Windows 客户端为基础，保留协议与旧配置兼容性。此版本用 Rust 重写蓝牙通信、解码、WASAPI 输出、按键处理与托盘，用 C# 和 WinUI 3 重写设置界面，并增加自检、按键可视化和本地统计。公开版使用通用预设及自行绘制的遥控器示意图。2.3.2 支持本地图片、改进语音诊断和浮层，新增 MSI 及 ZIP 发布流程。

## 上游与协议

- [miaomiaozii/windows-remote-mic-app](https://github.com/miaomiaozii/windows-remote-mic-app/tree/06e617425f8655d9f440466ceb5c470907877313) · GPL-3.0-only。参考 Windows RC003 语音流程、按键与场景模型、旧配置文件格式和用户交互。Copyright (C) 2026 Remote Mic contributors。参见其 [版权声明](https://github.com/miaomiaozii/windows-remote-mic-app/blob/06e617425f8655d9f440466ceb5c470907877313/COPYRIGHT.md) 和 [改动记录](https://github.com/miaomiaozii/windows-remote-mic-app/blob/06e617425f8655d9f440466ceb5c470907877313/apps/windows/rc003/ATTRIBUTION.md)。
- [nijez/open-voice-bridge](https://github.com/nijez/open-voice-bridge) · GPL-3.0-only。上述 Windows 客户端的上游实现，涉及 WinRT BLE、ATVV、Windows Raw Input 和 SendInput。
- [xxb26553663-star/remote-bridge-hub](https://github.com/xxb26553663-star/remote-bridge-hub/tree/8a93f321ac71a602300c6cd77f7256fa4b63068e) · GPL-3.0-only。RC003 的 ATVV UUID、麦克风命令、ADPCM 解码顺序、能力解析和 HID 映射的协议参考，见 [上游第三方声明](https://github.com/miaomiaozii/windows-remote-mic-app/blob/06e617425f8655d9f440466ceb5c470907877313/THIRD_PARTY_NOTICES.md)。本项目没有打包 Frida Gadget 或原项目的 HID 注入组件。

## 资源与交互

- [QL-4/RemoteMapper · ui/app.ico](https://github.com/QL-4/RemoteMapper/blob/2a31ef39be38efd94a0d520f66cfba96375bef7c/ui/app.ico) 是应用和托盘的图标来源，保留原文件。Copyright (c) 2026 QL-4，见 [MIT 许可全文](ui/Icon-LICENSE.txt)。该项目也是遥控器映射和语音联动的参考。兼容该项目 F13–F20 的按键分配，未包含其驱动。
- [RC003.svg](ui/RC003.svg) 是按本项目按键坐标绘制的矢量示意图，随本项目按 GPL-3.0-only 分发。[RC003.png](ui/RC003.png) 为 800 × 800 透明栅格版本，用于 WinUI 和浮层，修改时须同步更新。未包含产品实拍图或厂商标志。
- [Keyviz](https://github.com/mulaRahul/keyviz) 提供键帽、修饰键配色与历史显示的设计参考，浮层由本项目使用 C#、GDI+ 和 WinUI 3 桌面亚克力自行实现。设备标注与应用场景参考 Logitech Options+ 的交互方式，统计页参考 Argus 的概览布局。上述产品的程序代码、字体、图标和截图均未导入。

## 依赖和外部服务

- Rust 直接依赖 [windows-rs](https://github.com/microsoft/windows-rs)、[Serde](https://github.com/serde-rs/serde) 和 [serde_json](https://github.com/serde-rs/json)。精确版本和校验值见 [Cargo.lock](Cargo.lock)。
- UI 使用 [Windows App SDK / WinUI](https://github.com/microsoft/WindowsAppSDK)、[Windows Community Toolkit](https://github.com/CommunityToolkit/Windows) 的 SettingsControls 和 [.NET System.Drawing.Common](https://www.nuget.org/packages/System.Drawing.Common/)。版本见 [MiRemote.csproj](ui/MiRemote.csproj)，各自的许可随 NuGet 包提供。
- 安装包由 [WiX Toolset](https://github.com/wixtoolset/wix) 构建。独立发行包包含 .NET 和 Windows App SDK 运行时，随包许可见 Licenses 目录。
- [VB-CABLE](https://vb-audio.com/Cable/) 和 [微信输入法](https://z.weixin.qq.com/) 可单独安装，各自遵循厂商条款。仓库不分发驱动、输入法或安装程序。
- README 徽章由 [Shields.io](https://shields.io/) 提供，趋势图由 [Star History](https://www.star-history.com/) 提供。这些请求发生在查看文档时。
- Xiaomi、小米及其他商标归其各自所有者。MiRemote 为独立社区项目，与厂商无隶属关系。
