using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DailyNote
{
    // An in-memory snapshot of what the bounded extractor has already approved.
    // Keep captions separate from bodies: the same report can be copied under a
    // different date or path. No reads, parsing of user text or fuzzy comparison.
    internal sealed class FileMaterial
    {
        sealed class Part
        {
            internal string File, Body, Display, DisplayBody;
            internal bool Check;
        }

        sealed class IndexRow
        {
            internal string Header, Day;
            internal KeyValuePair<string, string>[] Files;
        }

        const string CheckTitle = "【较新的检查记录】先后顺序按文件更新时间排列，仅代表所列检查的范围。";
        readonly List<Part> parts = new List<Part>();
        readonly List<IndexRow> index = new List<IndexRow>();
        internal int Length { get; private set; }
        internal int IndexLength { get; private set; }
        internal bool Partial;

        internal void Add(ChangedFile file, string header, string body, bool check, string identity = null)
        {
            if (check && parts.Count == 0) Length += CheckTitle.Length + Environment.NewLine.Length;
            string display = header + body + Environment.NewLine;
            parts.Add(new Part { File = file.Rel, Body = identity ?? body, Display = display, DisplayBody = body, Check = check });
            Length += display.Length;
        }

        static string Names(string header, IEnumerable<string> names)
        {
            return header + Evidence.Shorten(String.Join("、", names.Distinct()), 340);
        }

        internal void AddNames(string header, IEnumerable<ChangedFile> files)
        {
            var candidates = files.ToList();
            var safe = candidates.Select(f => new KeyValuePair<string, string>(f.Rel, Evidence.Shorten(Evidence.Safe(f.Name), 68)))
                .Where(p => p.Value.Length > 0).ToArray();
            if (safe.Length == 0) return;
            index.Add(new IndexRow { Header = header, Day = Period.Iso(candidates[0].When), Files = safe });
            IndexLength += Names(header, safe.Select(p => p.Value)).Length + Environment.NewLine.Length;
        }

        // If an edited owner leaves the selection, keep deleted bodies out of
        // the other already-selected copies, even if the original becomes hidden.
        internal static void PreserveRemovals(IEnumerable<ImportItem> selection)
        {
            foreach (var family in ImportItem.Projects(selection.Where(x => x.Material != null)))
            {
                var removed = new HashSet<string>(family.SelectMany(x => x.Redacted), StringComparer.Ordinal);
                foreach (var item in family.Where(x => x.ChangedFiles))
                {
                    var edited = (item.EditedText ?? "").Replace("\r\n", "\n");
                    foreach (var part in item.Material.parts)
                        if (item.Reviewed.Contains(part.Body) && !edited.Contains(part.DisplayBody.Replace("\r\n", "\n")))
                            removed.Add(part.Body);
                }
                if (removed.Count == 0) continue;
                foreach (var item in family)
                    item.Redacted = item.Material.parts.Where(part => removed.Contains(part.Body)).Select(part => part.Body).ToArray();
            }
        }

        // Prefer the main directory. If it isn't checked, the first selected build
        // owns shared evidence. Only related roots compete for the same excerpts.
        internal static void Reconcile(IEnumerable<ImportItem> selection)
        {
            foreach (var family in ImportItem.Projects(selection.Where(x => x.Material != null)))
            {
                // Reserve everything the user saw when editing, including any
                // passages they removed, so another directory cannot put it back.
                var used = new HashSet<string>(family.SelectMany(x => x.Reviewed), StringComparer.Ordinal);
                foreach (var item in family.OrderBy(x => x.ParentRoot != null))
                    item.Material.Apply(item, used);
            }
        }

        sealed class Merge
        {
            internal readonly HashSet<string> Used, Kept;
            internal readonly HashSet<string> OmittedFiles = new HashSet<string>();
            internal readonly HashSet<string> RetainedFiles = new HashSet<string>();
            internal int Count;

            internal Merge(ImportItem item, HashSet<string> used)
            {
                Used = used;
                Kept = new HashSet<string>(item.Reviewed, StringComparer.Ordinal);
            }
        }

        internal void Apply(ImportItem item, HashSet<string> used)
        {
            if (item.ChangedFiles && String.IsNullOrWhiteSpace(item.EditedText)) return;
            var merge = new Merge(item, used);
            var text = new StringBuilder();
            foreach (var part in parts)
            {
                if (merge.Kept.Contains(part.Body)) continue;
                if (item.Redacted.Contains(part.Body))
                {
                    merge.OmittedFiles.Add(part.File);
                    continue;
                }
                if (merge.Used.Contains(part.Body))
                {
                    merge.OmittedFiles.Add(part.File);
                    merge.Count++;
                    continue;
                }
                merge.Kept.Add(part.Body);
                if (part.Check && text.Length == 0) text.AppendLine(CheckTitle);
                text.Append(part.Display);
                merge.RetainedFiles.Add(part.File);
            }

            if (item.ChangedFiles)
            {
                // Restore only previously suppressed bodies. Never regenerate an
                // edited file list, infer edits from formatting or trim user input.
                item.Text = item.EditedText;
                if (text.Length > 0) item.Text += "\r\n\r\n" + Normalize(text);
            }
            else item.Text = Render(text, merge);
            item.Included = merge.Kept.ToArray();
            item.Merged = merge.Count;
            used.UnionWith(merge.Kept);
        }

        static string Normalize(StringBuilder text)
        {
            return Evidence.Shorten(text.ToString().Trim(), Evidence.Limit).Replace("\n", "\r\n").Replace("\r\r", "\r");
        }

        string Render(StringBuilder text, Merge merge)
        {
            var lines = new List<string>();
            foreach (var row in index)
            {
                var names = new List<string>();
                foreach (var file in row.Files)
                {
                    bool hasBody = merge.RetainedFiles.Contains(file.Key);
                    if (!hasBody && merge.OmittedFiles.Contains(file.Key)) continue;
                    // A repeated label adds no information. Never use a name to discard a body.
                    string key = "\0name:" + row.Day + ":" + file.Value;
                    if (!hasBody && merge.Used.Contains(key))
                    {
                        merge.Count++;
                        continue;
                    }
                    names.Add(file.Value);
                    merge.Kept.Add(key);
                }
                if (names.Count > 0) lines.Add(Names(row.Header, names));
            }
            if (lines.Count > 0) text.AppendLine().AppendLine(String.Join(Environment.NewLine, lines));
            if (Partial && text.Length > 0) text.AppendLine("（部分文件已变动、过大、无法读取或超出摘录范围。）");
            return Normalize(text);
        }
    }
}
