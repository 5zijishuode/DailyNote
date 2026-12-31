using System; // 本机时间与应用目录
using System.Diagnostics; // 启动独立的网页助手
using System.IO; // 保存内嵌脚本和模板名
using System.IO.Compression; // 首次使用飞书时解开内嵌驱动
using System.Linq; // 定位 Node 和整理正文
using System.Text; // 通过管道传递中文
using System.Threading.Tasks; // 等待扫码时保持窗口响应
using System.Web.Script.Serialization; // 只交换结构化请求和结果
using System.Windows; // 模态窗口
using System.Windows.Controls; // 模板、正文和操作按钮
using System.Windows.Markup; // 加载内嵌界面

namespace DailyNote
{
    internal sealed class Feishu // 一次打开对应一份不可编辑的草稿快照
    {
        internal readonly Window View; // 由主窗口以模态方式打开
        readonly Button login, check, submit; // 分开登录、预览和真实提交
        readonly TextBox rule, body; // 模板名称允许修改，正文只读
        readonly TextBlock target, status; // 显示发送对象与操作结果
        readonly string[] draft; // 主窗口的三个原始栏目
        readonly string blocked; // 旧稿、示例和待确认稿只能登录
        readonly string folder = Path.Combine(Preferences.Folder, "Feishu"); // 不与模型配置混用
        string[] values; // 预览和填表共用同一组正文
        string ticket; // 本次预览的日期、模板、收件人和失效时间
        bool busy; // 等待网页期间禁止并发操作

        sealed class Reply // 网页助手只返回展示内容和预览凭据
        {
            public string message { get; set; } // 中文结果提示
            public string target { get; set; } // 日期、账号、模板及接收范围
            public string ticket { get; set; } // 只有预览通过才会生成
            public int columns { get; set; } // 两栏或三栏
            public bool finished { get; set; } // 已点击提交或结果不明时锁定本窗口
        }

        // 打开窗口时只读本机模板名和草稿，不访问飞书。
        internal Feishu(Window owner, string[] draft, string blocked)
        {
            View = (Window)XamlReader.Parse(Assets.Read("Feishu.xaml")); // 使用随程序发布的界面
            View.Owner = owner; // 关闭后回到原稿
            View.Height = Math.Min(View.Height, SystemParameters.WorkArea.Height - 12); // 适应小屏幕
            this.draft = draft; // 保留原三栏，切换模板时重新映射
            this.blocked = blocked; // 登录成功也不能跳过原稿状态
            login = (Button)View.FindName("Login"); // 独立扫码入口
            check = (Button)View.FindName("Check"); // 只读取飞书模板
            submit = (Button)View.FindName("Submit"); // 唯一提交入口
            rule = (TextBox)View.FindName("Rule"); // 必须与飞书模板名称一致
            body = (TextBox)View.FindName("Body"); // 展示最终分栏内容
            target = (TextBlock)View.FindName("Target"); // 供本人核对接收范围
            status = (TextBlock)View.FindName("Status"); // 操作进度及失败原因
            string path = Path.Combine(folder, "rule.txt"); // 仅记住上次核对成功的模板名
            if (File.Exists(path)) // 首次使用保留默认名称
            {
                try { rule.Text = File.ReadAllText(path); } // 模板名称按 UTF-8 读取
                catch (IOException) { rule.Clear(); } // 读取失败要求重新填写
                catch (UnauthorizedAccessException) { rule.Clear(); } // 无权限时不猜模板
            }
            rule.TextChanged += ResetPreview; // 改名立即作废上次预览
            login.Click += Run; // 扫码不需要有草稿
            check.Click += Run; // 只检查，不写入表单
            submit.Click += Run; // 明确点击后才发送正文
            View.Closing += PreventClose; // 不在点击提交过程中中断回执检查
            ResetPreview(null, null); // 初始只显示本机三栏
        }

