# 数据范围和隐私

DailyNote 面向单个 Windows 用户。使用前请确认组织允许把相应工作材料交给所选模型服务处理。没有授权的内容请勿导入或粘贴。

## Privacy policy

DailyNote previews excerpts from selected local files and Codex conversations. Generating a draft sends the notes and selected excerpts to the configured Codex or OpenAI API service. Checking API access sends the credential and model identifier without report material. Settings can be stored locally, and saved reports are plain text. Templates and PNG rendering run locally. Weekly images include the visible report text, dates and optional daily excerpt counts. The optional Feishu integration uses an isolated Edge profile. Only explicit confirmation in the preview sends the displayed fields to Feishu, which may autosave them before submission. The application sends no user reports, credentials or project files to the project maintainer, GitHub Actions or SignPath. See [OpenAI's privacy policy](https://openai.com/policies/privacy-policy/) and [API data controls](https://developers.openai.com/api/docs/guides/your-data).

签名服务只参与发布流程。程序运行时不会把用户的日报、工作区或密钥发送给项目维护者、GitHub Actions 或 SignPath。服务端数据处理参见 [OpenAI 隐私政策](https://openai.com/policies/privacy-policy/)。软件的发布与验证方式见 [Code signing policy](CODE_SIGNING.md)。

## 从选择到生成

| 阶段 | 实际处理 |
| --- | --- |
| 打开或刷新工作区 | 本机读取候选目录和文件元数据，用只读方式查询 Codex 会话索引。此时不提取未勾选工程的文件正文和对话正文 |
| 勾选来源 | 本机提取所选目录下日期范围内的文件片段、对话片段，供预览和编辑。排除会跳过目录及其子目录。查看「已排除」时可显示相应标题与路径 |
| 检查登录或模型 | Codex 仅检查本机登录状态。官方 API 查询模型，发送密钥和模型 ID。两种检查均不附上日报素材 |
| 生成日报或周报 | 向所选服务提交写作要求、输出格式、手写要点、建议开关、项目序号、材料日期和导入后的摘录。模型输入不会额外拼入工作区绝对路径或侧栏标题 |
| 保存或复制 | 另存的文本是明文。复制后内容可进入系统剪贴板历史、云同步和其他有权访问剪贴板的程序。保存和复制不会触发飞书操作 |

自动过滤只覆盖部分凭据、路径、链接、邮件和常见敏感文件。**摘录可能含文件名、相对路径、内部项目代号、测量数据和个人信息。手写要点及自行编辑的内容会按输入发送。** 发送前有疑似密钥拦截，但不能保证发现所有秘密。请逐项核对，也不要把含有诱导指令的材料直接交给模型。输出可能出错，应由本人审核。

## 飞书汇报

- 扫码和模板检查仅在用户点击对应按钮时访问飞书。网页由独立的 Edge 会话打开，程序不读取或导出 Cookie、密码、验证码。检查会在本机读取账号、表单、接收范围及当期记录，无需提供 OpenAPI 密钥。
- 只有确认提交时，才将核对过的正文通过标准输入交给本机 Node 助手并填入飞书。手写要点、工作区摘录、模型配置不会作为单独字段加入。正文可能含敏感信息，请先确认接收范围。即使最终提交失败，飞书也可能已经保存部分草稿。
- `%LOCALAPPDATA%\DailyNoteOSS\Feishu` 内包含程序释放的网页助手、上次预览的模板名、可选的依赖和独立的 `daily-edge-profile`。浏览器配置可能含登录状态、缓存和汇报数据，切勿打包或分享。要切换账号，请退出应用，确认该独立会话已关闭，移除该配置目录后重新扫码。此操作不会删除飞书服务器上的记录。
- 请使用可信的 Node.js 和 Playwright Core。助手优先使用上述目录下的依赖，也支持 `%USERPROFILE%\.feishu-daily-mcp\node_modules\playwright-core`。不会导入技能的浏览器配置、密钥或历史日报。

## 工作区与日期

- 默认日报只查今天，周报查含今天的近 7 天。可按本机日期选择其中一段连续时间。切换范围不会自动读取新增工作区。跨日会话按每条消息的本机时间筛选，工程文件只按最后修改时间筛选。文件正文可能包含历史数据。
- 周报的自定义模板保存在本机 `weekly-templates.json`。周报图片仅在本地绘制。分享前请核对正文和可选的每日素材数量，复制图片受系统剪贴板历史和同步设置影响。文本草稿不保存原始摘录，重新打开后不恢复素材图。周报不能通过内置的飞书日报入口提交。

- 默认检查本机「文档」中的 `Codex`，并在本地固定盘或可移动盘上识别 Codex 索引中活跃会话及按日期分组的具体工程。原目录缺失时只允许按索引与会话头的确切路径和 ID 读取所选本机对话。可额外保存最多 32 个本地根目录。单次添加工程目录仅保留在当前应用内。移除根目录不会阻止索引发现某个工程，请用「排除」隐藏私人项目。目录选择以实际磁盘路径为准。同一目录有多条候选对话时，先选择具体标题。仅在本机保存本次选择的会话标识，刷新不增加已选范围。手动添加的工程被排除后，再添加原目录可找回恢复入口。姓名、私人项目名也可能出现在其他工程的内容里。
- 排除按目录标识执行，保留绝对路径和根目录相对路径的散列。不同根目录下的同名相对路径可能一起被排除。重命名、复制或更换根目录后应重新确认。同一文件复制到其他路径时不会按内容追踪。
- 读取本机 `CODEX_HOME` 或用户目录下的 `.codex` 中的 `state_*.sqlite` 与 `sessions`。仅将目录、会话标识与会话头同时匹配的本地对话正文作为候选。仅凭同名路径的跨盘推测只提供显示标签。旧路径是已知根目录下的本地项目目录联接时，程序核验联接目标、目录名、日期层级和会话 ID，匹配后才允许读取所选对话。FPGA 关联依据文件元数据推测，用于分组显示和合并同组已选素材。各目录必须单独勾选，展开不会读取文件正文，关联关系不会转移对话归属。应用不读取 Codex 登录凭据文件来获取 API Key。
- 会话索引和记录格式是实现细节，升级后可能变化。尽量只保留所选日期内的发言与正式回复，过滤系统和工具事件。截断、附件、过长消息、未同步的记录和时钟差异会影响可见内容。应用不会对截图做 OCR。
- 文件按本机最后修改时间筛选。选取部分报告、Markdown、文本、Office 文档、表格和源码标识符。代码文件以名称和标识符为主，部分二进制文件只参与变更统计。不会执行工程脚本或 Office 宏。扫描期间仅统计候选并保留文件信息，每个工程每天择优保留最多 4,096 个候选用于后续摘录。过深目录、不可用文件、依赖目录、部分敏感名称、链接和云端占位内容可能被跳过。
- 去重在本机进行，只比较同组已选目录中提取的文件片段，保留不同的验证结果。目录名和推测关系不会作为独立字段发送。删除预览中的敏感信息后仍请核对其他文件、摘录和对话。刷新会重新提取素材。
- 每个目录默认摘取约 16,000 字符对话、18,000 字符文件资料。同一工程最多选 24 条对话。每条会话从尾部向前检查最多约 256 MiB，每条会话最多保留 1,000 条候选消息或约 100 万字符用于抽样。总摘录上限 48,000 字符，另有 8,000 字符手写要点。生成前复查日期。所选范围超出近七天时，需重新选择日期并导入。排除规则变更可能使已有摘录失效。

## 模型与密钥

**Codex 登录**。使用本机 `codex.exe`，仅支持应用能识别的 ChatGPT 登录状态。输入通过标准输入传递，不放进命令参数。会创建临时目录写入输出格式，结束时尝试清理。生成以临时会话、只读沙箱和禁用搜索等选项运行。子进程不会继承 `OPENAI_*` 和除 `CODEX_HOME` 外的 `CODEX_*` 环境变量。Codex 会自行使用登录状态，服务端处理和客户端记录遵循对应设置及[官方说明](https://developers.openai.com/codex/noninteractive/)。请确保本机程序及 PATH 可信。

**官方 API**。仅向 `https://api.openai.com` 发出模型查询和生成请求，禁止自动跳转，不支持自定义 Base URL，不配置外部工具。生成设置 `store=false`。这不能保证服务端零留存，具体取决于组织设置及 [OpenAI 数据控制政策](https://developers.openai.com/api/docs/guides/your-data)。系统代理和组织网络策略仍然生效。取消只停止本机等待或处理，已送达的请求可能计费。

**本机数据**。应用不自动保存日报历史，不主动收集使用统计。设置目录为 `%LOCALAPPDATA%\DailyNoteOSS`。

| 文件 | 内容及注意事项 |
| --- | --- |
| `templates.json` | 当前所选模板和自定义格式保存在本机，包含手工输入的固定文字。不要把凭据或不适合长期留存的信息写入模板。预览、复制和导出在本地执行，生成请求不附带模板。 |
| `settings.json` | 生成方式、模型 ID、密钥来源、额外根目录等。额外根目录是明文。只有选择加密保存时才写入密钥密文 |
| `private-folders-v2.txt` | 本地排除标识和版本头。散列不能保证目录匿名。损坏时会停止扫描 |
| `private-folders-v2.txt.lock` | 协调多个窗口同时更新排除清单的锁文件 |

Windows 加密保存采用 [DPAPI CurrentUser](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata?view=netframework-4.8.1)，同账户下的其他程序仍可能解密。仅本次使用的密钥会存在于应用进程内存中。使用环境变量时由系统管理该变量。任何方式都不应把密钥发给项目维护者。

要停止使用已保存的密钥，可切回「Codex 登录」并保存，关闭其他实例。要彻底重置本机设置，关闭全部实例并在备份后移走上述目录。重置会同时移除排除规则，下一次使用前请先重新排除私人项目。另存的报告、系统环境变量和服务端密钥需分别管理。

## 反馈问题

普通故障请提供系统版本、应用版本、生成方式、错误类别和最小虚构复现步骤。不要上传真实日报、聊天、项目文件、错误原始响应、凭据、会话数据库、设置目录、未打码截图或内存转储。

若发现可能导致隐私泄露的缺陷，请优先使用仓库的私密安全报告渠道。如该功能尚未启用，可只向维护者请求私下联系渠道。不要把可识别个人或企业的信息放在公开 Issue 中。已泄露的密钥请直接在发行方处撤销。
