# 模型接入与故障排查

[返回首页](../README.md) · [数据范围和隐私](../SECURITY.md)

## 在 Windows 11 上运行

Intel 或 AMD 的 64 位电脑请下载 `win-x64.zip`，右键选择「全部解压」，再运行 `DailyNote.exe`。使用 Windows 桌面和 .NET Framework 4.8 或更新版，无需安装开发工具。Windows 11 Arm64 使用系统的 x64 仿真运行同一个包。若运行失败，请注明 Windows 版本、处理器架构以及问题出现在哪一步，无需提供设备名称、账户或工作区截图。

## 选择生成方式

不用编辑配置文件，也不用修改源代码。在右上角「模型设置」中选择一个生成方式。如果已有通过 ChatGPT 登录的 Codex，建议先试第一种。

## 用已登录的 Codex

1. 按 [Codex 官方说明](https://developers.openai.com/codex/cli/)安装或更新，在客户端用 ChatGPT 登录。
2. 选择「Codex 登录」并点「检查登录」。它只运行本机 `codex.exe login status`。成功后点「保存设置」。
3. 回到主界面，先用虚构要点测试一次。生成使用已登录账户的 Codex 额度。

应用优先查找 `%LOCALAPPDATA%\OpenAI\Codex\bin` 下的版本目录，再查找 PATH 中的 `codex.exe`。仅有 `codex.cmd`、Linux 子系统里的安装或浏览器登录时，可能找不到可执行文件。请确认 Windows 版程序来自可信的官方安装。可在终端用 `where.exe codex.exe` 检查 PATH。桌面应用自带的程序不一定在 PATH 中。

登录检查只识别 ChatGPT 登录。若 CLI 使用 API Key 登录，请在 DailyNote 里改选「官方 OpenAI API」，或自行在 Codex 中切换到 ChatGPT 登录。DailyNote 不会代你注销、自动修改登录状态或在失败时切换计费方式。

**检查通过，生成仍失败**。登录检查不验证服务额度和所有命令行参数。生成走 [Codex 非交互命令](https://developers.openai.com/codex/noninteractive/)，需要版本支持临时会话、只读沙箱、结构化输出和相应功能开关。若提示版本不兼容，请更新客户端并重启。请勿为绕过报错移除隔离参数。

## 用官方 OpenAI API

![官方 API 设置页，密钥输入框为空](images/api.png)

1. 登录 [OpenAI 平台](https://platform.openai.com/api-keys)，在自己的项目中创建 API Key，并确认项目有可用额度。API 和 ChatGPT [分别管理账单](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform)。切勿把密钥发给维护者。
2. 打开「模型设置 → 官方 OpenAI API」。模型默认是 [gpt-5-mini](https://developers.openai.com/api/docs/models/gpt-5-mini)，也可填当前项目有权调用、支持 Responses 和[结构化输出](https://developers.openai.com/api/docs/guides/structured-outputs)的文本模型 ID。不要填网址或在模型名中粘贴密钥。
3. 选择密钥来源。如果选择输入密钥，只粘贴密钥本身，不加引号、`Bearer` 或环境变量名。
4. 点「检查模型」，再点「保存设置」。检查只请求[模型信息](https://developers.openai.com/api/reference/resources/models/methods/retrieve)，请求包含密钥和模型 ID，不包含工作要点。检查成功只能说明可访问该模型的元数据。
5. 先用一句虚构要点做实际生成测试。这一步会发送素材，可能产生费用。成功后再换成获准处理的内容。

| 密钥来源 | 使用方式 | 如何清除 |
| --- | --- | --- |
| 仅本次使用（默认） | 仅在当前应用进程中使用，重新启动需再输入 | 关闭所有 DailyNote 窗口 |
| 由当前 Windows 账户加密保存 | 用 Windows DPAPI 加密后保存在本机，留空可沿用。换用户或迁移电脑后可能需要重新输入 | 改用 Codex 并保存，或切换到其他有效来源并保存 |
| 读取环境变量 | 在 Windows 中搜索「编辑账户的环境变量」，在用户变量中添加 `OPENAI_API_KEY`。完全退出后重开应用，必要时重新登录 Windows | 在同一位置删除变量，重开应用。应用不会替你修改操作系统设置 |

环境变量可以被同账户的其他程序读取。不要在公共电脑上保存密钥、提交含密钥的文件或把密钥放进工作要点。如果怀疑密钥已泄露，请立即到[密钥管理页](https://platform.openai.com/api-keys)撤销，检查用量并更换。本地删除不能使已泄露的密钥失效。

### 请求行为

直接请求固定主机 `https://api.openai.com`，不支持自定义中转地址。检查走 `GET /v1/models/{model}`，超时 20 秒。生成走 `POST /v1/responses`，超时 240 秒，使用严格 JSON Schema，`store=false`，上限 8,192 个输出 token。应用不会自动重发付费请求。取消或超时无法保证撤销服务端已收到的请求，重试前请先检查用量。详见[官方 API 指南](https://developers.openai.com/api/docs/quickstart)。

## 常见问题

| 现象 | 优先检查 |
| --- | --- |
| Windows 无法启动 | 确认是 x64 Windows，已完整解压，已安装 [.NET Framework 4.8 或兼容更新版](https://dotnet.microsoft.com/download/dotnet-framework/net48)。未签名程序可能受组织策略限制，可审阅源码并本机构建 |
| 提示配置无法读取 | 设置可能损坏，或根目录格式无效。重新打开「模型设置」，确认生成方式、模型和目录后保存 |
| 401 | 确认密钥属于有效项目且没有撤销，未粘入引号、其他字符或账户密码 |
| 403 | 核对项目访问范围。只有生成权限的受限密钥可能无法查询模型，仍可保存并按需试用。生成本身需要 Responses 写入权限 |
| 404 | 核对模型 ID、项目授权和模型可用性 |
| 400、422 或输出为空 | 核对模型能否接受 Responses 和严格 JSON Schema。换回默认模型试用 |
| 413、上下文超限或回答截断 | 删去重复摘录，减少工作区数，改用「精简」 |
| 429 | 如果提示额度不足，检查项目可用余额与计费。频率过高则稍候重试 |
| 超时、重定向、5xx、网络错误 | 检查网络、系统时间、代理策略与[服务状态](https://status.openai.com/)。不要禁用证书检查。原稿仍在，核对用量后再试 |
| 工程列表为空 | 检查日期、目录层级和排除项。用「添加工程目录」选实际项目，或用「模型设置 → 工作区根目录 → 添加目录」加入它的父目录。可跨盘添加多个，离线盘请接入后刷新。只有对话的工程依赖本机 Codex 索引和会话文件。避免整盘、系统目录、链接或云端占位文件 |
| 对话找不到或仅显示文件夹名 | 本地索引可能缺失、被占用或格式不兼容。检查当前 Windows 用户、`CODEX_HOME` 与工程路径，刷新列表。归档和子会话不参与提取 |
| 只讨论了方案，生成内容很短 | 单独选择「对话摘录」并检查预览。手写补充比较对象、条件、倾向和待验证项。选择「详细」，核对目标值和实测值是否区分 |
| 昨日材料无法再次生成 | 按本机日期重新导入。旧稿需要留存时先另存为文本 |
| 提示排除清单无法读取 | 关闭应用，先备份本机数据，检查 [排除清单](../SECURITY.md) 的文件权限和完整性。恢复前仅使用手写要点，勿直接删除清单 |

更多说明见 [OpenAI 错误码文档](https://developers.openai.com/api/docs/guides/error-codes)。提交问题时只附脱敏后的错误类别、软件版本和虚构复现步骤。
