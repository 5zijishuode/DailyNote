using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace DailyNote
{
    internal sealed class SidebarEntry
    {
        internal string Root, Title, Id, Rollout, IndexRoot;
        internal long Updated;
        internal bool Pinned;
        internal DateTime LocalActivity
        {
            get
            {
                try
                {
                    return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Updated).ToLocalTime();
                }
                catch
                {
                    return DateTime.MinValue;
                }
            }
        }
    }

    // During discovery only query local metadata. Never open conversation bodies
    // while enumerating, searching, suggesting a link or listing exclusions.
    internal static class TitleIndex
    {
        static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
        const string Lib = "winsqlite3.dll";
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        static extern long sqlite3_column_int64(IntPtr stmt, int col);
        static byte[] Utf(string s)
        {
            return Encoding.UTF8.GetBytes(s + "\0");
        }

        static string Column(IntPtr stmt, int col)
        {
            var ptr = sqlite3_column_text(stmt, col);
            if (ptr == IntPtr.Zero)
                return "";
            int size = sqlite3_column_bytes(stmt, col);
            if (size <= 0 || size > 32768)
                return "";
            var buf = new byte[size];
            Marshal.Copy(ptr, buf, 0, size);
            return Encoding.UTF8.GetString(buf);
        }

        static void Read(IntPtr db, string command, CancellationToken token, Action<IntPtr> next)
        {
            IntPtr stmt = IntPtr.Zero;
            try
            {
                if (sqlite3_prepare_v2(db, Utf(command), -1, out stmt, IntPtr.Zero) != 0)
                    throw new InvalidDataException();
                int status;
                while ((status = sqlite3_step(stmt)) == 100)
                {
                    token.ThrowIfCancellationRequested();
                    next(stmt);
                }

                if (status != 101)
                    throw new InvalidDataException();
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                    sqlite3_finalize(stmt);
            }
        }

        internal static string Normalize(string value)
        {
            if (String.IsNullOrWhiteSpace(value))
                return "";
            string path = value.Replace('/', '\\');
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
                path = path.Substring(4);
            if (!Regex.IsMatch(path, @"^[a-zA-Z]:\\"))
                return "";
            try
            {
                return Path.GetFullPath(path).TrimEnd('\\');
            }
            catch
            {
                return "";
            }
        }

        // Only compare a full date + relative project path under known Codex roots.
        // A bare leaf or generic new-chat directory is not a portable identity.
        static string Portable(string path)
        {
            foreach (var root in WorkspaceScanner.Roots())
                if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    string rel = path.Substring(root.Length + 1);
                    if (WorkspaceLocation.IsDateFolder(Path.GetDirectoryName(rel) ?? "") &&
                        !Regex.IsMatch(Path.GetFileName(rel), @"(?i)^(?:new[-_ ]?chat|untitled|新对话|新聊天)(?:[-_ ]?\d+)?$"))
                        return rel;
                }

            return "";
        }

        static string Clean(string name)
        {
            if (String.IsNullOrWhiteSpace(name))
                return "";
            string t = Regex.Replace(name, @"[\x00-\x1f\x7f\u2028\u2029\u202a-\u202e\u2066-\u2069]+", " ").Trim();
            return t.Length > 1024 ? t.Substring(0, 1023) + "…" : t;
        }

        internal static List<SidebarEntry> ReadFile(string path, IEnumerable<Workspace> targets, CancellationToken token)
        {
            var folders = new HashSet<string>(targets.Where(w => !w.Hidden).Select(w => Normalize(w.Root)).Where(x => x.Length > 0), Ci);
            if (folders.Count == 0) return new List<SidebarEntry>();
            return ReadIndex(path, folders, token);
        }

        // Discovery reads the local thread index once, without opening any conversation.
        internal static List<SidebarEntry> Discover(CancellationToken token)
        {
            try { return ReadIndex(DatabasePath(), null, token); }
            catch (OperationCanceledException) { throw; }
            catch (IOException) { return new List<SidebarEntry>(); }
            catch (UnauthorizedAccessException) { return new List<SidebarEntry>(); }
        }

        static List<SidebarEntry> ReadIndex(string path, HashSet<string> folders, CancellationToken token)
        {
            var aliases = folders == null ? null : new HashSet<string>(folders.Select(Portable).Where(s => s.Length > 0), Ci);
            var result = new List<SidebarEntry>();
            if (!File.Exists(path)) return result;
            IntPtr db = IntPtr.Zero;
            try
            {
                const int ReadOnly = 1;
                if (sqlite3_open_v2(Utf(path), out db, ReadOnly, IntPtr.Zero) != 0)
                    return result;
                sqlite3_busy_timeout(db, 350);
                var cols = new HashSet<string>(Ci);
                Read(db, "PRAGMA table_info(threads)", token, s => cols.Add(Column(s, 1)));
                if (!cols.Contains("cwd") || !cols.Contains("archived"))
                    return result;
                // Field identifiers are constants. Never construct SQL from any project data.
                // Legacy CLI indexes can have title instead of name. Do not fall back
                // to first_user_message, which may contain a full private prompt.
                string title = cols.Contains("name") ? "name" : cols.Contains("title") ? "title" : "''";
                string updated = cols.Contains("updated_at_ms") ? "updated_at_ms / 1000" : "0";
                if (cols.Contains("updated_at"))
                    updated = "MAX(COALESCE(updated_at,0), COALESCE(" + updated + ",0))";
                string sql = "SELECT cwd," + title + "," + updated + "," +
                    (cols.Contains("is_pinned") ? "is_pinned" : "0") + "," +
                    (cols.Contains("id") ? "id" : "''") + "," +
                    (cols.Contains("rollout_path") ? "rollout_path" : "''") + "," +
                    (cols.Contains("recency_at") ? "recency_at" : "0") +
                    " FROM threads WHERE archived=0";
                if (cols.Contains("attached_thread_parent_id"))
                    sql += " AND attached_thread_parent_id IS NULL";
                if (cols.Contains("agent_role"))
                    sql += " AND agent_role IS NULL";
                if (cols.Contains("agent_path"))
                    sql += " AND agent_path IS NULL";
                if (cols.Contains("source"))
                    sql += " AND source NOT LIKE '%subagent%'";
                Read(db, sql, token, s =>
                {
                    var cwd = Normalize(Column(s, 0));
                    if (cwd == "" || (folders != null && !folders.Contains(cwd) && !aliases.Contains(Portable(cwd))))
                        return;
                    var name = Clean(Column(s, 1));
                    bool exact = folders == null || folders.Contains(cwd);
                    result.Add(new SidebarEntry { Root = cwd, Title = name, Updated = Math.Max(sqlite3_column_int64(s, 2), sqlite3_column_int64(s, 6)), Pinned = sqlite3_column_int64(s, 3) > 0, Id = exact ? Column(s, 4) : "", Rollout = exact ? Normalize(Column(s, 5)) : "" });
                });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                result.Clear();
            }
            finally
            {
                if (db != IntPtr.Zero)
                    sqlite3_close(db);
            }

            return result;
        }

