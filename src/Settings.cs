using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace DailyNote
{
    internal sealed class Settings
    {
        internal readonly Window View;
        readonly Provider original;
        readonly PasswordBox secret;
        readonly ComboBox source;
        readonly TextBox model;
        readonly List<string> roots;
        readonly RadioButton api;
        CancellationTokenSource pending;
        bool closed;
        T Find<T>(string name)
            where T : class
        {
            return (T)View.FindName(name);
        }

        Button Btn(string name)
        {
            return Find<Button>(name);
        }

        TextBlock Label(string name)
        {
            return Find<TextBlock>(name);
        }

        internal Settings(Window owner, Provider current)
        {
            View = Assets.CreateWindow(Assets.Read("Settings.xaml"));
            if (owner != null)
                View.Owner = owner;
            View.Height = Math.Min(View.Height, SystemParameters.WorkArea.Height - 12);
            View.Width = Math.Min(View.Width, SystemParameters.WorkArea.Width - 12);
            original = current.Copy();
            api = Find<RadioButton>("ApiMode");
            model = Find<TextBox>("Model");
            model.Text = original.Model;
            roots = new List<string>(original.WorkspaceRoots);
            PaintRoots();
            source = Find<ComboBox>("KeyMode");
            source.SelectedIndex = (int)original.KeyMode;
            secret = Find<PasswordBox>("Secret");
            var cli = Find<RadioButton>("CodexMode");
            if (current.UseApi)
                api.IsChecked = true;
            else
                cli.IsChecked = true;
            cli.Checked += delegate
            {
                secret.Clear();
                Paint();
            };
            api.Checked += delegate
            {
                Paint();
            };
            source.SelectionChanged += delegate
            {
                secret.Clear();
                Paint();
            };
            secret.PasswordChanged += delegate
            {
                Label("KeyHint").Visibility = secret.SecurePassword.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            };
            Btn("ChooseRoot").Click += delegate
            {
                using (var dlg = new Forms.FolderBrowserDialog
                {
                    Description = "选择工作区根目录，目录内应包含各个工程或按日期分组的文件夹。",
                    ShowNewFolderButton = false
                })
                {
                    if (dlg.ShowDialog() != Forms.DialogResult.OK)
                        return;
                    var path = dlg.SelectedPath.TrimEnd('\\');
                    if (WorkspaceScanner.DefaultRoots
                        .Concat(roots).Contains(path, StringComparer.OrdinalIgnoreCase))
                        Notice("该目录已在扫描范围中。", false);
                    else if (Preferences.ValidRoot(path))
                    {
                        roots.Add(path);
                        PaintRoots();
                        Notice("已添加目录，保存设置后生效。", false);
                    }
                    else
                        Notice("请选择本地项目目录，不要选择整盘、用户主目录、桌面、下载目录或链接。", true);
                }
            };
            Btn("Cancel").Click += delegate
            {
                View.DialogResult = false;
            };
            Btn("Official").Click += delegate
            {
                string url = api.IsChecked == true ? "https://platform.openai.com/api-keys" : "https://developers.openai.com/codex/cli/";
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch (Exception)
                {
                    Notice("无法启动浏览器，请访问 " + url, true);
                }
            };
            Btn("Apply").Click += delegate
            {
                if (pending != null)
                    return;
                try
                {
                    var profile = Preferences.Save(Candidate(), Preferences.Location);
                    Preferences.Current = profile;
                    View.DialogResult = true;
                }
                catch (InvalidDataException e)
                {
                    Notice(e.Message, true);
                }
                catch (Exception)
                {
                    Notice("设置保存失败，请检查本机用户目录权限。原设置未变更。", true);
                }
            };
            Btn("Probe").Click += async delegate
            {
                await Probe();
            };
            View.Closed += delegate
            {
                closed = true;
                if (pending != null)
                    pending.Cancel();
                secret.Clear();
            };
            Paint();
        }

        void Notice(string message, bool warning = false)
        {
            Label("Notice").Text = message;
            Label("Notice").Foreground = App.Color(warning ? "#A65300" : "#395C90");
        }

        bool Reusable
        {
            get
            {
                return original.UseApi && (int)original.KeyMode == source.SelectedIndex && (original.KeyMode == KeySource.Session ? original.SessionKey != "" : original.KeyMode == KeySource.Windows && original.Ciphertext != "");
            }
        }

        void Paint()
        {
            bool use = api.IsChecked == true;
            bool env = source.SelectedIndex == (int)KeySource.EnvironmentVariable;
            Find<StackPanel>("ApiPanel").Visibility = use ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("CliPanel").Visibility = use ? Visibility.Collapsed : Visibility.Visible;
            Label("Detected").Text = Writer.FindCli() == null ? "暂未找到 codex.exe" : "已找到本机 codex.exe";
            Btn("Probe").Content = use ? "检查模型" : "检查登录";
            Btn("Official").Content = use ? "获取 API Key ↗" : "安装说明 ↗";
            Btn("Official").ToolTip = use ? "在浏览器中打开 OpenAI 官方密钥页面" : "在浏览器中打开 Codex 官方安装说明";
            Label("KeyLabel").Text = env ? "环境变量" : "API Key";
            secret.IsEnabled = !env;
            Label("KeyHint").Text = env ? "由进程环境提供，不显示内容" : Reusable ? "已提供密钥，留空沿用。输入新值可替换" : "粘贴你自己的 OpenAI API Key";
            Label("KeyTip").Text = env ? "程序只在需要时读取环境变量。修改后请重新启动应用。" : source.SelectedIndex == 1 ? "密钥由 Windows 当前用户加密。切换密钥来源并保存后，将移除原来的密钥。" : "仅在本次运行中使用。切换到此项并保存后，将移除本应用之前保存的密钥。";
            Notice(original.InvalidConfig ? "原有配置无法读取。请核对设置并保存，软件不会自动切换账户。" : "不会自动切换生成方式。检查功能不会发送要点或工作区素材。", original.InvalidConfig);
        }

        void PaintRoots()
        {
            var panel = Find<StackPanel>("RootsList");
            panel.Children.Clear();
            Btn("ChooseRoot").IsEnabled = roots.Count < Preferences.RootLimit;
            foreach (string path in roots)
            {
                var row = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
                var remove = new Button { Content = "移除", FontSize = 12, Padding = new Thickness(10, 4, 10, 4),
                    ToolTip = "仅从扫描列表移除，不删除文件" };
                System.Windows.Automation.AutomationProperties.SetName(remove, "移除 " + path);
                remove.Click += delegate
                {
                    roots.Remove(path);
                    PaintRoots();
                    Notice("已移除额外目录，保存后生效。Codex 索引中的工程仍可自动显示。", false);
                };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                string shown = path;
                if (path.Length > 50)
                {
                    int split = path.IndexOf('\\', path.Length - 44);
                    shown = path.Substring(0, 3) + "…" + path.Substring(split < 0 ? path.Length - 44 : split);
                }
                row.Children.Add(new TextBlock { Text = shown, ToolTip = path, TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, Margin = new Thickness(0, 0, 10, 0) });
                panel.Children.Add(row);
            }
        }

        internal Provider Candidate()
        {
            var p = new Provider
            {
                UseApi = api.IsChecked == true,
                WorkspaceRoots = roots.ToArray()
            };
            if (!p.UseApi)
                return p;
            p.Model = Provider.ValidModel(model.Text);
            p.KeyMode = (KeySource)source.SelectedIndex;
            if (p.KeyMode != KeySource.EnvironmentVariable)
            {
                if (secret.SecurePassword.Length > 0)
                    p.SessionKey = Provider.ValidKey(secret.Password);
                else if (Reusable)
                {
                    p.SessionKey = original.SessionKey;
                    p.Ciphertext = original.Ciphertext;
                }
            }

            return p;
        }

        async Task Probe()
        {
            if (pending != null)
            {
                pending.Cancel();
                return;
            }

            using (var run = new CancellationTokenSource())
            {
                pending = run;
                Find<StackPanel>("ContentForm").IsEnabled = false;
                Btn("Apply").IsEnabled = false;
                Btn("Probe").Content = "停止检查";
                Notice("正在检查，不会发送日报素材…");
                try
                {
                    var p = Candidate();
                    var result = p.UseApi ? await OpenAiClient.Shared.Check(p, run.Token) : await Writer.CheckCodex(Writer.FindCli(), run.Token);
                    if (!closed)
                        Notice(result);
                }
                catch (OperationCanceledException)
                {
                    if (!closed)
                        Notice("已停止检查。");
                }
                catch (InvalidDataException e)
                {
                    if (!closed)
                        Notice(e.Message, true);
                }
                catch (TimeoutException e)
                {
                    if (!closed)
                        Notice(e.Message, true);
                }
                catch (Exception)
                {
                    if (!closed)
                        Notice("检查未完成，请核对本机安装状态和网络。", true);
                }
                finally
                {
                    pending = null;
                    if (!closed)
                    {
                        Find<StackPanel>("ContentForm").IsEnabled = true;
                        Btn("Apply").IsEnabled = true;
                        Btn("Probe").Content = api.IsChecked == true ? "检查模型" : "检查登录";
                    }
                }
            }
        }
    }
}
