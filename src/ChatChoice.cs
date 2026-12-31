using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace DailyNote
{
    // This dialog uses index metadata only. It never opens a rollout file.
    internal sealed class ChatChoice
    {
        internal readonly Window View;
        readonly StackPanel rows;
        readonly TextBox search;
        readonly TextBlock count, hint;
        readonly Button apply;
        readonly List<CheckBox> boxes = new List<CheckBox>();

        internal ChatChoice(Window owner, Workspace workspace, string[] selected)
        {
            View = Assets.CreateWindow(Assets.Read("ChatChoice.xaml"));
            if (owner != null)
                View.Owner = owner;
            View.Width = Math.Min(View.Width, SystemParameters.WorkArea.Width - 22);
            View.Height = Math.Min(View.Height, SystemParameters.WorkArea.Height - 20);
            rows = (StackPanel)View.FindName("Rows");
            search = (TextBox)View.FindName("Search");
            hint = (TextBlock)View.FindName("Hint");
            count = (TextBlock)View.FindName("Count");
            apply = (Button)View.FindName("Apply");
            var known = new HashSet<string>(selected ?? new string[0], StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var entry in workspace.Chats)
            {
                n++;
                var label = String.IsNullOrWhiteSpace(entry.Title) ? "未命名对话 " + n : entry.Title;
                var content = new DockPanel { LastChildFill = true, Margin = new Thickness(6, 0, 0, 0) };
                var clock = new TextBlock
                {
                    Text = entry.LocalActivity == DateTime.MinValue ? "" : entry.LocalActivity.ToString("MM/dd HH:mm"),
                    Foreground = App.Color("#637898"),
                    Margin = new Thickness(9, 1, 2, 0),
                    FontSize = 12
                };
                DockPanel.SetDock(clock, Dock.Right);
                content.Children.Add(clock);
                content.Children.Add(new TextBlock
                {
                    Text = label, TextWrapping = TextWrapping.Wrap, LineHeight = 21,
                    MaxHeight = 63, TextTrimming = TextTrimming.CharacterEllipsis
                });
                var box = new CheckBox
                {
                    Tag = entry, IsChecked = known.Contains(entry.Id),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(2, 2, 2, 2), Padding = new Thickness(9, 9, 9, 9), Content = content, ToolTip = App.TitleTip(label)
                };
                System.Windows.Automation.AutomationProperties.SetName(box, label);
                box.Checked += delegate { Update(); };
                box.Unchecked += delegate { Update(); };
                boxes.Add(box);
                rows.Children.Add(box);
            }
            search.TextChanged += delegate
            {
                Update();
                ((ScrollViewer)View.FindName("Scroll")).ScrollToTop();
            };
            apply.Click += delegate { if (apply.IsEnabled) View.DialogResult = true; };
            Update();
        }

        void Update()
        {
            string q = search.Text.Trim();
            hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            int total = 0, hidden = 0, visible = 0;
            foreach (var box in boxes)
            {
                string name = System.Windows.Automation.AutomationProperties.GetName(box);
                bool match = name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                bool chosen = box.IsChecked == true;
                box.Background = App.Color(chosen ? "#EEF4FF" : "#FBFCFF");
                box.Foreground = App.Color(chosen ? "#2359C8" : "#253A59");
                box.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match)
                    visible++;
                if (chosen)
                {
                    total++;
                    if (!match)
                        hidden++;
                }
            }
            count.Text = total > Conversation.MaxSessions ? "最多选 " + Conversation.MaxSessions + " 条" :
                "已选 " + total + " / " + boxes.Count + (hidden > 0 ? " · 其中隐藏 " + hidden : "");
            ((TextBlock)View.FindName("Note")).Text = visible == 0 ? "没有匹配的对话。可以清空搜索框重新选择。" :
                "这里只选择对话。工程文件按目录读取，请另外核对「工程文件」摘录。";
            apply.IsEnabled = total > 0 && total <= Conversation.MaxSessions;
        }

        internal string[] SelectedIds()
        {
            return boxes.Where(b => b.IsChecked == true).Select(b => ((SidebarEntry)b.Tag).Id).ToArray();
        }
    }
}
