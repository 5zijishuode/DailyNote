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
        static int Heading(string line)
        {
            int exact = Array.IndexOf(Draft.Names, line);
            if (exact >= 0)
                return exact;
            if (line.StartsWith("明日计划（", StringComparison.Ordinal) && line.EndsWith("）", StringComparison.Ordinal))
                return 1;
            return -1;
        }

        internal static string Encode(string[] values, bool pending = false)
        {
            var b = new StringBuilder();
            for (int i = 0; i < 3; i++)
            {
                if (String.IsNullOrWhiteSpace(values[i]))
                    continue;
                if (b.Length > 0)
                    b.AppendLine();
                b.AppendLine(Draft.Names[i] + (pending && i == 1 ? "（AI 建议，待确认）" : ""));
                foreach (var line in values[i].Trim().Replace("\r\n", "\n").Replace("\r", "\n").Split('\n'))
                {
                    if (Heading(line.TrimEnd()) >= 0 || line.StartsWith("\\"))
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
            bool pending = false;
            using (var file = new StringReader(text.TrimStart('\ufeff')))
            {
                for (string line; (line = file.ReadLine()) != null;)
                {
                    int n = Heading(line.TrimEnd());
                    if (n >= 0)
                    {
                        if (n <= last)
                            throw new InvalidDataException();
                        if (n == 1 && line.TrimEnd() != Draft.Names[n])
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
                        if (line.StartsWith("\\\\") || (line.StartsWith("\\") && Heading(line.Substring(1).TrimEnd()) >= 0))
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
                Notes = "",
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