        // 用户关窗时保护进行中的操作，扫码可直接关闭本次 Edge 窗口取消。
        void PreventClose(object sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = busy; // 网页操作有超时上限，结束后即可关闭
        }

        // 模板或账号变化时撤销提交资格，恢复本地草稿显示。
        void ResetPreview(object sender, TextChangedEventArgs e)
        {
            ticket = null; // 不能沿用旧收件人
            submit.IsEnabled = false; // 必须重新核对
            check.IsEnabled = blocked == "" && !String.IsNullOrWhiteSpace(rule.Text); // 未就绪时只允许登录
            target.Text = "本地草稿  ·  按飞书栏目填写，不套用复制模板"; // 尚未读取远端收件人
            body.Text = Draft.All(draft[0], draft[1], draft[2]); // 不更改原稿
            status.Text = blocked == "" ? "首次使用请扫码登录。填写飞书中的模板全名，再读取模板核对正文。" : blocked; // 说明下一步
        }

        // 映射最终正文时保留原稿，双栏模板把协助事项并入今日总结。
        internal static string[] MapFields(string[] draft, int columns)
        {
            var mapped = draft.Take(columns).Select(x => x.Trim()).ToArray(); // 保留段落内部换行
            if (columns == 2 && !String.IsNullOrWhiteSpace(draft[2])) // 双栏没有单独的协助输入框
                mapped[0] = (mapped[0] + "\r\n\r\n" + Draft.Names[2] + "\r\n" + draft[2].Trim()).Trim(); // 保留协助事项的标题
            return mapped; // 预览和提交共用这一份正文
        }

        // 读取模板后显示真实接收范围和分栏预览，保存成功才允许提交。
        void Preview(Reply result)
        {
            values = MapFields(draft, result.columns); // 按刚读到的表单结构排版
            body.Text = String.Join("\r\n\r\n", values.Select((v, i) => Draft.Names[i] + "\r\n" + v)); // 逐栏核对，即使内容为空
            body.ScrollToHome(); // 从第一栏开始审阅
            target.Text = result.target; // 同时显示日期、模板和收件人
            Preferences.AtomicText(Path.Combine(folder, "rule.txt"), rule.Text.Trim()); // 不缓存正文、用户或收件人
            ticket = result.ticket; // 只有预览完整显示才允许发送
        }

        // 按钮触发时串行处理一次操作，任何提交尝试都会消耗当前预览。
        async void Run(object sender, RoutedEventArgs e)
        {
            string action = ((Button)sender).Name; // 区分扫码、读取和确认提交
            string name = rule.Text.Trim(); // 读取与提交使用同一模板名
            string confirmed = ticket; // 仅本次点击可用
            if (sender != submit) ResetPreview(null, null); // 重新扫码和读取都要先撤销旧预览
            ticket = null; // 即使失败也不自动重发
            busy = true; // 锁定模板和全部操作
            rule.IsEnabled = login.IsEnabled = check.IsEnabled = submit.IsEnabled = false; // 避免连续点击
            status.Text = sender == login ? "正在准备内置组件，请在 Edge 窗口扫码，关闭该窗口可取消。" : // 等待本人授权
                sender == check ? "正在读取飞书模板和今日提交记录…" : "正在复核并提交，请勿重复操作。"; // 网络等待期间提示进度
            bool finished = false; // 收到明确结果之前不允许再次提交
            try
            {
                if (sender == check) // 本机检查通过后再联网
                    Writer.CheckForCredentials(String.Join("\n", draft), new System.Collections.Generic.List<ImportItem>()); // 复用疑似密钥拦截
                var request = new { action, name, ticket = confirmed, values = sender == submit ? values : null }; // 只有确认才携带正文
                Reply reply = await Task.Run(() => Exchange(request, action)); // 网页和进程等待放在后台
                finished = reply.finished; // 已发出或状态不明时不再开放按钮
                if (reply.ticket != null) Preview(reply); // 仅预览成功返回分栏和凭据
                status.Text = reply.message + (blocked == "" ? "" : " " + blocked); // 不回显网页或进程日志
            }
            catch (InvalidDataException error) { status.Text = error.Message; } // 本地检查或缺少依赖的说明
            catch (Exception) // 进程异常不能据此断言没有提交
            {
                finished = sender == submit; // 保留原稿，禁止在本窗口重试
                status.Text = finished ? "提交结果不明，请先到飞书核实，勿重复提交。" : "飞书助手启动失败，请检查 Edge、目录权限和网络。"; // 不显示原始异常
            }
            finally
            {
                busy = false; // 恢复关窗
                rule.IsEnabled = login.IsEnabled = !finished; // 发送后只能查看结果
                check.IsEnabled = !finished && blocked == "" && name != ""; // 出错后必须重新预览
                submit.IsEnabled = ticket != null; // 仅待确认的预览可以提交
            }
        }

