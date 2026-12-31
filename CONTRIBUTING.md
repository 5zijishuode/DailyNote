# 构建和贡献

欢迎用虚构数据重现问题。提交前请阅读[数据范围和隐私](SECURITY.md)。二进制压缩包中的这些说明适用于对应版本的源码包。

## 基本环境

在 Windows 10 或 Windows 11 上使用 .NET Framework 4.8 或兼容更新版，需要 Windows 自带的 WPF 和 `winsqlite3.dll`。编译脚本调用 `Framework64\v4.0.30319\csc.exe`，输出始终为 x64，无需下载 NuGet 包。测试需要可用的 Windows 桌面会话和当前用户的 DPAPI，不依赖办公平台、真实工程、API 密钥或已登录的 Codex。

首次构建使用 [微软发布的 Playwright 1.58.0 Windows x64 包](https://pypi.org/project/playwright/1.58.0/#files)。`Prepare-Feishu.cmd` 调用系统 C# 编译器构建 `tools/FeishuDriver.cs`，核对包的 SHA-256，只将 `playwright/driver/` 下的 Node.js、Playwright Core 和随附许可打进程序。无需 Python 或 npm。更新驱动时同步更新下载地址、摘要和 `Feishu.cs` 的缓存目录版本。

构建机从 `files.pythonhosted.org` 下载一次，之后复用 `artifacts/playwright-1.58.0-py3-none-win_amd64.whl`。离线编译可提前把同名原包放在此处。发布脚本使用新的暂存目录，默认需要联网取得依赖。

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

## 客户端兼容性测试

从当前主分支的源码根目录运行。仅下载 v1.0.0 的程序包或旧源码包不会包含新脚本。

| 环境 | 测试方式 |
| --- | --- |
| Windows 11 x64（Intel / AMD） | 在允许执行本地脚本的 64 位 PowerShell 中运行 `.\Test-Windows.ps1 -RequireWindows11`，原生测试 x64 程序 |
| Windows 11 Arm64 | 同一命令使用 Windows 的 [x64 应用仿真](https://learn.microsoft.com/windows/arm/apps-on-arm-x86-emulation)。GitHub Actions 的 `windows-11-arm` 运行此项 |
| Windows 10 x64 | 使用 `.\Test-Windows.ps1` 复测。指定 `-RequireWindows11` 时会按预期拒绝 Windows 10 |
| Windows Server 2025 x64 | 构建、离线测试和打包使用 `.\Release.ps1`。服务器环境不能通过客户端身份检查 |

脚本核对客户端类型、系统内部版本、处理器架构和 [.NET Framework 版本](https://learn.microsoft.com/en-us/dotnet/framework/install/how-to-determine-which-versions-are-installed)。本地模式会先生成一套新包。测试校验两个 ZIP 的 SHA-256、程序名称、版本和 x64 标记，然后在 `artifacts` 下单独提取程序，验证中文及空格路径下的主窗口可以启动、响应、正常退出。测试只关闭本次启动的实例，失败时请查看终端信息。若系统限制 PowerShell 脚本，可用 `.\Build.cmd test` 单独运行离线用例，无需修改安全设置。

CI 在 [GitHub 托管的两类运行器](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)之间通过本次运行的制品 ID 传递压缩包。Windows 11 任务使用 `-BuildDirectory` 参数，先独立执行 `Build.cmd test`，再测试上游构建的 x64 程序。此参数会运行目录中压缩包内的程序，只能指向可信构建的输出。校验和不能证明来源可信。两个任务都通过后才允许申请签名。

## 代码入口

| 文件 | 职责 |
| --- | --- |
| `src/App.cs`、`Window.xaml`、`Float.xaml` | 主窗、编辑、复制、取消、未保存提醒 |
| `src/Picker.cs`、`Picker.xaml`、`ChatChoice.cs`、`ChatChoice.xaml`、`Workspaces.cs` | 目录发现、选择来源、本机排除清单、摘录预览 |
| `src/TitleIndex.cs`、`Conversation.cs` | 本机只读索引、会话归属与日期区间筛选 |
| `src/Period.cs`、`src/WeekImage.cs` | 本机日期范围、周报长图与 PNG 导出 |
| `src/Evidence.cs` | 有界文档读取、工程信息筛选及遮盖 |
| `src/Core.cs`、`writing.txt`、`schema.json` | 生成指令、结构化结果、引用检查和 Codex 子进程 |
| `src/Preferences.cs`、`Settings.cs`、`Settings.xaml` | 模型设置、DPAPI 与工作区根目录 |
| `src/OpenAiClient.cs` | 官方 API 请求、模型检查、超时和错误映射 |
| `src/Feishu.cs`、`Feishu.xaml`、`Feishu.cjs` | 独立 Edge 扫码、预览、核对与提交 |
| `src/DraftFiles.cs` | UTF-8 草稿和待确认状态 |
| `src/Templates.xaml`、`TemplateEditor.cs`、`Layouts.cs` | 模板编辑、字段插入、本机设置、预览和成稿导出 |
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

## Windows 构建与签名

推送至 `main`、向其发起 PR 或手动运行日常构建时，[Windows build](https://github.com/5zijishuode/DailyNote/actions/workflows/windows.yml) 在 GitHub 托管的 Windows 上执行 `Release.ps1`。普通构建不调用在线模型或签名服务，不上传测试数据和日志目录。`unsigned-test-*` 是短期验证包，公开下载请使用 [Releases](https://github.com/5zijishuode/DailyNote/releases)。本机构建无需配置 SignPath。

### 增减 GitHub Actions 作业

在仓库的「代码 → .github → workflows」中打开对应文件，点击铅笔编辑。

- [windows.yml](https://github.com/5zijishuode/DailyNote/blob/main/.github/workflows/windows.yml) 负责日常构建。`jobs:` 下的 `build:` 和 `win11:` 分别负责 x64 打包测试和 Windows 11 Arm64 兼容性测试。手动签名也会先运行这两项。
- [windows-sign.yml](https://github.com/5zijishuode/DailyNote/blob/main/.github/workflows/windows-sign.yml) 仅供手动签名。`build:` 调用上述工作流，全部通过后才会执行 `sign:` 和 `package:`。
- 新作业与 `build:` 同级。删除作业时，检查其他作业的 `needs:`、输出引用和仓库的必需检查。只增减某个作业内的一条命令时，编辑它的 `steps:` 列表。

### 维护者首次配置

1. 获得基金会批准后，在 SignPath 中关联本仓库的 GitHub 构建来源。按[配置文件](https://github.com/5zijishuode/DailyNote/blob/main/docs/signpath.xml)设置默认制品规则。输入为 ZIP 根目录下唯一的 `DailyNote.exe`。要求产品名 `DailyNote`，产品和文件版本均等于传入的四段式 `version`。签名策略要求人工批准，提交凭据仅有发起请求的权限。
2. 在仓库设置中创建名为 `signpath` 的 Environment，将部署来源限制为 `main` 分支。只在此环境内设置下表中的项目。启用 GitHub 和 SignPath 多因素认证。切勿在仓库、PR、Issue、工作流输入或构建日志中粘贴令牌。

| 类型 | 名称 | 值 |
| --- | --- | --- |
| Environment secret | `SIGNPATH_API_TOKEN` | 仅限本项目的 SignPath 提交凭据 |
| Environment variable | `SIGNPATH_ORGANIZATION_ID` | 获批组织的 ID |
| Environment variable | `SIGNPATH_PROJECT_SLUG` | 获批项目的 slug |
| Environment variable | `SIGNPATH_SIGNING_POLICY_SLUG` | 要求人工审批的签名策略 slug |

### 发起签名

1. 将 `Release.ps1`、程序集版本及发布说明同步至新版本。审查提交、构建脚本、签名策略和待发文件，确认主分支构建通过。签名状态以实际结果为准。
2. 通过 Actions → [Windows signing](https://github.com/5zijishuode/DailyNote/actions/workflows/windows-sign.yml) → Run workflow 选择 `main`。在 `sign_version` 中填写与源码一致、尚未创建标签的版本号（格式为 `X.Y.Z`，不带 `v`）。这次运行会重新构建和测试，再提交同一次运行生成的程序。工作流只读取仓库，不创建标签或发布 Release。
3. 在 SignPath 核对仓库、提交、工作流、文件和版本，确认后手动批准。工作流最多等待一小时。认证失败或超时应先核对原请求，不能用未签名包替换签名版本。
4. 验签任务使用 `-SignedExecutable` 接收返回的文件，不重新编译。只有通过验证才会生成 `signed-review-*`。下载后解压，核对程序签名、两个 ZIP 的 SHA-256 和源码版本，再手动发布。发布说明注明本版本签名状态，并提供标题为 [Code signing policy](CODE_SIGNING.md) 的有效链接。

参见 [SignPath 开源条件](https://signpath.org/terms) 和 [GitHub Actions 接入说明](https://docs.signpath.io/trusted-build-systems/github)。

本项目采用 [MIT 许可证](LICENSE)。请保留版权和许可声明。
