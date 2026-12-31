using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace DailyNote
{
    // This renderer receives the reviewed fields and day counts only. No browser,
    // model call, workspace label, quoted conversation or path goes into the image.
    internal static class WeekImage
    {
        static readonly Regex Headers = new Regex(
            @"^(?:\[(?<day>\d{4}-\d\d-\d\d) \d\d:\d\d(?::\d\d)? +[^\r\n]+?\]|(?<day>\d{4}-\d\d-\d\d) \d\d:\d\d  ·  (?:我|Codex)\r?$)",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        internal static int[] Count(Period range, IEnumerable<ImportItem> items)
        {
            var bins = new int[(range.Last - range.First).Days + 1];
            foreach (var item in items.Where(range.Matches))
                foreach (string source in new[] { item.Dialogue, item.Text })
                    foreach (Match match in Headers.Matches(source ?? ""))
                    {
                        DateTime date;
                        if (DateTime.TryParseExact(match.Groups["day"].Value, "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out date) && date >= range.First && date <= range.Last)
                            bins[(date - range.First).Days]++;
                    }
            return bins;
        }

        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");
        static FormattedText Text(string text, double size, string color, bool bold = false)
        {
            var face = new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal,
                bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            return new FormattedText(text, Zh, FlowDirection.LeftToRight, face, size, App.Color(color), 1.0);
        }

        static void Row(DrawingContext dc, string value, double x, double y, int size, string color, bool strong = false)
        {
            dc.DrawText(Text(value, size, color, strong), new Point(x, y));
        }

        static void Bars(DrawingContext dc, Period period, int[] bins, double top)
        {
            Row(dc, "每日素材", 58, top + 19, 19, "#173655", true);
            Row(dc, "按保留的对话和文件摘录计数", 491, top + 23, 14, "#526D85");
            double step = 640.0 / bins.Length;
            int peak = bins.Max();
            for (int i = 0; i < bins.Length; i++)
            {
                double x = 60 + step * (i + .5), h = bins[i] * 68.0 / peak;
                var label = Text(period.First.AddDays(i).ToString("MM/dd", Zh), 14, "#536C84");
                dc.DrawText(label, new Point(x - label.Width / 2, top + 158));
                var value = Text(bins[i].ToString(), 15, "#193854", true);
                dc.DrawText(value, new Point(x - value.Width / 2, top + 121 - h));
                dc.DrawRoundedRectangle(App.Color(bins[i] == 0 ? "#DAE5F2" : bins[i] == peak ? "#009B87" : "#4377E9"),
                    null, new Rect(x - 17, top + 148 - h, 34, Math.Max(h, 2)), 5, 5);
            }
        }

        internal static BitmapSource Draw(Period period, string[] fields, int[] bins, bool demo)
        {
            bool chart = bins != null && bins.Any(v => v > 0);
            var content = new FormattedText[3];
            double height = 180 + (chart ? 216 : 0);
            for (int i = 0; i < 3; i++)
            {
                if (String.IsNullOrWhiteSpace(fields[i])) continue;
                if (fields[i].Length > 12000) throw TooLong();
                var body = Text(fields[i].Trim(), 18, "#263D58");
                body.MaxTextWidth = 638;
                body.LineHeight = 31;
                content[i] = body;
                height += 108 + Math.Ceiling(body.Height);
                if (height > 7900) throw TooLong();
            }

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(App.Color("#EFF4FA"), null, new Rect(0, 0, 760, height));
                dc.DrawRectangle(new LinearGradientBrush(System.Windows.Media.Color.FromRgb(25,52,110),
                    System.Windows.Media.Color.FromRgb(34,102,173), 14), null, new Rect(0, 0, 760, 166));
                Row(dc, "工作周报", 44, 25, 32, "#FFFFFF", true);
                Row(dc, period.Range, 46, 80, 17, "#DBECFF");
                Row(dc, demo ? "示例   /   DailyNote" : "DailyNote", demo ? 563 : 626, 43, 17, "#E6FDFF", true);
                double top = 131;
                if (chart)
                {
                    dc.DrawRoundedRectangle(Brushes.White, null, new Rect(30, top, 700, 200), 18, 18);
                    Bars(dc, period, bins, top);
                    top += 216;
                }
                for (int i = 0; i < 3; i++)
                {
                    if (content[i] == null) continue;
                    double size = Math.Ceiling(content[i].Height) + 92;
                    dc.DrawRoundedRectangle(Brushes.White, null, new Rect(30, top, 700, size), 18, 18);
                    string accent = new[] { "#245DCE", "#007E73", "#A45C13" }[i];
                    Row(dc, "0" + (i + 1), 58, top + 24, 19, accent, true);
                    Row(dc, Period.WeekNames[i], 98, top + 21, 22, "#162E50", true);
                    dc.DrawText(content[i], new Point(60, top + 63));
                    top += size + 16;
                }
                Row(dc, "DailyNote    /    WEEKLY REPORT", 42, top + 4, 13, "#59738D", true);
            }
            var bitmap = new RenderTargetBitmap(1520, (int)Math.Ceiling(height * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        static InvalidDataException TooLong()
        {
            return new InvalidDataException("正文超过长图尺寸，请精简后重试，或用周报模板导出完整 TXT。");
        }

        internal static void Save(BitmapSource bitmap, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) encoder.Save(stream);
        }

        internal static void Preview(Window owner, Period period, string[] fields, List<ImportItem> items, bool demo)
        {
            int[] bins = demo ? new[] { 3, 5, 2, 0, 8, 4, 3 }.Take((period.Last - period.First).Days + 1).ToArray()
                              : Count(period, items);
            var win = new Window {
                Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Title = "绘制周报  ·  DailyNote",
                Width = Math.Min(820, SystemParameters.WorkArea.Width - 26), Height = Math.Min(900, SystemParameters.WorkArea.Height - 28),
                MinWidth = 530, MinHeight = 350, FontFamily = owner.FontFamily, FontSize = 14, Background = Brushes.White
            };
            Assets.ApplyTheme(win);
            var dock = new DockPanel();
            var header = new DockPanel { Margin = new Thickness(20, 15, 20, 15) };
            var chart = new CheckBox { Content = "显示每日素材图", IsChecked = bins.Sum() > 0, IsEnabled = bins.Sum() > 0,
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            var export = new Button { Content = "保存 PNG", Background = App.Color("#245DE2"), Foreground = Brushes.White,
                Padding = new Thickness(17, 9, 17, 9), Style = (Style)owner.FindResource(typeof(Button)) };
            var copy = new Button { Content = "复制图片", Style = export.Style, Margin = new Thickness(0,0,10,0) };
            DockPanel.SetDock(export, Dock.Right);
            DockPanel.SetDock(copy, Dock.Right);
            header.Children.Add(export);
            header.Children.Add(copy);
            header.Children.Add(chart);
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header);
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 12, 20, 12),
                Foreground = App.Color("#52698B"), Text = demo ? "示例中的素材数量与正文均为虚构，仅供预览排版。" : chart.IsEnabled ?
                "图表只统计有日期标记的摘录。分享前请核对正文中的敏感信息。" :
                "无带日期的素材摘录，仅绘制周报正文。分享前请核对内容。" };
            DockPanel.SetDock(hint, Dock.Bottom);
            dock.Children.Add(hint);
            var image = new Image { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top };
            dock.Children.Add(new ScrollViewer { Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = App.Color("#EFF4FA") });
            win.Content = dock;
            image.Source = Draw(period, fields, bins, demo);
            chart.Click += delegate {
                try { image.Source = Draw(period, fields, chart.IsChecked == true ? bins : null, demo); }
                catch { chart.IsChecked = chart.IsChecked != true; hint.Text = "无法更新图片，仍保留原预览。"; }
            };
            copy.Click += delegate {
                try { Clipboard.SetImage((BitmapSource)image.Source); hint.Text = "已复制周报图片。"; }
                catch { hint.Text = "剪贴板忙，请重试或保存 PNG。"; }
            };
            export.Click += delegate {
                var dialog = new SaveFileDialog { FileName = "工作周报-" + Period.Iso(period.Last) + ".png",
                    DefaultExt = ".png", Filter = "PNG 图片 (*.png)|*.png" };
                if (dialog.ShowDialog(win) != true) return;
                try { Save((BitmapSource)image.Source, dialog.FileName); hint.Text = "已保存周报图片。"; }
                catch { hint.Text = "图片保存失败，请检查文件权限和可用磁盘空间。"; }
            };
            win.ShowDialog();
        }
    }
}