        // 第一次使用时从程序资源准备配套运行时，完整解压后才让后续操作复用。
        internal static string Driver(string folder)
        {
            string root = Path.Combine(folder, "driver-1.58.0"); // 与本次内嵌驱动的版本对应
            string node = Path.Combine(root, "node.exe"); // 不读取 PATH 或用户另装的 Node
            if (Directory.Exists(root)) return node; // 已准备好时不重复写入
            string stage = Path.Combine(folder, Path.GetRandomFileName()); // 并行启动时各自解压到独立目录
            try
            {
                using (var data = typeof(Feishu).Assembly.GetManifestResourceStream("FeishuDriver.zip")) // 仅使用程序内嵌的归档
                using (var zip = new ZipArchive(data, ZipArchiveMode.Read)) // 运行时和模块来自同一份发布包
                    zip.ExtractToDirectory(stage); // 中断时不留下可被误用的正式目录
                if (!Directory.Exists(root)) Directory.Move(stage, root); // 一次发布完整目录，保留独立登录态
                return node; // 只向本次操作提供绝对路径
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, true); // 只清除本次未发布的临时文件
            }
        }

        // 每次操作启动一个 Node 助手，正文只走标准输入，超时仅停止本次助手。
        Reply Exchange(object request, string action)
        {
            string node = Driver(folder); // 使用同包的 Windows x64 运行时和 Playwright Core
            string script = Path.Combine(folder, "Feishu.cjs"); // 固定位置只存程序代码
            Preferences.AtomicText(script, Assets.Read("Feishu.cjs")); // 每次使用当前版本内嵌脚本
            var info = Writer.StartInfo(node, "\"" + script + "\"", folder); // 不通过命令解释器传入任何业务数据
            info.EnvironmentVariables.Remove("NODE_OPTIONS"); // 禁用外部预加载脚本
            info.EnvironmentVariables.Remove("NODE_PATH"); // 避免系统模块路径干扰内置驱动
            var json = new JavaScriptSerializer(); // 请求和回复均为 UTF-8 JSON
            using (var process = Process.Start(info)) // 仅持有自己启动的进程
            {
                var output = process.StandardOutput.ReadToEndAsync(); // 先接收回复，避免管道堵塞
                process.StandardError.ReadToEndAsync(); // 浏览器诊断不显示、不保存
                byte[] data = Encoding.UTF8.GetBytes(json.Serialize(request)); // 不依赖系统代码页
                using (var input = process.StandardInput.BaseStream) // 写完即关闭管道
                    input.Write(data, 0, data.Length); // 每次只传一个请求
                if (!process.WaitForExit(action == "Login" ? 165000 : 120000)) // 登录留出两分钟扫码时间
                {
                    process.Kill(); // 不操作用户或其他应用的 Edge 进程
                    throw new TimeoutException(); // 提交时交由界面提示核实
                }
                if (process.ExitCode != 0) throw new IOException(); // 未正常退出不采信输出
                return json.Deserialize<Reply>(output.Result); // 只解析协议字段
            }
        }
    }
}
