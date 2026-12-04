# AutoBlack 的发布和更新

完成功能开发或修复后，按以下顺序交付。

1. 在 `UpdateLauncher.cs` 中递增版本号，用 `Build-AutoBlack.ps1 -OutputPath` 将候选 EXE 构建到测试目录，验证本次改动。
2. 测试通过后，将对应源码和资源提交并推送到 GitHub，同时推送匹配的 `vX.Y.Z` 标签。用 `New-Release.ps1 -Publish` 发布最新稳定版，或先用 `-Draft` 上传草稿，复验发布包后将它设为最新稳定版。
3. 从正在运行的 `AutoBlack.exe` 确定安装目录，用 `Update-AutoBlack.ps1 -InstallDirectory <安装目录>` 从 GitHub 更新该实例。确认进程已按原启动参数重启，版本号和 EXE 的 SHA-256 均与发布资产一致。
