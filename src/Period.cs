using System;
using System.Globalization;

namespace DailyNote
{
    // Both endpoints are inclusive local calendar dates, never a rolling 168-hour window.
    internal sealed class Period
    {
        internal readonly DateTime First, Last;
        internal readonly bool Weekly;
        internal Period(DateTime first, DateTime last, bool weekly)
        {
            First = first.Date;
            Last = last.Date;
            Weekly = weekly;
            if (First > Last || (Last - First).Days > 6) throw new ArgumentOutOfRangeException("first");
        }
        internal static Period Default(bool weekly)
        {
            var today = DateTime.Today;
            return new Period(today.AddDays(weekly ? -6 : 0), today, weekly);
        }
        internal bool Current { get { return Last <= DateTime.Today && First >= DateTime.Today.AddDays(-6); } }
        internal bool TodayOnly { get { return !Weekly && First == DateTime.Today && Last == First; } }
        internal string Kind { get { return Weekly ? "周报" : "日报"; } }
        internal string[] Names { get { return Weekly ? WeekNames : Draft.Names; } }
        internal static readonly string[] WeekNames = { "本周总结", "下周计划", "需要协调与帮助" };
        internal static string Iso(DateTime date) { return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        internal string Range { get { return First == Last ? Iso(Last) : Iso(First) + " 至 " + Iso(Last); } }
        internal string Caption { get { return First == Last ? Last.ToString("MM/dd") : First.ToString("MM/dd") + " – " + Last.ToString("MM/dd"); } }
        internal bool Matches(ImportItem item) { return item.Start == First && item.Day == Last; }
    }
}
