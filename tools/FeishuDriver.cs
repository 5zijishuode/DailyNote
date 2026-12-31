using System; // 构建工具的退出码与错误信息
using System.IO; // 缓存官方发行包
using System.IO.Compression; // 只打包 Windows 驱动
using System.Net; // 首次构建时下载
using System.Security.Cryptography; // 按发布方公开的摘要核对文件

internal static class FeishuDriver
{
    const string Url = "https://files.pythonhosted.org/packages/41/f8/5ec599c5e59d2f2f336a05b4f318e733077cd5044f24adb6f86900c3e6a7/playwright-1.58.0-py3-none-win_amd64.whl"; // 微软发布的 Windows x64 包
    const string Digest = "a2bf639d0ce33b3ba38de777e08697b0d8f3dc07ab6802e4ac53fb65e3907af8"; // PyPI 公布的文件 SHA-256
    const string Prefix = "playwright/driver/"; // 只取驱动、运行时和随附许可

    // 在编译目录运行，首次下载后保留原包，后续每次使用都重新校验。
    static int Main()
    {
        try
        {
            string file = Path.GetFileName(Url); // 文件名包含版本和架构
            byte[] data; // 只打包校验过的同一份数据
            if (File.Exists(file)) data = File.ReadAllBytes(file); // 已缓存时允许离线编译
            else
            {
                Console.WriteLine("Downloading Playwright driver for Windows x64..."); // 仅在构建机器下载
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; // 兼容系统自带的框架编译器
                using (var client = new WebClient()) data = client.DownloadData(Url); // 不执行包中的安装脚本
            }
            using (var sha = SHA256.Create()) // 固定摘要与下载地址分开校验
            {
                string actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""); // 统一为十六进制
                if (!String.Equals(actual, Digest, StringComparison.OrdinalIgnoreCase)) // 缓存损坏或下载内容变化
                    throw new InvalidDataException("SHA-256 mismatch: " + file); // 不使用未验证的驱动
            }
            if (!File.Exists(file)) File.WriteAllBytes(file, data); // 校验成功后才缓存
            using (var source = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read)) // 直接读归档，无需 Python
            using (var output = File.Create("FeishuDriver.zip")) // 只供本次编译内嵌
            using (var bundle = new ZipArchive(output, ZipArchiveMode.Create)) // 保留驱动的原始相对路径
            {
                foreach (string required in new[] { "node.exe", "package/package.json", "package/index.js", "package/LICENSE" }) // 核对可执行文件和模块入口
                    if (source.GetEntry(Prefix + required) == null) throw new InvalidDataException("Missing " + required); // 不能构建缺件的程序
                foreach (var entry in source.Entries) // 不打包项目文件、浏览器缓存或 Python 模块
                {
                    if (!entry.FullName.StartsWith(Prefix, StringComparison.Ordinal) || entry.Name == "") continue; // 排除目录项和驱动以外的内容
                    string name = entry.FullName.Substring(Prefix.Length); // 运行时目录下直接放 node.exe 和 package
                    using (var input = entry.Open()) // 按原样保留第三方代码和声明
                    using (var target = bundle.CreateEntry(name).Open()) input.CopyTo(target); // 逐个压缩，避免一次解压整包
                }
            }
            return 0; // 资源已完整写入
        }
        catch (Exception error) // 下载或打包失败时停止主程序编译
        {
            Console.Error.WriteLine("Feishu driver: " + error.Message); // 将原因留给构建日志
            return 1; // 不能拿旧文件冒充新资源
        }
    }
}
