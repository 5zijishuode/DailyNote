using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace DailyNote
{
    // Never serialize a live Provider. DiskConfig is the complete allow-list.
    internal sealed class DiskConfig
    {
        public int Version { get; set; }
        public string Mode { get; set; }
        public string Model { get; set; }
        public string KeySource { get; set; }
        public string ProtectedKey { get; set; }
        public string WorkspaceRoot { get; set; } // Read older single-root settings.
        public string[] WorkspaceRoots { get; set; }
    }

    internal enum KeySource
    {
        Session,
        Windows,
        EnvironmentVariable
    }

    internal sealed class Provider
    {
        internal const string DefaultModel = "gpt-5-mini";
        internal bool UseApi;
        internal KeySource KeyMode;
        internal string Model = DefaultModel;
        internal string SessionKey = "";
        internal string Ciphertext = "";
        internal string[] WorkspaceRoots = new string[0];
        internal bool InvalidConfig;
        internal string Label
        {
            get
            {
                return UseApi ? "OpenAI API" : "Codex 登录";
            }
        }

        internal Provider Copy()
        {
            var result = (Provider)MemberwiseClone();
            result.WorkspaceRoots = (string[])WorkspaceRoots.Clone();
            return result;
        }

        internal static string ValidModel(string value)
        {
            string name = (value ?? "").Trim();
            if (!Regex.IsMatch(name, @"\A[a-zA-Z0-9][a-zA-Z0-9._:-]{0,119}\z") || name.StartsWith("sk-", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请填写模型 ID，例如 gpt-5-mini。不要填密钥、网址或路径。");
            return name;
        }

        internal static string ValidKey(string value)
        {
            string key = (value ?? "").Trim();
            if (key.Length == 0)
                throw new InvalidDataException("未找到 API Key。请在模型设置中输入，或设置 OPENAI_API_KEY 后重启。");
            if (key.Length > 1024 || key.Length < 12 || key.Any(c => c <= 32 || c > 126) || key.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || key.IndexOf("://", StringComparison.Ordinal) >= 0)
                throw new InvalidDataException("API Key 格式不正确。请仅粘贴密钥本身，不要带引号、Bearer 或换行。");
            if (key.IndexOfAny(new[] { '\'', '"', '<', '>', '\\' }) >= 0)
                throw new InvalidDataException("密钥里包含不支持的字符。请复制原始密钥。");
            return key;
        }

        internal string Key()
        {
            if (!UseApi)
                throw new InvalidOperationException("当前未选择官方 API。");
            if (KeyMode == KeySource.EnvironmentVariable)
                return ValidKey(Environment.GetEnvironmentVariable("OPENAI_API_KEY"));
            if (!String.IsNullOrWhiteSpace(SessionKey))
                return ValidKey(SessionKey);
            if (KeyMode == KeySource.Windows && !String.IsNullOrEmpty(Ciphertext))
            {
                byte[] decoded = null;
                try
                {
                    decoded = ProtectedData.Unprotect(Convert.FromBase64String(Ciphertext), null, DataProtectionScope.CurrentUser);
                    return ValidKey(Encoding.UTF8.GetString(decoded));
                }
                catch (Exception)
                {
                    throw new InvalidDataException("无法使用当前 Windows 账户解密。请重新输入 API Key，或切换登录方式。");
                }
                finally
                {
                    if (decoded != null)
                        Array.Clear(decoded, 0, decoded.Length);
                }
            }

            return ValidKey("");
        }

        internal Provider PrepareForStorage()
        {
            var copy = Copy();
            copy.InvalidConfig = false;
            copy.Model = ValidModel(copy.UseApi ? copy.Model : DefaultModel);
            if (!copy.UseApi)
                copy.KeyMode = KeySource.Session;
            if (copy.KeyMode != KeySource.Windows)
                copy.Ciphertext = "";
            if (copy.UseApi && copy.KeyMode == KeySource.Windows && copy.SessionKey.Length > 0)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(ValidKey(copy.SessionKey));
                try
                {
                    copy.Ciphertext = Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
                }
                finally
                {
                    Array.Clear(bytes, 0, bytes.Length);
                }
            }

            if (!copy.UseApi || copy.KeyMode != KeySource.Session)
                copy.SessionKey = "";
            if (copy.UseApi)
                copy.Key();
            return copy;
        }
    }

    internal static class Preferences
    {
        internal static Provider Current = new Provider();
        internal static string Folder
        {
            get
            {
#if QA
                return Path.Combine(Environment.CurrentDirectory, "temporary-settings");
#else
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyNoteOSS");
#endif
            }
        }

        internal static string Location
        {
            get
            {
                return Path.Combine(Folder, "settings.json");
            }
        }

        // Keep disconnected drives in the list. Recheck availability, drive type
        // and directory attributes on each scan before enumerating any projects.
        static bool RootPath(string path)
        {
            if (path.Length > 235 || !Regex.IsMatch(path, @"^[A-Za-z]:\\") || path.IndexOf(':', 2) >= 0)
                return false;
            try
            {
                string canonical = Path.GetFullPath(path).TrimEnd('\\');
                if (canonical.Length < 4 || !String.Equals(canonical, path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return false;
                var reserved = new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
                };
                if (reserved.Any(x => String.Equals(canonical, x, StringComparison.OrdinalIgnoreCase)))
                    return false;
                return !canonical.Split('\\').Any(part => part.StartsWith("."));
            }
            catch { return false; }
        }

        internal const int RootLimit = 32;
        static string[] RootList(string old, string[] roots)
        {
            var paths = new[] { old }.Concat(roots ?? new string[0]).Where(r => !String.IsNullOrWhiteSpace(r))
                .Select(r => r.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length > RootLimit || paths.Any(path => !RootPath(path)))
                throw new InvalidDataException("请检查工作区根目录。仅支持本地文件夹，最多可添加 " + RootLimit + " 个。");
            return paths;
        }

        internal static bool ValidRoot(string path)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(path) || !RootPath(path) || !WorkspaceLocation.PlainPath(path, false)) return false;
                return WorkspaceScanner.SafeDirectory(new DirectoryInfo(path));
            }
            catch
            {
                return false;
            }
        }

        // File.Exists also returns false on access errors and directories. Treat
        // only an actual absence as a first launch, never an unreadable policy.
        internal static bool HasDataFile(string path)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                    throw new InvalidDataException("本机设置必须是可读取的普通文件。");
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        internal static Provider Read(string path)
        {
            try
            {
                if (!HasDataFile(path))
                    return new Provider();
                var file = new FileInfo(path);
                if (file.Length > 32768 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException();
                var data = new JavaScriptSerializer
                {
                    MaxJsonLength = 32768,
                    RecursionLimit = 6
                }.Deserialize<DiskConfig>(File.ReadAllText(path, new UTF8Encoding(false, true)));
                KeySource source;
                if (data == null || data.Version != 1 || (data.Mode != "codex" && data.Mode != "openai") || !Enum.TryParse<KeySource>(data.KeySource, false, out source) || !Enum.IsDefined(typeof(KeySource), source))
                    throw new InvalidDataException();
                var roots = RootList(data.WorkspaceRoot, data.WorkspaceRoots);
                return new Provider
                {
                    UseApi = data.Mode == "openai",
                    Model = Provider.ValidModel(data.Model),
                    KeyMode = source,
                    WorkspaceRoots = roots,
                    Ciphertext = data.Mode == "openai" && source == KeySource.Windows ? data.ProtectedKey ?? "" : ""
                };
            }
            catch
            {
                // Require an explicit save. A broken settings file may not silently
                // switch the user's account, model or billing route.
                return new Provider
                {
                    InvalidConfig = true
                };
            }
        }

        internal static Provider Save(Provider candidate, string path)
        {
            var p = candidate.PrepareForStorage();
            p.WorkspaceRoots = RootList(null, p.WorkspaceRoots);
            var data = new DiskConfig
            {
                Version = 1,
                Mode = p.UseApi ? "openai" : "codex",
                Model = p.Model,
                KeySource = p.KeyMode.ToString(),
                ProtectedKey = p.Ciphertext,
                WorkspaceRoots = p.WorkspaceRoots
            };
            var json = new JavaScriptSerializer().Serialize(data);
            if (Encoding.UTF8.GetByteCount(json) > 32768) throw new InvalidDataException("设置内容过长，请减少工作区目录。");
            AtomicText(path, json);
            return p;
        }

        internal static void AtomicText(string path, string text, bool bom = false)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            if ((new DirectoryInfo(directory).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("设置目录不支持链接。");
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("设置文件不支持链接。");
            string tmp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var s = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (bom)
                    {
                        var mark = Encoding.UTF8.GetPreamble();
                        s.Write(mark, 0, mark.Length);
                    }

                    byte[] bytes = new UTF8Encoding(false, true).GetBytes(text);
                    s.Write(bytes, 0, bytes.Length);
                    s.Flush(true);
                }

                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
        }
    }
}