#if QA
        // Never discover real Codex sessions from a test executable.
        internal static string FixtureHome;
#endif
        internal static string Home()
        {
#if QA
            string home = FixtureHome;
            if (String.IsNullOrEmpty(home))
                return null;
#else
            string home = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (String.IsNullOrWhiteSpace(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
#endif
            if (!Regex.IsMatch(home, @"^[A-Za-z]:[\\/]") || !Directory.Exists(home))
                return null;
            return Normalize(home);
        }

        static string DatabasePath()
        {
            var home = Home();
            if (home == null)
                return null;
            return new DirectoryInfo(home).GetFiles("state_*.sqlite").Where(f => Regex.IsMatch(f.Name, @"^state_\d{1,6}\.sqlite$") && (f.Attributes & FileAttributes.ReparsePoint) == 0).OrderByDescending(f => int.Parse(Regex.Match(f.Name, @"\d+").Value)).Select(f => f.FullName).FirstOrDefault();
        }

        internal static void Attach(List<Workspace> projects, CancellationToken token)
        {
            if (!projects.Any(w => !w.Hidden))
                return;
            try
            {
                var rows = ReadFile(DatabasePath(), projects, token);
                Assign(projects, rows, token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            { /* Unknown index versions never block a file-only selection. */
            }
        }

        internal static bool ActiveSince(SidebarEntry e, DateTime start)
        {
            return !String.IsNullOrEmpty(e.Id) && !String.IsNullOrEmpty(e.Rollout) &&
                ((e.LocalActivity.Date >= start && e.LocalActivity.Date <= DateTime.Today) || Conversation.MetadataSince(e, start));
        }

        internal static void Assign(List<Workspace> projects, IEnumerable<SidebarEntry> rows, CancellationToken token)
        {
            var groups = rows.Where(e => !String.IsNullOrWhiteSpace(e.Title)).GroupBy(e => Normalize(e.Root), Ci).Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Pinned).ThenByDescending(r => r.Updated).Select(r => Clean(r.Title)).Where(n => n.Length > 0).Distinct(Ci).ToList(), Ci);
            var dated = groups.Keys.Where(k => Portable(k).Length != 0).ToLookup(k => Portable(k), Ci);
            var chatRows = rows.Where(e => !String.IsNullOrEmpty(e.Id) && !String.IsNullOrEmpty(e.Rollout)).ToLookup(e => Normalize(e.Root), Ci);
            var visible = new HashSet<string>(projects.Where(w => !w.Hidden && (w.Files.Count > 0 || w.Manual || w.Day == DateTime.MinValue)).Select(w => Normalize(w.Root)), Ci);
            foreach (var w in projects)
            {
                token.ThrowIfCancellationRequested();
                w.Titles.Clear();
                w.Chats.Clear();
                w.Kind = "";
                w.HasBuild = false;
                w.BuildParent = null;
                if (w.Hidden)
                    continue;
                string root = Normalize(w.Root);
                // Migrated labels and inferred build groups never confer read access.
                // A conversation must belong to this precise workspace.
                if (w.Day != DateTime.MinValue)
                {
                    foreach (var e in chatRows[root].OrderByDescending(x => x.Updated).GroupBy(x => x.Id, Ci).Select(g => g.First()))
                    {
                        // A thread active after the end may still have older turns in range.
                        // Never inspect its messages until the user explicitly selects it.
                        if (ActiveSince(e, w.Start))
                            w.Chats.Add(e);
                    }
                }

                List<string> titles;
                if (groups.TryGetValue(root, out titles))
                    w.Titles.AddRange(titles);
                else
                {
                    var ties = dated[Portable(root)].ToArray();
                    if (ties.Length == 1 && !visible.Contains(ties[0]))
                    {
                        w.Titles.AddRange(groups[ties[0]]);
                        w.Kind = "迁移目录";
                    }
                }
            }

            InferBuilds(projects, token);
        }

        // A working FPGA directory often sits outside its chat. Show an explicitly
        // inferred link only with four independent matching implementation reports,
        // a nearby build timestamp and a single possible titled source. Do not open files.
        static readonly HashSet<string> reports = new HashSet<string>(new[] { "timing.rpt", "usage.rpt", "drc.rpt", "pins.rpt", "route.rpt", "utilization.rpt", "timing_summary.rpt" }, Ci);
        internal static bool BuildEvidence(ChangedFile file)
        {
            return file.Ext == "bit" || file.Ext == "xpr" || (reports.Contains(file.Name) && file.Size >= 512);
        }

        static void InferBuilds(List<Workspace> projects, CancellationToken token)
        {
            var sources = projects.Where(w => w.HasTitle && w.Titles.Count == 1).Select(w => new { Work = w, Reports = w.Files.Where(f => reports.Contains(f.Name) && f.Size >= 512 && Regex.IsMatch(f.Rel ?? "", @"(?i)^outputs?/")).ToList() }).Where(w => w.Reports.Count >= 4).ToList();
            if (sources.Count == 0)
                return;
            foreach (var w in projects.Where(w => !w.Hidden && !w.HasTitle && w.Files.Any(f => f.Ext == "bit" || f.Ext == "xpr")))
            {
                token.ThrowIfCancellationRequested();
                var local = w.Files.Where(f => reports.Contains(f.Name) && f.Size >= 512).ToLookup(f => f.Name, Ci);
                if (local.Count < 4)
                    continue;
                var matches = sources.Where(s => s.Reports.GroupBy(f => Path.GetDirectoryName(f.Rel), Ci).Any(batch =>
                {
                    var shared = batch.Where(f => local[f.Name].Any(x => x.Size == f.Size && Math.Abs((x.When - f.When).TotalSeconds) <= 120)).GroupBy(f => f.Name, Ci).Select(g => g.First()).ToList();
                    return shared.Count >= 4 && shared.Sum(f => f.Size) >= 65536;
                })).Take(2).ToArray();
                if (matches.Length == 1)
                {
                    w.BuildParent = matches[0].Work;
                    w.BuildParent.HasBuild = true;
                    w.Titles.Add(w.BuildParent.Caption);
                    w.Kind = "FPGA 构建";
                }
            }
        }
    }
}
