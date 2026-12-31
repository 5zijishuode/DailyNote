using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DailyNote
{
    // Round-trip partial reports. Clipboard formatting remains independent.
    internal static class DraftFiles
    {
        const int Limit = 2048 * 1024;
        static int Heading(string line, string[] names)
        {
            int exact = Array.IndexOf(names, line);
            if (exact >= 0)
                return exact;
            if (line.StartsWith(names[1] + "（", StringComparison.Ordinal) && line.EndsWith("）", StringComparison.Ordinal))
                return 1;
            return -1;
        }

        internal static string Encode(string[] values, bool pending = false, Period period = null)
        {
            var b = new StringBuilder();
            var names = period == null ? Draft.Names : period.Names;
            if (period != null && values.Any(v => !String.IsNullOrWhiteSpace(v)))
                b.AppendLine("DailyNote " + period.Kind + " " + Period.Iso(period.First) + " " + Period.Iso(period.Last));
            for (int i = 0; i < 3; i++)
            {
                if (String.IsNullOrWhiteSpace(values[i]))
                    continue;
                if (b.Length > 0)
                    b.AppendLine();
                b.AppendLine(names[i] + (pending && i == 1 ? "（AI 建议，待确认）" : ""));
                foreach (var line in values[i].Trim().Replace("\r\n", "\n").Replace("\r", "\n").Split('\n'))
                {
                    if (Heading(line.TrimEnd(), names) >= 0 || line.StartsWith("\\"))
                        b.Append("\\");
                    b.AppendLine(line);
                }
            }

            string result = b.ToString().TrimEnd();
            if (result == "" || Encoding.UTF8.GetByteCount(result) > Limit - 3)
                throw new InvalidDataException("草稿为空或超过大小限制。");
            return result;
        }

        internal static VersionState Decode(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > Limit || text.IndexOf('\0') >= 0)
                throw new InvalidDataException();
            var parts = new[]
            {
                new StringBuilder(),
                new StringBuilder(),
                new StringBuilder()
            };
            int last = -1;
            Period period = null;
            string[] names = Draft.Names;
            bool pending = false;
            using (var file = new StringReader(text.TrimStart('\ufeff')))
            {
                for (string line; (line = file.ReadLine()) != null;)
                {
                    if (period == null && last == -1 && line.StartsWith("DailyNote ", StringComparison.Ordinal))
                    {
                        string[] header = line.Split(' ');
                        DateTime first, end;
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        var style = System.Globalization.DateTimeStyles.None;
                        if (header.Length != 4 || (header[1] != "周报" && header[1] != "日报")
                            || !DateTime.TryParseExact(header[2], "yyyy-MM-dd", inv, style, out first)
                            || !DateTime.TryParseExact(header[3], "yyyy-MM-dd", inv, style, out end)
                            || first > end || (end - first).Days > 6) throw new InvalidDataException();
                        period = new Period(first, end, header[1] == "周报");
                        names = period.Names;
                        continue;
                    }
                    int n = Heading(line.TrimEnd(), names);
                    if (n >= 0)
                    {
                        if (n <= last)
                            throw new InvalidDataException();
                        if (n == 1 && line.TrimEnd() != names[n])
                            pending = true;
                        last = n;
                    }
                    else if (last == -1)
                    {
                        if (!String.IsNullOrWhiteSpace(line))
                            throw new InvalidDataException();
                    }
                    else
                    {
                        if (line.StartsWith("\\\\") || (line.StartsWith("\\") && Heading(line.Substring(1).TrimEnd(), names) >= 0))
                            line = line.Substring(1);
                        parts[last].AppendLine(line);
                    }
                }
            }

            var values = parts.Select(x => x.ToString().Trim()).ToArray();
            if (values.All(String.IsNullOrWhiteSpace))
                throw new InvalidDataException();
            return new VersionState
            {
                Notes = "", Range = period ?? Period.Default(false),
                Values = values,
                Pending = pending && values[1] != "",
                Copied = true
            };
        }

        internal static VersionState Read(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"^[a-zA-Z]:\\") || path.IndexOf(':', 2) >= 0 || !path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > Limit || (file.Attributes & FileAttributes.ReparsePoint) != 0 || new PrivateFolders().Blocked(file.DirectoryName))
                throw new IOException();
            for (var d = file.Directory; d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException();
            return Decode(File.ReadAllText(file.FullName, new UTF8Encoding(false, true)));
        }
    }
}
