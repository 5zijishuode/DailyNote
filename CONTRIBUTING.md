# 构建和贡献

欢迎用虚构数据重现问题。提交前请阅读[数据范围和隐私](SECURITY.md)。二进制压缩包中的这些说明适用于对应版本的源码包。

## 基本环境

在 Windows x64 上使用 .NET Framework 4.8 或兼容更新版，需要 Windows 自带的 WPF 和 `winsqlite3.dll`。编译脚本调用 `Framework64\v4.0.30319\csc.exe`，无需下载 NuGet 包。测试需要可用的 Windows 桌面会话和当前用户的 DPAPI，不依赖飞书、真实工程、API 密钥或已登录的 Codex。

### 快速构建

从源码根目录在命令提示符或 PowerShell 执行以下两条命令。PowerShell 脚本受限的电脑也可使用。

```bat
.\Build.cmd
.\Build.cmd test
```

第一条构建 `artifacts\DailyNote.exe`，第二条编译测试程序并在新建的 `artifacts\qa-*` 目录运行。若 Windows 的安全策略阻止脚本或程序运行，请遵循组织的软件安装规定。

### PowerShell 和 Visual Studio

已允许执行本地脚本的环境可用以下命令。

```powershell
.\Build.ps1
.\Test.ps1
```

`Build.ps1` 支持 `-Destination` 选择可执行文件路径。`Test.ps1` 将合成数据、测试日志和预览图片放在 `artifacts\tests` 下的新目录。测试使用模拟 HTTP，正式版不含测试入口。可选的 `.\Test.ps1 -LiveCodex` 会将**虚构示例**发给已登录的 Codex 并使用该账号额度。它不测试付费 API。请勿把 API Key 作为命令行参数传入。

也可用 Visual Studio 打开 `DailyNote.csproj`。建议安装 .NET 桌面开发负载和 [.NET Framework 4.8 Developer Pack](https://dotnet.microsoft.com/download/dotnet-framework/net48)，使用 x64 的 Release 或 Debug 配置。Test 配置只构建测试程序，完整测试请运行上述脚本。

## 代码入口

| 文件 | 职责 |
| --- | --- |
| `src/App.cs`、`Window.xaml`、`Float.xaml` | 主窗、编辑、复制、取消、未保存提醒 |
| `src/Picker.cs`、`Picker.xaml`、`ChatChoice.cs`、`ChatChoice.xaml`、`Workspaces.cs` | 目录发现、选择来源、本机排除清单、摘录预览 |
| `src/TitleIndex.cs`、`Conversation.cs` | 本机只读索引、会话归属与当日消息筛选 |
| `src/Evidence.cs` | 有界文档读取、工程信息筛选及遮盖 |
| `src/Core.cs`、`writing.txt`、`schema.json` | 生成指令、结构化结果、引用检查和 Codex 子进程 |
| `src/Preferences.cs`、`Settings.cs`、`Settings.xaml` | 模型设置、DPAPI 与工作区根目录 |
| `src/OpenAiClient.cs` | 官方 API 请求、模型检查、超时和错误映射 |
| `src/DraftFiles.cs` | UTF-8 草稿和待确认状态 |
| `tests` | 合成会话库、HTTP 模拟、WPF 交互、回归测试 |

保持与 Windows 自带编译器兼容的 C# 语法。修改资源文件或新增源文件时同步检查项目文件、构建脚本和 `Release.ps1` 的文件清单。测试中请使用隔离目录、虚构内容和模拟响应。改变模型输入时同时核对外发字段、权限、费用提示、取消和失败后原稿是否可恢复。

## 在本机打包

1. 检查版本号、变更记录、许可证和 `docs/images` 中的截图，确认所有示例均为虚构数据。不要用个人配置或真实日报作样例。
2. 在源码根目录运行 `.\Release.ps1`。脚本按固定清单复制文件，检查部分敏感模式，在独立暂存目录运行离线测试和构建，并逐项校验压缩包内容。打包不会访问 GitHub 或上传文件。
3. 只取本次输出的 `artifacts\release-*` 下两个 ZIP 和 `SHA256SUMS.txt`。`artifacts\s-*` 和测试目录为中间产物。校验和用于检查文件一致性，无法代替可信分发渠道和代码签名。
4. 独立解压两个包，确认源码能重新编译、程序可启动，复核截屏和文档。仓库只应包含源码包内 `DailyNote` 目录中的文件。提交前检查 `git status --short` 和暂存差异，切勿提交 `artifacts`、密钥、数据库、个人路径或日志。

示例校验命令可在发布文件所在目录运行，将两项结果与 `SHA256SUMS.txt` 对照。

```powershell
Get-FileHash -Path .\DailyNote-*-*.zip -Algorithm SHA256
```

本项目采用 [MIT 许可证](LICENSE)。请保留版权和许可声明。
