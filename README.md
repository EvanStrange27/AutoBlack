# AutoBlack

[简体中文](README.zh-CN.md) · [Download for Windows](https://github.com/EvanStrange27/AutoBlack/releases/latest/download/AutoBlack-Windows.zip) · [Release notes](https://github.com/EvanStrange27/AutoBlack/releases/latest)

AutoBlack covers each local monitor with a black window while you stream a Windows desktop or step away wearing an Apple Watch. It asks Windows to exclude the cover from capture, so supported capture paths can still show the desktop underneath. The PC stays signed in and powered on. The tray interface is in Simplified Chinese.

## Install and update

1. Download the **Windows ZIP** above, extract it to a writable folder, then run **AutoBlack.exe**. The package targets 64-bit Windows 11 with .NET Framework 4.8.1.
2. The tray shows a gold sun when the desktop is visible and a moon on dark blue when it is covered. Bark notifications use the same icons. Right-click the tray icon and choose **立即黑屏** to cover all local monitors immediately, even with the watch nearby. Choose **恢复显示** or press **Ctrl+Alt+Shift+B** on a physical keyboard to restore the display.
3. For future releases, choose **检查更新…** (*Check for updates*) in the tray. It shows the available version, asks before installing a newer build and restarts a running copy with its launch arguments. This works with the standalone EXE as well. For a manual update, exit from the tray, then extract the latest ZIP over the program folder.

The repository URL is also enough to install or update from PowerShell. Download the release's updater, then run it. The default destination is the current user's Programs folder. To update a portable copy, add **-InstallDirectory** followed by its folder path.

~~~powershell
$repo = 'https://github.com/EvanStrange27/AutoBlack'
$updater = Join-Path $env:TEMP 'Update-AutoBlack.ps1'
Invoke-WebRequest -UseBasicParsing "$repo/releases/latest/download/Update-AutoBlack.ps1" -OutFile $updater
& $updater -RepositoryUrl $repo -Start
~~~

The updater selects the latest stable release and checks the downloaded EXE against GitHub's SHA-256 digest, assembly name and version before replacing the file. On a current installation it exits without replacing anything. If a cover or settings dialog is open, restore the display or close the dialog and retry. The first upgrade from a build predating the updater requires exiting that build from the tray. [Latest standalone EXE](https://github.com/EvanStrange27/AutoBlack/releases/latest/download/AutoBlack.exe) · [SHA-256 checksums](https://github.com/EvanStrange27/AutoBlack/releases/latest/download/SHA256SUMS.txt)

## Choose a trigger

| Trigger | Setup and behavior |
| --- | --- |
| Apple Watch proximity | Enable **Apple Watch 在场检测**. Under **Apple Watch 设置**, start the two-minute pairing window, select the PC from the watch's Bluetooth settings, then use **绑定已配对 Apple Watch…** to bind the paired watch. The PC needs BLE scanning and peripheral advertising support for this pairing method. |
| Moonlight streaming | Enable **Moonlight 串流时自动黑屏**. AutoBlack reads the local Sunshine log and covers the monitors when a client connects. With watch detection enabled, the last disconnect starts a fresh proximity check. The cover stays up until new samples confirm the watch is nearby, including while Bluetooth is unavailable. With watch detection off, local idle and manual covers still apply. |
| Local idle or manual cover | With watch detection off, the default idle delay is 180 seconds. Local input releases an idle cover. **立即黑屏** is available with watch detection on or off and holds the cover until you explicitly restore the display. Use **-IdleSeconds 0** for manual or streaming-only use with watch detection off. |

Watch detection uses Bluetooth signal strength (RSSI). At the defaults, near readings at or above −62 dBm for two seconds qualify as nearby. Once nearby, weak readings at or below −78 dBm for eight seconds, or twenty seconds without a reading above that threshold, qualify as away. Gaps over five seconds restart a consecutive-sample interval. Adjust both thresholds in **Apple Watch 设置 → 信号阈值…**. While watch detection is active, local keyboard activity does not override the presence decision. [Presence rules](WatchPresence.cs)

## Logs, notifications and privacy

Choose **打开日志文件夹** to inspect **%LOCALAPPDATA%\AutoBlack\logs\AutoBlack.log**. Each transition records its time, the reason for covering or restoring, and the duration on restore. Watch events distinguish a sustained weak signal from a signal timeout. The current and previous logs are limited to 1 MiB each.

Bark notifications are optional. Put your own HTTPS push URL on one line in **%LOCALAPPDATA%\AutoBlack\bark-url.txt**, restart AutoBlack and enable **Bark 通知**. A notification includes the computer name, local time and the reason. The group is configurable in the tray. Treat that URL as a secret. The watch binding, local logs and settings belong to each Windows user and survive an application update. Settings are stored under **HKCU\Software\AutoBlack**.

The overlay allows input through and leaves the Windows session unlocked. Check your capture software with a short preview before relying on the effect. AutoBlack does not require an input-blocking driver.

## Command line

Run one instance per Windows session. Exit the running tray instance before using preview or probe mode.

~~~powershell
.\AutoBlack.exe -PreviewSeconds 5
.\AutoBlack.exe -PreviewSeconds 5 -ImagePath "C:\Pictures\cover.jpg"
.\AutoBlack.exe -WatchProbe
.\AutoBlack.exe -IdleSeconds 300
~~~

Probe mode writes **%LOCALAPPDATA%\AutoBlack\watch-probe.csv** for calibration. **-SunshineLogPath** accepts an explicit log path. The source checkout also includes a PowerShell launcher.

## Code origins

| Project | What AutoBlack uses |
| --- | --- |
| Watch Unlock Windows | The pairing implementation in **whyy1/watch-unlock-windows** informed AutoBlack's C# encrypted Heart Rate GATT profile. That upstream project credits **xiaoka520/watch-unlock-windows** at revision **157f8eb** and uses AGPLv3. AutoBlack builds its own Windows pairing, device selection, RSSI state machine and screen overlay. [Upstream lineage](notices/watch-unlock-windows-NOTICE.txt) · [Pairing in AutoBlack](WatchPairing.cs) |
| WristKey | Design reference for watch proximity on Windows. The AutoBlack executable contains its own C# implementation and uses Windows for device resolution. [WristKey](https://github.com/jorjanion/WristKey) |
| Sunshine, Moonlight and Bark | Optional integrations with a separately installed streaming host and client or a user-configured notification service. AutoBlack reads Sunshine's event text and sends Bark's HTTPS payloads. [Detailed provenance and upstream links](THIRD_PARTY_NOTICES.md) |

## Build and publish

Install a Windows 10/11 SDK and the .NET Framework 4.8.1 Developer Pack. Run **Build-AutoBlack.ps1** to build the executable or **New-Release.ps1** to produce the portable ZIP, updater and checksums in **dist**. Both scripts accept **-SdkRoot** and **-FrameworkReferenceRoot**. The public build uses the source files in this repository and Windows platform libraries.

~~~powershell
git clone https://github.com/EvanStrange27/AutoBlack.git
cd AutoBlack
.\Build-AutoBlack.ps1
~~~

To update an existing source checkout, exit the tray app, run **git pull --ff-only**, then build again.

For a new release, update the version in **UpdateLauncher.cs**, commit it, tag that commit **vX.Y.Z**, and push the branch and tag. Run **.\New-Release.ps1 -Publish** with an authenticated GitHub CLI. The script builds the tagged source, attaches its source archive, uploads the binaries and checksums to a draft, and then publishes it. Stable download links and tray updates follow the new release automatically. [Build script](Build-AutoBlack.ps1) · [Release script](New-Release.ps1)

## License

AutoBlack is distributed under the **GNU Affero General Public License, version 3 only** (SPDX **AGPL-3.0-only**). Every public release includes the corresponding source and build scripts in **AutoBlack-Source.zip**. The portable package includes the license and upstream notices. [License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
