# AutoBlack provenance

[English README](README.md) · [简体中文](README.zh-CN.md)

## Apple Watch pairing and presence

**Watch Unlock Windows** is the implementation reference for the pairing profile. The Windows PC temporarily advertises the standard Bluetooth Heart Rate service (0x180D). A protected Heart Rate Measurement characteristic (0x2A37) and a Body Sensor Location characteristic (0x2A38) let the user pair from the watch. AutoBlack implements that technique in C# using Windows GATT APIs. Its pairing window, device binding, RSSI thresholds, timeout rules and display actions are part of this repository. The development references included the upstream Rust pairing, paired-device and advertisement modules. [Upstream pairing source](https://github.com/whyy1/watch-unlock-windows/blob/1316b20d068c8196dc571b3bde58ac5229ab85fd/backend/crates/watchd/src/pairing.rs) · [AutoBlack pairing](WatchPairing.cs) · [AutoBlack presence rules](WatchPresence.cs)

The upstream authors identify **whyy1/watch-unlock-windows** as a modified version of **xiaoka520/watch-unlock-windows**, imported at commit **157f8eb38cc03514f4b01bdf75dd8397c6604a44**, and distribute it under GNU AGPLv3. Their notice also credits watch-unlock-linux for an IRK verification algorithm in their project. AutoBlack uses Windows to resolve and match the paired device. The upstream Rust crates, credential providers and IRK verification module are not part of this distribution. The upstream notice and license are preserved here. [Original revision](https://github.com/xiaoka520/watch-unlock-windows/tree/157f8eb38cc03514f4b01bdf75dd8397c6604a44) · [Upstream notice](notices/watch-unlock-windows-NOTICE.txt) · [Upstream license](notices/watch-unlock-windows-LICENSE.txt)

**WristKey** was surveyed as another design for watch proximity. Its repository offers MIT or Apache-2.0 licensing. Its source files, daemon and credential provider are absent from the AutoBlack build. [WristKey](https://github.com/jorjanion/WristKey) · [MIT](https://github.com/jorjanion/WristKey/blob/main/LICENSE-MIT) · [Apache-2.0](https://github.com/jorjanion/WristKey/blob/main/LICENSE-APACHE)

## Runtime interoperability

| Project | Relationship to AutoBlack |
| --- | --- |
| [Sunshine](https://github.com/SunshineStream/Sunshine) and [Moonlight](https://moonlight-stream.org/) | A separately installed Sunshine host writes streaming events to its log. AutoBlack's C# reader interprets connection, disconnection and timeout events. Moonlight runs on the client. [Host event source](https://github.com/SunshineStream/Sunshine/blob/14ffa6fdaa53f7b51512be2b3d24f3939695403c/src/stream.cpp) · [Local reader](SunshineSessionLog.cs) |
| [Bark](https://github.com/Finb/Bark) and [bark-server](https://github.com/Finb/bark-server) | AutoBlack's optional C# client sends JSON over HTTPS to the user's configured Bark endpoint. The mobile app and server are distributed separately. [Local client](BarkNotifications.cs) |

## Build and contents

The overlay, tray menu, local log, input observation and release updater are maintained in this repository. The Windows SDK and .NET Framework supply the Win32, WinRT and WinForms interfaces. All executable source inputs are listed in the build script. The notification PNG is the 256-pixel image from the project's own executable icon. Input-filter drivers evaluated during development are outside the distribution. [Build script](Build-AutoBlack.ps1) · [Application icon](assets/autoblack.png)
