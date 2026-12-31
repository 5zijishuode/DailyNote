using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DailyNote
{
    internal sealed class Layout
    {
        public string Name { get; set; }
        public string Pattern { get; set; }
        public string Empty { get; set; }
        public int ListStyle { get; set; }
        internal static readonly string[] Lists = { "保留原文", "1. 编号", "1、编号", "• 圆点", "- 短横线", "不编号" };
        internal static readonly string[] Tokens = { "今日总结", "明日计划", "需要协调与帮助", "日期", "中文日期", "星期" };
        internal static readonly string[] WeekTokens = { "本周总结", "下周计划", "需要协调与帮助", "起始日期", "截止日期", "日期范围" };
        internal bool Weekly;
        string[] Keys { get { return Weekly ? WeekTokens : Tokens; } }
        internal static readonly string[] Gaps = { "", "无", "—", "待补充" };
        static readonly Regex Marker = new Regex(@"\{\{([^{}\r\n]*)\}\}");
        internal static string Tag(string token) { return "{{" + token + "}}"; }
        internal static Layout[] Builtins(bool weekly = false)
        {
            if (weekly) return new[] {
                new Layout { Weekly = true, Name = "通用三栏", Pattern = "工作周报  |  {{日期范围}}\r\n\r\n本周总结\r\n{{本周总结}}\r\n\r\n下周计划\r\n{{下周计划}}\r\n\r\n需要协调与帮助\r\n{{需要协调与帮助}}", Empty = "" },
                new Layout { Weekly = true, Name = "正式周报", Pattern = "工作周报  |  {{日期范围}}\r\n\r\n一、本周进展与成果\r\n{{本周总结}}\r\n\r\n二、下周工作计划\r\n{{下周计划}}\r\n\r\n三、待协调事项\r\n{{需要协调与帮助}}", Empty = "—" },
                new Layout { Weekly = true, Name = "群聊简报", Pattern = "【{{日期范围}}】每周简报\r\n本周｜{{本周总结}}\r\n下周｜{{下周计划}}", Empty = "—" },
                new Layout { Weekly = true, Name = "Markdown", Pattern = "## 工作周报 · {{日期范围}}\r\n\r\n### 本周总结\r\n{{本周总结}}\r\n\r\n### 下周计划\r\n{{下周计划}}\r\n\r\n### 所需支持\r\n{{需要协调与帮助}}", Empty = "—", ListStyle = 4 }
            };
            return new[] {
                new Layout { Name = "通用三栏", Pattern = "今日总结\r\n{{今日总结}}\r\n\r\n明日计划\r\n{{明日计划}}\r\n\r\n需要协调与帮助\r\n{{需要协调与帮助}}", Empty = "" },
                new Layout { Name = "正式日报", Pattern = "工作日报  |  {{日期}}  {{星期}}\r\n\r\n一、今日工作\r\n{{今日总结}}\r\n\r\n二、明日安排\r\n{{明日计划}}\r\n\r\n三、待协调事项\r\n{{需要协调与帮助}}", Empty = "—" },
                new Layout { Name = "群聊简报", Pattern = "【{{中文日期}}】工作简报\r\n今日｜{{今日总结}}\r\n明日｜{{明日计划}}", Empty = "—" },
                new Layout { Name = "Markdown", Pattern = "## 工作日报 · {{日期}}\r\n\r\n### 今日进展\r\n{{今日总结}}\r\n\r\n### 下一步\r\n{{明日计划}}\r\n\r\n### 所需支持\r\n{{需要协调与帮助}}", Empty = "—", ListStyle = 4 }
            };
        }
        internal bool Automatic { get { return Name == "通用三栏"; } }
        internal bool HasBody(string[] fields)
        {
            return Keys.Take(3).Where((name, i) => !String.IsNullOrWhiteSpace(fields[i]) && Pattern.Contains(Tag(name))).Any();
        }
        internal string Missing(string[] fields)
        {
            return String.Join("、", Keys.Take(3).Where((name, i) =>
                !String.IsNullOrWhiteSpace(fields[i]) && !Pattern.Contains(Tag(name))));
        }
        string FormatBody(string field)
        {
            if (String.IsNullOrWhiteSpace(field)) return Empty;
            if (ListStyle == 0) return field.Trim();
            var lines = field.Trim().Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int number = 0;
            for (int i = 0; i < lines.Length; i++) {
                if (String.IsNullOrWhiteSpace(lines[i])) continue;
                // Only strip explicit list markers. Keep decimal numbers, dates and negative values.
                string body = Regex.Replace(lines[i].Trim(), @"^(?:[0-9]{1,3}、\s*|[0-9]{1,3}\.\s+|[-•]\s+)", "");
                number++;
                string marker = ListStyle == 1 ? number + ". " : ListStyle == 2 ? number + "、" :
                    ListStyle == 3 ? "• " : ListStyle == 4 ? "- " : "";
                lines[i] = marker + body;
            }
            return String.Join("\r\n", lines);
        }
        internal string Render(string[] fields, DateTime date, DateTime? start = null)
        {
            var period = new Period(start ?? date, date, Weekly);
            if (Automatic)
            {
                if (!Weekly) return Draft.All(fields[0], fields[1], fields[2]);
                return "工作周报  |  " + period.Range + String.Concat(Enumerable.Range(0, 3)
                    .Where(i => !String.IsNullOrWhiteSpace(fields[i])).Select(i => "\r\n\r\n" + Keys[i] + "\r\n" + fields[i].Trim()));
            }
            if (String.IsNullOrWhiteSpace(Pattern) || Pattern.Length > 6000 || Pattern.Contains('\0'))
                throw new InvalidDataException("模板长度应为 1 到 6000 个字符。");
            if (!Gaps.Contains(Empty)) throw new InvalidDataException("请选择空栏显示方式。");
            if (ListStyle < 0 || ListStyle >= Lists.Length) throw new InvalidDataException("请选择正文列表格式。");
            string rest = Marker.Replace(Pattern, "");
            if (rest.Contains("{{") || rest.Contains("}}") || Pattern.Contains("{{{") || Pattern.Contains("}}}"))
                throw new InvalidDataException("请检查双花括号，或点击上方按钮插入字段。");
            int count = 0;
            bool hasContent = false;
            foreach (Match match in Marker.Matches(Pattern))
            {
                int index = Array.IndexOf(Keys, match.Groups[1].Value);
                if (index < 0) throw new InvalidDataException("未知字段 " + match.Value.Substring(0, Math.Min(match.Length, 24)));
                if (++count > 40) throw new InvalidDataException("每个模板最多使用 40 个字段。");
                if (index < 3) hasContent = true;
            }
            if (!hasContent) throw new InvalidDataException("请至少插入一个正文栏。");
            var values = fields.Select(FormatBody).Concat(Weekly ? new[] { Period.Iso(period.First), Period.Iso(period.Last), period.Range } : new[] {
                date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                date.ToString("yyyy年M月d日", CultureInfo.InvariantCulture),
                "星期" + "日一二三四五六"[(int)date.DayOfWeek]
            }).ToArray();
            long size = Pattern.Length;
            foreach (Match m in Marker.Matches(Pattern)) size += values[Array.IndexOf(Keys, m.Groups[1].Value)].Length;
            if (size > 2000000) throw new InvalidDataException("全文过长，请减少重复字段。");
            // Substituted content is plain text, never another round of template instructions.
            return Marker.Replace(Pattern, m => values[Array.IndexOf(Keys, m.Groups[1].Value)]);
        }
    }

    internal sealed class LayoutBook
    {
        public string Selected { get; set; }
        public List<Layout> Custom { get; set; }
        internal bool Unreadable, Weekly;
        internal static string WeekLocation { get { return Path.Combine(Preferences.Folder, "weekly-templates.json"); } }
        internal static string Location { get { return Path.Combine(Preferences.Folder, "templates.json"); } }
        internal IEnumerable<Layout> Options { get { return Layout.Builtins(Weekly).Concat(Custom); } }
        internal Layout Active { get { return Options.First(x => x.Name == Selected); } }
        public LayoutBook() { Custom = new List<Layout>(); Selected = "通用三栏"; }
        internal static void CheckName(string name, bool weekly = false)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 24 || name.Any(Char.IsControl) ||
                Layout.Builtins(weekly).Any(x => x.Name == name))
                throw new InvalidDataException("请用 1 到 24 个字符命名，避开内置名称。");
        }
        void Validate()
        {
            if (Custom == null || Custom.Count > 24 || !Options.Any(x => x.Name == Selected))
                throw new InvalidDataException("最多保存 24 个自定义模板。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var layout in Custom)
            {
                layout.Weekly = Weekly;
                CheckName(layout.Name, Weekly);
                if (!names.Add(layout.Name)) throw new InvalidDataException("已有同名模板，请更换名称。");
                layout.Render(new[] { "", "", "" }, DateTime.Today);
            }
        }
        internal void Write(string path)
        {
            Validate();
            Preferences.AtomicText(path, new JavaScriptSerializer().Serialize(this));
            Unreadable = false;
        }
        internal static LayoutBook Read(string path, bool weekly = false)
        {
            try
            {
                var f = new FileInfo(path);
                if (!f.Exists) return new LayoutBook { Weekly = weekly };
                if (f.Length > 1024 * 1024 || (f.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException();
                var book = new JavaScriptSerializer().Deserialize<LayoutBook>(File.ReadAllText(path, new UTF8Encoding(false, true)));
                book.Weekly = weekly;
                book.Validate();
                return book;
            }
            catch { return new LayoutBook { Unreadable = true, Weekly = weekly }; }
        }
    }
}
