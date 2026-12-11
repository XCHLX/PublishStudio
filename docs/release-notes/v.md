## 下载哪个包

| 包 | 适合谁 | 前提 | 体积 |
|---|---|---|---|
| `PublishStudio-{{VERSION}}-win-x64.zip` | 大多数人 | 便携版解压即用 | 58.8 MB |
| `PublishStudio-{{VERSION}}-win-x64-fd.zip` | 在意体积 | 需 .NET 8 **Desktop** Runtime | 845 KB |
| `PublishStudio-{{VERSION}}-setup.exe` | 想要开始菜单和卸载项 | 安装程序，装到 `C:\Program Files\PublishStudio` | 59.4 MB |

三个包功能一致。包内都带 `使用说明.txt`，开篇按包类型分别讲运行步骤。

## 系统要求

- 64 位 Windows 10 / 11
- 要编译 .NET 项目需要 .NET SDK  ；要编译 Node.js 项目需要 Node.js + npm + nvm

## 已知限制

- 没有代码签名，首次运行会出现 SmartScreen 提示（「更多信息 → 仍要运行」）。

## 升级

- **zip 版**：托盘右键退出 → 用新的 exe 覆盖旧的 → 重新打开。
- **安装版**：直接运行新版 `setup.exe` 覆盖安装，`AppId` 相同会识别为升级。

配置（`%LOCALAPPDATA%\PublishStudio`）和日志都不会丢。
