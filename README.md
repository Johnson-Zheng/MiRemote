<div align="center">

# MiRemote

**把小米 RC003 蓝牙遥控器变成 Windows 语音麦克风和可编程快捷键面板。**

Bluetooth voice input and per-app key mapping for the Xiaomi RC003 on Windows.

[![Stars](https://img.shields.io/github/stars/Johnson-Zheng/MiRemote?style=flat&color=3478f6)](https://github.com/Johnson-Zheng/MiRemote/stargazers)
![Windows x64](https://img.shields.io/badge/Windows-x64-0078D4)
![Rust and WinUI](https://img.shields.io/badge/Rust_%2B_WinUI_3-2.3.2-2b3445)
[![License](https://img.shields.io/badge/license-GPL--3.0--only-23835a)](LICENSE.md)

[下载最新版](https://github.com/Johnson-Zheng/MiRemote/releases/latest) · [从源码构建](#从源码构建) · [首次连接](#首次连接) · [语音输入](#语音输入) · [按键映射](#按键映射) · [排查问题](#排查问题) · [来源与许可](#来源与许可)

</div>

![深色模式的按键配置页，主页键已选中，右侧可为单击、双击、长按分别配置动作](docs/mapping.png)

打开文档，按住麦克风键说话。切到浏览器，用方向键翻页、切换标签。需要调整某个键时，直接点击遥控器示意图，在右侧选择动作。

MiRemote 使用 Rust 处理蓝牙、音频和按键，使用 WinUI 3 提供中文设置界面。语音转写由你选用的输入法或听写工具完成。项目面向 **RC003**，其他外观相似的遥控器未验证。

## 安装与更新

在 [GitHub Releases](https://github.com/Johnson-Zheng/MiRemote/releases/latest) 选择 Windows x64 版本。MSI 和 ZIP 均包含 .NET 与 Windows App SDK 运行时。安装前先从托盘退出旧版。

- **MSI**　为当前用户安装到 `%LOCALAPPDATA%\Programs\MiRemote`，从开始菜单打开 MiRemote。再次安装更高版本可升级程序。卸载时保留个人配置。
- **ZIP**　完整解压到新目录后运行 `MiRemote.exe`。设置与安装版共用，避免同时启动。
- **校验**　用 `Get-FileHash .\MiRemote-2.3.2-win-x64.msi` 对照同一 Release 的 `SHA256SUMS.txt`。版本号请替换为下载的版本。安装包未做代码签名。

安装包不会替你安装或删除声卡驱动，也不会改变 Windows 默认录音设备。

## 先选你的用途

| 目标 | 需要准备 | 第一步 |
| --- | --- | --- |
| 用遥控器操作电脑 | Windows x64、蓝牙 LE、已配对的 RC003 | 在「按键配置」中检测实体按键 |
| 用遥控器输入文字 | 以上设备、虚拟音频线及支持语音的输入法 | 在「语音设置」中选对播放端 |
| 调整样式或预览效果 | 编译后的设置程序 | 在「方案外观」中选择键帽，点击右上角「预览」 |

只用按键时可以跳过虚拟声卡。普通按键映射、输入法快捷键和屏幕提示分别控制。

## 从源码构建

请在 Windows x64 上构建，保留完整的 `dist` 目录。

| 组件 | 用途 |
| --- | --- |
| [Rust](https://rustup.rs/) stable，`x86_64-pc-windows-msvc` | 编译 Rust 工作区 |
| [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/) | 勾选「使用 C++ 的桌面开发」，安装 MSVC x64 工具及 Windows SDK |
| [.NET SDK](https://dotnet.microsoft.com/download) | 构建目标为 .NET 8 的 WinUI 客户端，开发时使用 SDK 10 |
| [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) 和 [Windows App Runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads) | 运行框架依赖版程序。本次验证使用 Windows App Runtime 2.7.2 x64 |

使用带 MSVC 环境的 PowerShell，首次构建需要访问 crates.io 和 NuGet。

```powershell
git clone https://github.com/Johnson-Zheng/MiRemote.git
Set-Location MiRemote
.\build.ps1
.\dist\MiRemote.exe
```

构建脚本先运行 Rust 测试，再编译 `MiRemoteCore.exe` 和 `MiRemote.exe`，最后复制 XAML 资源、图标、预设和许可文件。移动程序时请复制整个目录。重新构建前先从托盘退出正在使用该目录的程序。

## 首次连接

1. 按遥控器说明进入配对模式，在 **Windows 设置 → 蓝牙和设备 → 添加设备** 中完成配对。
2. 打开 `MiRemote.exe`。点击「设备总览」遥控器下方的连接按钮，等待右上角出现「已连接」。
3. 查看自检结果。进入总览时会自动刷新，也可以点右上角的刷新按钮。点击异常项可进入相应设置，底部提供「系统详情」和「运行日志」。
4. 打开「按键配置」，点击右上角的检测图标，按几个实体键核对高亮和次数。检测期间暂停追加映射，Windows 原生键仍可能响应。

程序按设备名称匹配 `MI RC`、`Xiaomi Bluetooth Remote 2 Pro` 和 `小米蓝牙语音遥控器`，需要恰好一台匹配的已配对设备。电量依赖遥控器上报，未获取到数值时显示「—」。

## 语音输入

```text
RC003 麦克风 → 蓝牙 ATVV → Rust 解码 → WASAPI
                                       ↓
                              CABLE Input  播放端
                                       ↓
                              CABLE Output 录音端
                                       ↓
                               输入法或听写工具
```

1. 如果已经有可用的虚拟音频线，直接使用。需要安装时从 [VB-Audio 官网](https://vb-audio.com/Cable/) 获取 VB-CABLE。
2. 在 MiRemote 的「语音设置 → 输出设备」选择 **CABLE Input**。选择实体扬声器会让语音外放。
3. 在输入法或听写工具中选择 **CABLE Output** 作为麦克风。能单独选设备时，保留原来的 Windows 默认麦克风。
4. 若使用 [微信输入法](https://z.weixin.qq.com/)，将两端的语音快捷键和触发方式设为一致。全新配置默认按住左 Ctrl + 左 Alt，增益为 +6 dB。其他软件可以关闭联动，单独接收音频。
5. 在文本框中试说一句。先看 Windows 录音端电平，再检查输入法是否开始听写，这样可以分开判断音频和快捷键问题。

## 按键映射

全新配置默认关闭追加映射。先编辑方案，再打开「按键配置 → 右上角齿轮 → 按键映射」。切换顶部场景只选择编辑对象，运行时按前台应用匹配还需打开「按应用切换场景」。

| 操作 | 基础方案 | 导航方案 |
| --- | --- | --- |
| 主页单击 | 显示桌面 | Tab |
| 主页双击 / 长按 | 未配置 | 显示桌面 / 切换窗口 |
| 菜单单击 | 右键菜单 | Shift + Tab |
| 菜单长按 | 未配置 | 右键菜单 |
| 确认 / 返回 | Enter / 退格 | Enter / 退格 |

- **编辑按键**　点击图上的按键或名称，选择单击、双击或长按，再搜索动作或录制快捷键。麦克风键单独进入语音设置。
- **应用场景**　内置浏览器示例，覆盖 Chrome、Edge 和 Firefox。上下键翻页，左右键切换标签。点加号可选择本机应用，未覆盖的动作沿用通用设置。
- **方案切换**　在「方案外观」另存或切换按键及应用配置。切换前保留上一份快照。语音、映射总开关和浮层偏好独立保存。
- **触发时机**　双击窗口为 300 ms，长按阈值为 550 ms。配置双击后，单击可能需要等待判定。
- **输入限制**　Windows 可能同时处理原生操作。应用没有安装键盘隔离驱动，系统未上报的实体键也无法通过映射补回。可选的麦克风防连发会临时占用键盘 F5，最长 12 秒。
- **返回、音量加减**　部分 RC003 在 Windows 标准键盘驱动下只上报 10 个键。请在按键检测中依次按左右键和这三个键。若只有方向键计数增加，调整弹窗筛选或映射无法恢复缺失的硬件事件。已通过兼容设备驱动转换为 F13、F14、F15 的音量加、音量减和返回可被识别。应用只接收目标遥控器的输入，不安装过滤驱动。

## 屏幕提示与统计

![浅色模式的方案外观页，展示六种键帽和三个可展开的提示设置组](docs/appearance.png)

「方案外观」提供立体、描边、极简、复古、胶囊和终端六种键帽。弹窗使用 WinUI 桌面亚克力，支持浅色和深色，系统关闭透明效果或使用高对比模式时采用实色背景。连续按键会原位更新。点「预览」可以查看遥控器高亮和组合键示例，不会向前台程序发送按键。

| 分组 | 可调项目 |
| --- | --- |
| 位置与动画 | 四种位置、无动画 / 淡入淡出 / 上浮回落、停留 1–8 秒 |
| 尺寸与配色 | 缩放 75%–150%、不透明度 35%–100%、边框、圆角、阴影、修饰键颜色、高对比度 |
| 显示内容 | 按键与手势、动作、应用、遥控器、修饰键和近期按键 |

如果只看到部分按键提示，在「显示按键提示」旁选「全部按键」。此设置只影响已收到的事件。

「使用统计」按今天、近 7 天、近 30 天或全部记录查看使用趋势及常用键。测试与预览从使用次数中排除。快捷键发送失败、启动应用失败等会显示为异常，映射关闭等主动跳过的动作单独统计。执行结果只反映本程序收到的返回值。

## 本地覆盖

个人设置与源码分开，升级后继续使用。修改文件前从托盘退出，重新启动后生效。

- **遥控器图片**　将自用的 800 × 800 PNG 放在 `%LOCALAPPDATA%\MiRemote2\Overrides\RC003.png`。位置与 [示意图](ui/RC003.svg) 对齐，遥控器位于画布中间约 148 × 574 像素区域。设备总览、按键配置和浮层自动使用同一张图。移走该文件即可恢复内置图。
- **个人方案**　在「方案外观」中点另存按钮，将按键和应用场景保存到本机。已保存的个人方案、浮层偏好和语音配置优先于内置示例。升级无需将私人数据复制进仓库。

## 数据与退出

程序将下列数据保存在当前用户的 `%LOCALAPPDATA%\MiRemote2`。从旧版迁移时会读取 `%LOCALAPPDATA%\RemoteMic\RC003` 下相应配置及历史活动。公开仓库仅附通用示例。

| 文件 | 内容 |
| --- | --- |
| `settings.json` | 音频端点、增益、语音快捷键及映射开关 |
| `key_bindings.json`、`app_profiles.json` | 通用按键和应用规则 |
| `schemes.json`、`undo-scheme.json` | 另存的方案及切换前快照 |
| `activity-settings.json`、`activity.jsonl` | 提示偏好、遥控器按键、动作、应用场景和执行结果 |
| `runtime.log`、`state.json` | 运行日志和连接状态 |

历史记录会轮转。「清空」按时间隐藏旧项，原始记录仍可能存在。客户端不将麦克风音频写成录音文件，输入法如何处理语音取决于其自身设置。提交问题前请隐去日志中的用户目录、设备标识和私人应用名称。

关闭设置窗口后，连接服务可以继续在托盘运行。要完全停止服务，右击托盘图标，选择「退出程序」。备份或迁移前建议先退出，再复制配置目录。

## 排查问题

| 现象 | 优先检查 |
| --- | --- |
| 蓝牙已配对但未连接 | 按方向键唤醒设备，确认只有一个匹配项，并退出占用遥控器的其他桥接程序 |
| 能接收按键，语音没有电平 | 核对播放端和录音端方向、麦克风权限和音频端点状态 |
| 有电平但不出字 | 核对输入法的录音设备、快捷键、按住或切换模式 |
| 改了按键却不生效 | 检查映射开关、前台场景和实体键检测结果 |
| 同一虚拟声卡同时显示正常和失败 | 先在设备管理器按连接查看父子关系。保留承载音频端点的设备，避免直接卸载共享驱动包 |
| 启动后退出或资源丢失 | 检查 x64 运行时及 `dist` 中的 XBF、PRI、图标和预设目录 |

## 开发与测试

| 目录 | 职责 |
| --- | --- |
| [src](src) | 核心进程、语音会话、快捷键联动 |
| [ble](ble) | WinRT 蓝牙连接、GATT 通知、ATVV 控制 |
| [audio](audio) | IMA ADPCM 解码、音频处理和 WASAPI 输出 |
| [keys](keys) | Raw Input、手势识别、前台应用匹配、动作发送 |
| [tray](tray) | Windows 托盘和退出控制 |
| [ui](ui) | WinUI 3 设置页、自检、屏幕浮层、统计和预设 |

```powershell
cargo test --workspace --locked
```

硬件验收请另行检查配对与重连、实体按键、麦克风电平、快捷键释放和输入法出字。反馈问题时附上 Windows 版本、遥控器型号、复现步骤和脱敏后的异常行即可。

## 自动构建与发布

[Windows 构建工作流](.github/workflows/windows.yml) 在提交到 main、向 main 提交 PR 或手动运行时执行测试、生成 MSI 与 ZIP，并提取 MSI 核对关键文件。在 Actions 中可下载保留 14 天的构建产物。推送形如 `v2.3.2` 的版本标签后，工作流校验版本与 SHA-256，随后创建公开 Release。仅标签发布任务有写权限。

本地打包用 PowerShell 7 执行 `./packaging/package.ps1`。脚本通过 .NET 工具清单还原 WiX，输出到 `artifacts/v版本号/`。发布前同步更新 Cargo.toml、Cargo.lock、MiRemote.csproj 和 app.manifest。打包时会检查预设与示意图是否和当前提交一致。

## 来源与许可

代码采用 [GPL-3.0-only](LICENSE.md)。本项目是面向小米 RC003 的独立社区实现。

- [windows-remote-mic-app](https://github.com/miaomiaozii/windows-remote-mic-app)、[open-voice-bridge](https://github.com/nijez/open-voice-bridge) 和 [remote-bridge-hub](https://github.com/xxb26553663-star/remote-bridge-hub) 提供 Windows 客户端、配置兼容和协议参考。
- [RemoteMapper](https://github.com/QL-4/RemoteMapper) 提供应用图标，保留 [MIT 许可](ui/Icon-LICENSE.txt)。遥控器图为本项目的 [SVG 示意图](ui/RC003.svg)。
- [Keyviz](https://github.com/mulaRahul/keyviz)、Logitech Options+ 和 Argus 提供交互设计参考。设置页使用 [Windows Community Toolkit](https://github.com/CommunityToolkit/Windows)。

具体引用范围、上游版本、版权及外部组件见 [第三方声明](THIRD_PARTY_NOTICES.md)。

## Star History

<a href="https://www.star-history.com/#Johnson-Zheng/MiRemote&amp;Date">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=Johnson-Zheng/MiRemote&amp;type=Date&amp;theme=dark">
    <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/svg?repos=Johnson-Zheng/MiRemote&amp;type=Date">
    <img alt="MiRemote GitHub Star History" src="https://api.star-history.com/svg?repos=Johnson-Zheng/MiRemote&amp;type=Date" width="100%">
  </picture>
</a>
