# AutoBlack

[English](README.md) · [下载 Windows 便携版](https://github.com/EvanStrange27/AutoBlack/releases/latest/download/AutoBlack-Windows.zip) · [版本说明](https://github.com/EvanStrange27/AutoBlack/releases/latest)

AutoBlack 在 Moonlight 串流或你戴着 Apple Watch 离开时，为每块本地显示器加上黑色遮罩。程序请求 Windows 在采集时排除遮罩，支持这一机制的远程客户端仍可看到下面的桌面。电脑保持登录和运行，托盘菜单使用简体中文。

## 安装和更新

1. 下载上方的 **Windows 便携版**，解压到有写权限的目录，双击 **AutoBlack.exe**。适用环境为 64 位 Windows 11 和 .NET Framework 4.8.1。
2. 托盘中的金色太阳表示亮屏，深蓝底月牙表示黑屏，Bark 通知也使用对应的图标。右键单击托盘图标，选择 **立即黑屏** 可马上遮住所有本地显示器，即使手表在旁边也会保持黑屏。选择 **恢复显示** 或在实体键盘按 **Ctrl+Alt+Shift+B** 即可解除。
3. 以后在托盘点 **检查更新…**。程序会查询最新稳定版，得到确认后安装并按原启动参数重启。单独下载的 EXE 也支持这个入口。手动更新时，从托盘退出，再把新版 ZIP 解压到原程序目录。

也可以只凭仓库链接安装或更新。下面的 PowerShell 命令将程序装入当前用户的 Programs 目录。更新已有便携版时，额外传入 **-InstallDirectory** 和它所在的目录。

~~~powershell
$repo = 'https://github.com/EvanStrange27/AutoBlack'
$updater = Join-Path $env:TEMP 'Update-AutoBlack.ps1'
Invoke-WebRequest -UseBasicParsing "$repo/releases/latest/download/Update-AutoBlack.ps1" -OutFile $updater
& $updater -RepositoryUrl $repo -Start
~~~

更新器会核对 GitHub 提供的 SHA-256、程序集名称和版本号，然后替换程序。已是最新版时只报告结果。若有遮罩或设置窗口，请先恢复显示或关闭窗口。首次从尚无更新功能的旧版升级时，先从托盘退出旧版。[最新版 EXE](https://github.com/EvanStrange27/AutoBlack/releases/latest/download/AutoBlack.exe) · [SHA-256 校验文件](https://github.com/EvanStrange27/AutoBlack/releases/latest/download/SHA256SUMS.txt)

## 选择触发方式

| 触发方式 | 设置和行为 |
| --- | --- |
| Apple Watch 在场检测 | 开启 **Apple Watch 在场检测**，在 **Apple Watch 设置**中启动两分钟配对，在手表的蓝牙设置中选择电脑，然后回到托盘选择 **绑定已配对 Apple Watch…**。这套配对流程需要电脑支持 BLE 扫描和外设广播。 |
| Moonlight 串流 | 开启 **Moonlight 串流时自动黑屏**。程序读取 Sunshine 日志，在客户端连接时加上遮罩。开启手表检测时，最后一个客户端断开后会重新采样，直到确认 Apple Watch 靠近才自动亮屏。手表离开、没有信号或蓝牙不可用时会保持黑屏。关闭手表检测时，按本机空闲和手动遮罩状态恢复。 |
| 本机空闲或手动遮罩 | 关闭手表检测时，默认空闲 180 秒后遮罩，本机输入会解除空闲遮罩。无论手表检测是否开启，都可以选择 **立即黑屏**，手动遮罩会保持到主动恢复显示。只需手动或串流触发时，可以关闭手表检测并以 **-IdleSeconds 0** 启动。 |

手表检测使用蓝牙信号强度（RSSI）。默认读数达到 −62 dBm 并持续两秒后判为靠近。此后，若读数持续八秒处于 −78 dBm 或更弱，或二十秒未读到高于该阈值的信号，就判为离开。相邻样本间隔超过五秒会重新累计连续采样时间。两项阈值均可在 **Apple Watch 设置 → 信号阈值…** 调整。手表模式下，日常键盘操作不会覆盖在场判定。[判定代码](WatchPresence.cs)

## 日志、Bark 和本机数据

在托盘选择 **打开日志文件夹**，即可查看 **%LOCALAPPDATA%\AutoBlack\logs\AutoBlack.log**。日志记录黑屏原因、亮屏方式和黑屏时长，能区分手表信号持续偏弱与有效信号超时。保留当前和上一份文件，每份上限 1 MiB。

Bark 为可选功能。将自己的 HTTPS 推送地址作为单独一行保存到 **%LOCALAPPDATA%\AutoBlack\bark-url.txt**，重启并开启 **Bark 通知**。通知包含电脑名称、本地时间和触发原因，分组可以在托盘修改。推送地址应当保密。手表绑定、运行日志和设置按 Windows 用户保存，更新程序后会继续使用。设置位于 **HKCU\Software\AutoBlack**。

遮罩允许输入穿透，Windows 会话保持解锁。不同采集软件对遮罩排除机制的支持有差异，可以先运行短时预览确认本地和远程画面。程序无需安装输入拦截驱动。

## 命令行

每个 Windows 会话运行一个实例。使用预览或扫描模式前，先从托盘退出正在运行的实例。

~~~powershell
.\AutoBlack.exe -PreviewSeconds 5
.\AutoBlack.exe -PreviewSeconds 5 -ImagePath "C:\Pictures\cover.jpg"
.\AutoBlack.exe -WatchProbe
.\AutoBlack.exe -IdleSeconds 300
~~~

扫描模式会写出 **%LOCALAPPDATA%\AutoBlack\watch-probe.csv**，便于校准阈值。可用 **-SunshineLogPath** 指定日志位置。源码也提供 PowerShell 启动脚本。

## 上游代码与参考来源

| 项目 | 与 AutoBlack 的关系 |
| --- | --- |
| Watch Unlock Windows | **whyy1/watch-unlock-windows** 的配对实现为 AutoBlack 的 C# 加密心率 GATT 服务提供了参考。上游声明其代码改自 **xiaoka520/watch-unlock-windows** 的 **157f8eb** 修订，并采用 AGPLv3。AutoBlack 仓库内实现了 Windows 配对、设备绑定、RSSI 在场判定和桌面遮罩。[上游来源声明](notices/watch-unlock-windows-NOTICE.txt) · [本项目的配对实现](WatchPairing.cs) |
| WristKey | 开发时调研的 Windows 手表近距离检测方案。AutoBlack 发布的是自己的 C# 实现，使用 Windows 解析并匹配手表设备。[WristKey](https://github.com/jorjanion/WristKey) |
| Sunshine、Moonlight、Bark | 可选的外部串流或通知服务。AutoBlack 读取 Sunshine 的会话日志，并按 Bark 的 HTTPS 接口发送通知。远程客户端、串流主机和 Bark 服务由各自项目分发。[详细来源与上游链接](THIRD_PARTY_NOTICES.md) |

## 从源码构建和发布

安装 Windows 10/11 SDK 与 .NET Framework 4.8.1 Developer Pack。运行 **Build-AutoBlack.ps1** 可构建 EXE，运行 **New-Release.ps1** 可在 **dist** 中生成便携包、更新脚本和校验文件。两者都接受 **-SdkRoot** 和 **-FrameworkReferenceRoot**。构建输入来自本仓库和 Windows 平台库。

~~~powershell
git clone https://github.com/EvanStrange27/AutoBlack.git
cd AutoBlack
.\Build-AutoBlack.ps1
~~~

已有源码工作副本时，从托盘退出程序，运行 **git pull --ff-only** 拉取更新，然后重新构建。

发布新版时，修改 **UpdateLauncher.cs** 中的版本号，提交后打上对应的 **vX.Y.Z** 标签，推送分支和标签，再使用已登录的 GitHub CLI 运行 **.\New-Release.ps1 -Publish**。脚本按标签构建，将对应的源码、二进制和校验文件上传至草稿，上传完成后才公开。仓库首页下载链接和托盘更新会自动指向新版本。[构建脚本](Build-AutoBlack.ps1) · [发布脚本](New-Release.ps1)

## 许可证

AutoBlack 整体采用 **GNU Affero General Public License 第 3 版**（SPDX **AGPL-3.0-only**）。每个正式版本的 **AutoBlack-Source.zip** 包含对应的源码和构建脚本。便携包附带许可证和上游来源声明。[许可证全文](LICENSE) · [第三方来源说明](THIRD_PARTY_NOTICES.md)
