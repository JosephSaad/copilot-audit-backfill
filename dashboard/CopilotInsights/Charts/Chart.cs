using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Charts;

public enum Fmt { Count, Percent, Decimal1, Days }

/// <summary>
/// One series. Slot is the categorical color (1-8, fixed per entity, never by rank). ToEnd: a count held on a day, such
/// as licenses, which a line draws to the period's last day, through the points the other lines leave out (a week not
/// yet over, the days held back). Those are left out because a part-week of use, or a day whose records are still
/// arriving, dips; a count held on a day does neither, and so its line ends on the same number as the headline.
/// </summary>
public sealed record Series(string Name, IReadOnlyList<double?> Values, int Slot, bool ToEnd = false);

/// <summary>A bar: Note goes in its tooltip; Shown is printed beside its value, such as "2 of 2" under a rate.</summary>
public sealed record Bar(string Label, double? Value, string? Href = null, string? Note = null, int Slot = 1, string? Shown = null);

/// <summary>
/// A chart that can draw itself again at another width. Drawn at 720 units by default; a page
/// draws one in a half-width panel at a narrower width, so its text comes out the same size as
/// in a full-width panel (the SVG scales to its panel).
/// </summary>
public sealed class ChartSvg(string value, Func<string> draw) : HtmlString(value)
{
    public string Render(int width) => Chart.At(width, draw);
}

/// <summary>An event on a trend: a rollout wave, a training push, an outage (dash.EventMarker), at the point it falls in, and its day.</summary>
public sealed record Marker(int Index, string Label, string Kind, DateTime? Day = null);

/// <summary>
/// A trend's labels, with the events that fall in it. Line and Columns draw each event as a numbered badge above
/// the plot and a dashed rule through it, with a key under the chart: nothing is written over the data.
/// </summary>
public sealed class Axis(IEnumerable<string> labels) : List<string>(labels)
{
    public List<Marker> Markers { get; } = [];

    /// <summary>
    /// The points not drawn: the weeks the period covers only in part, the first when it starts after a
    /// Saturday and the last while it is under way. Each counted a few days against the whole weeks' seven, so every
    /// weekly line ended in a drop that was only the calendar: on a Saturday, the last point was one day's people. Line,
    /// Columns, Heatmap and Sparkline leave them out, with their events; the page's other figures still count their days.
    /// On a daily trend they are the days held back: the two newest days of records, which may not all be in yet.
    /// </summary>
    public HashSet<int> Partial { get; } = [];

    /// <summary>
    /// Said in a line under each chart drawn over this axis: how far a daily trend is shown and why it stops short
    /// of the period. On the page itself, not behind an information icon, so a chart copied out still says it.
    /// </summary>
    public string? Note { get; set; }

    /// <summary>
    /// The period's last day as a label ("16 Nov"), on a weekly trend: where its last week is not over, a line drawn to
    /// the end (<see cref="Series.ToEnd"/>) ends there, under this label rather than the week's Friday still to come.
    /// </summary>
    public string? LastDay { get; set; }

    /// <summary>On an axis as drawn: the first point drawn only for the lines that run to the end (<see cref="Series.ToEnd"/>).</summary>
    public int? ToEndFrom { get; set; }
}

/// <summary>
/// Server-rendered SVG charts. Colors come from CSS variables (--s1..--s8,
/// --q0..--q8), so light and dark themes swap in site.css. Every mark carries
/// data-tip, which site.js shows as a tooltip; text uses the ink colors,
/// never a series color.
/// </summary>
public static class Chart
{
    static readonly CultureInfo Ci = CultureInfo.InvariantCulture;
    [ThreadStatic] static int _w;
    /// <summary>The drawing width in viewBox units: 720, or the panel's (see ChartSvg).</summary>
    static int W => _w == 0 ? 720 : _w;
    /// <summary>No chart is drawn more than 1.3 times its units, so its text stays near its set size however wide the panel.</summary>
    static string MaxWidth => $" style=\"max-width:{N(W * 1.3)}px\"";

    internal static string At(int width, Func<string> draw)
    {
        var before = _w;
        _w = width;
        try { return draw(); }
        finally { _w = before; }
    }

    static HtmlString Svg(Func<HtmlString> draw)
    {
        var first = draw();
        return first.Value is { } v && v.Contains("<svg class=\"chart") ? new ChartSvg(v, () => draw().Value ?? "") : first;
    }

    /*
        The right margin (line-end labels), bottom margin (axis labels) and height are set per chart from
        the labels it draws, so every label is shown whole: nothing on a page is cut short with "…".
        Charts render synchronously, so a thread's layout belongs to the chart being drawn.
    */
    [ThreadStatic] static int _r, _b, _h, _t, _l;
    /// <summary>The left margin: 52, or wider where the axis's longest label (a count in the millions) needs it.</summary>
    static int L => _l == 0 ? 52 : _l;
    static int R => _r == 0 ? 110 : _r;
    /// <summary>The top margin: 14, or 34 with a strip for event badges above the plot.</summary>
    static int T => _t == 0 ? 14 : _t;
    static int B => _b == 0 ? 30 : _b;
    static int H => _h == 0 ? 250 : _h;

    sealed class Layout : IDisposable
    {
        public Layout(int r = 110, int b = 30, int t = 14, int l = 0) { _r = r; _b = b; _t = t; _l = l; _h = 220 + b + (t - 14); }
        public void Dispose() { _r = 0; _b = 0; _h = 0; _t = 0; _l = 0; }
    }

    /// <summary>The left margin for an axis whose top label is <paramref name="top"/>: room for it whole, beside the axis.</summary>
    static int LeftFor(double top, Fmt f) => (int)Math.Max(52, Math.Ceiling(TextW(Format(top, f))) + 10);

    /// <summary>Approximate width of a label at 11-12px, in viewBox units.</summary>
    static double TextW(string s) => s.Length * 6.3;

    /// <summary>Words packed into lines of at most <paramref name="n"/> characters (a word longer than that keeps its own line).</summary>
    static List<string> WrapLines(string s, int n)
    {
        /* Break at spaces, and inside a long word after / _ - . (a site address, a schema name) so no line outruns its room. */
        var pieces = new List<(string Text, bool Space)>();
        foreach (var w in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (w.Length <= n) { pieces.Add((w, true)); continue; }
            var parts = System.Text.RegularExpressions.Regex.Split(w, "(?<=[/_\\-\\.])");
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0) pieces.Add((parts[i], i == 0));
        }
        var lines = new List<string>();
        var cur = "";
        foreach (var (text, space) in pieces)
        {
            var join = cur.Length == 0 ? text : cur + (space ? " " : "") + text;
            if (cur.Length == 0 || join.Length <= n) cur = join;
            else { lines.Add(cur); cur = text; }
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines.Count == 0 ? [""] : lines;
    }

    /// <summary>Lines as tspans under one text element, the first at its y.</summary>
    static string Tspans(IReadOnlyList<string> lines, double x, double lineH = 11) =>
        string.Concat(lines.Select((l, i) => $"<tspan x=\"{N(x)}\" dy=\"{(i == 0 ? 0 : lineH)}\">{E(l)}</tspan>"));

    /// <summary>The axis labels drawn for a trend: which points, and the lines each wraps to.</summary>
    static List<(int I, List<string> Lines)> AxisLabels(IReadOnlyList<string> x, double spacing)
    {
        var every = Math.Max(1, (int)Math.Ceiling(x.Count / 8.0));
        /* Fewer labels where even wrapped they would run into each other (a year of weeks and a year of forecast
           in a half-width chart drew "w/e 22 May" over its neighbor). A word does not break, so the widest line decides. */
        int Room(int e) => Math.Max(6, (int)(spacing * e / 6.3) - 1);
        while (every < x.Count)
        {
            var e = every;
            var widest = Enumerable.Range(0, x.Count).Where(i => i % e == 0 || i == x.Count - 1).Max(i => WrapLines(x[i], Room(e)).Max(l => l.Length));
            if ((widest + 1) * 6.3 <= spacing * every) break;
            every++;
        }
        var room = Room(every);
        var list = new List<(int, List<string>)>();
        for (var i = 0; i < x.Count; i++)
            /* A label too near the last is left out where labels are thinned; where every point has room for its own (every
               is 1), none is: six months drew five labels, the one before the last missing. */
            if ((i % every == 0 && (i == x.Count - 1 || every == 1 || x.Count - 1 - i >= Math.Max(2, every * 0.85))) || i == x.Count - 1)
                list.Add((i, WrapLines(x[i], room)));
        return list;
    }

    /// <summary>The bottom margin the axis labels need: one line is the usual 30.</summary>
    static int BottomFor(IReadOnlyList<string> x, double plotWidth)
    {
        if (x.Count == 0) return 30;
        var lines = AxisLabels(x, plotWidth / Math.Max(1, x.Count - 1)).Max(l => l.Lines.Count);
        return 30 + (Math.Min(lines, 4) - 1) * 11;
    }

    public static string Format(double? v, Fmt f) => v is null ? "—" : f switch
    {
        Fmt.Percent => v.Value.ToString("0.#%", CultureInfo.CurrentCulture),
        Fmt.Decimal1 => v.Value.ToString("#,0.0", CultureInfo.CurrentCulture),
        Fmt.Days => v.Value.ToString("#,0.#", CultureInfo.CurrentCulture) + " d",
        _ => v.Value.ToString("#,0", CultureInfo.CurrentCulture),
    };

    static string E(string s) => WebUtility.HtmlEncode(s);
    static string N(double d) => d.ToString("0.##", Ci);

    /// <summary>A round axis top and step for a maximum.</summary>
    static (double top, double step) Nice(double max, Fmt f)
    {
        if (f == Fmt.Percent) return max <= 0.5 ? (0.5, 0.1) : (1.0, 0.25);
        if (max <= 0) return (4, 1);
        var raw = max / 4;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * mag).First(s => s >= raw);
        return (Math.Ceiling(max / step) * step, step);
    }

    static string Empty(string text) =>
        $"<div class=\"empty-chart\">{E(text)}</div>";

    static void Grid(StringBuilder sb, double top, double step, Fmt f, Func<double, double> y)
    {
        for (double v = 0; v <= top + step / 2; v += step)
        {
            var yy = y(v);
            sb.Append($"<line class=\"grid\" x1=\"{L}\" x2=\"{W - R}\" y1=\"{N(yy)}\" y2=\"{N(yy)}\"/>");
            sb.Append($"<text class=\"tick\" x=\"{L - 8}\" y=\"{N(yy + 4)}\" text-anchor=\"end\">{E(Format(v, f))}</text>");
        }
    }

    static void XLabels(StringBuilder sb, IReadOnlyList<string> x, Func<int, double> xpos)
    {
        /* Names (departments, units) longer than the space between ticks wrap onto more lines; the chart is taller for them. */
        var spacing = x.Count > 1 ? xpos(1) - xpos(0) : 400;
        foreach (var (i, lines) in AxisLabels(x, spacing))
            sb.Append($"<text class=\"tick\" x=\"{N(xpos(i))}\" y=\"{H - B + 20}\" text-anchor=\"middle\">{Tspans(lines.Take(4).ToList(), xpos(i))}</text>");
    }

    /// <summary>The points drawn, where an axis leaves some out (see <see cref="Axis.Partial"/>); null when every point is.</summary>
    static List<int>? Drawn(IReadOnlyList<string> x) =>
        x is Axis a && a.Partial.Count > 0 ? Enumerable.Range(0, x.Count).Where(i => !a.Partial.Contains(i)).ToList() : null;

    /// <summary>A trend as drawn: its labels and their events at their new places, and each series' values, without the partial points.</summary>
    static (IReadOnlyList<string> X, IReadOnlyList<Series> Series) Whole(IReadOnlyList<string> x, IReadOnlyList<Series> series)
    {
        if (Drawn(x) is not { } keep) return (x, series);
        var a = (Axis)x;
        var labels = keep.Select(i => x[i]).ToList();
        var note = a.Note;
        int? from = null;
        /* A line that runs to the end takes the points after the last one drawn: the week under way, under the
           period's last day, or the days held back. The other lines have no value there. */
        var tail = Enumerable.Range(0, x.Count).Where(i => i > (keep.Count > 0 ? keep[^1] : -1)).ToList();
        if (tail.Count > 0 && series.Where(s => s.ToEnd).ToList() is { Count: > 0 } toEnd)
        {
            from = keep.Count;
            keep = [.. keep, .. tail];
            labels.AddRange(tail.Select(i => i == x.Count - 1 && a.LastDay is { } day ? day : x[i]));
            if (note is not null)
                note += $" {string.Join(" and ", toEnd.Select(s => s.Name))} {(toEnd.Count > 1 ? "run" : "runs")} to {labels[^1]}: a count held on each day, it does not wait for late records.";
        }
        var axis = new Axis(labels) { Note = note, ToEndFrom = from };
        foreach (var m in a.Markers)
            if (keep.IndexOf(m.Index) is var j and >= 0) axis.Markers.Add(m with { Index = j });
        return (axis, series.Select(s => s with
        {
            Values = keep.Select((i, j) => from is { } f && j >= f && !s.ToEnd ? null : s.Values.ElementAtOrDefault(i)).ToList()
        }).ToList());
    }

    /// <summary>A heatmap's columns as drawn, without the partial points.</summary>
    static (IReadOnlyList<string> Cols, double?[,] Values) Whole(IReadOnlyList<string> cols, double?[,] values)
    {
        if (Drawn(cols) is not { } keep) return (cols, values);
        var v = new double?[values.GetLength(0), keep.Count];
        for (var r = 0; r < values.GetLength(0); r++)
            for (var c = 0; c < keep.Count; c++) v[r, c] = values[r, keep[c]];
        return (new Axis(keep.Select(i => cols[i])) { Note = ((Axis)cols).Note }, v);
    }

    /// <summary>The line under a chart whose newest days are held back (see <see cref="Axis.Note"/>); nothing where there is none.</summary>
    public static string Held(string? note) => note is null ? "" : $"<p class=\"held\">{E(note)}</p>";

    static string Held(IReadOnlyList<string> x) => Held((x as Axis)?.Note);

    /// <summary>The top margin a trend needs: room for the event badges when it has any.</summary>
    static int TopFor(IReadOnlyList<string> x) => x is Axis a && a.Markers.Any(m => m.Index >= 0 && m.Index < x.Count) ? 34 : 14;

    /// <summary>
    /// The events on the axis: a numbered badge each in the strip above the plot, a light dashed rule
    /// through the plot where it falls, and the key under the chart, which this returns. Events at one point
    /// share a badge; badges too close to tell apart step to the right, joined to their rule by a short line.
    /// </summary>
    static string Markers(StringBuilder sb, IReadOnlyList<string> x, Func<int, double> xpos)
    {
        if (x is not Axis a) return "";
        var groups = a.Markers.Where(m => m.Index >= 0 && m.Index < x.Count).GroupBy(m => m.Index).OrderBy(g => g.Key).ToList();
        if (groups.Count == 0) return "";
        var key = new StringBuilder("<ol class=\"mkey\">");
        var last = double.MinValue;
        var by = T - 15;
        for (var n = 0; n < groups.Count; n++)
        {
            var g = groups[n];
            var xx = xpos(g.Key);
            var bx = Math.Min(Math.Max(xx, last + 19), W - 10);
            last = bx;
            string Day(Marker m) => m.Day?.ToString("d MMM", Ci) ?? x[g.Key];
            var tip = string.Join("; ", g.Select(m => $"{Day(m)}: {m.Label} ({m.Kind.ToLowerInvariant()})"));
            sb.Append($"<line class=\"marker\" x1=\"{N(xx)}\" x2=\"{N(xx)}\" y1=\"{T}\" y2=\"{H - B}\"/>");
            if (Math.Abs(bx - xx) > 0.5) sb.Append($"<line class=\"mjoin\" x1=\"{N(bx)}\" y1=\"{by + 8}\" x2=\"{N(xx)}\" y2=\"{T}\"/>");
            sb.Append($"<rect class=\"mhit\" x=\"{N(xx - 4)}\" y=\"{T}\" width=\"8\" height=\"{H - T - B}\" data-tip=\"{E(tip)}\"/>");
            sb.Append($"<g class=\"mbadge\" data-tip=\"{E(tip)}\"><title>{E(tip)}</title><circle cx=\"{N(bx)}\" cy=\"{by}\" r=\"8\"/>" +
                      $"<text x=\"{N(bx)}\" y=\"{by + 3.5}\" text-anchor=\"middle\">{n + 1}</text></g>");
            key.Append($"<li><span class=\"k\">{n + 1}</span>{E(string.Join(" · ", g.Select(m => $"{Day(m)} {m.Label}")))}</li>");
        }
        return key.Append("</ol>").ToString();
    }

    /// <summary>One group in an adoption ranking: licensed people who used Copilot, of those licensed.</summary>
    public sealed record AdoptionGroup(string Name, int Active, int Licensed, string? Href = null, string? Note = null);

    /// <summary>
    /// Adoption ranked across groups: only groups with at least <paramref name="min"/> license holders are
    /// ranked, highest first and, at the same rate, the larger first; the rest are one bar at the end, so no bar
    /// rests on one or two people. That bar reaches the minimum too, the smallest ranked groups joining it where
    /// needed (see <see cref="CopilotInsights.Data.SmallGroups"/>). Each bar shows its "a of b" beside the rate.
    /// </summary>
    public static HtmlString Adoption(IEnumerable<AdoptionGroup> groups, int min, string aria, int take = 20)
    {
        var (ranked, few) = CopilotInsights.Data.SmallGroups.Split(groups.Where(g => g.Licensed > 0), g => g.Licensed, min);
        var bars = ranked
            .OrderByDescending(g => g.Active / (double)g.Licensed).ThenByDescending(g => g.Licensed).Take(take)
            .Select(g => new Bar(g.Name, g.Active / (double)g.Licensed, g.Href, g.Note ?? $"{g.Active:#,0} of {g.Licensed:#,0} licensed", Shown: $"{g.Active:#,0} of {g.Licensed:#,0}"))
            .ToList();
        /* Not drawn when even all of them together are under the minimum: with nothing ranked to join it, that
           bar was the rate of one or two license holders. */
        if (few.Count > 0 && few.Sum(g => g.Licensed) >= min)
        {
            int a = few.Sum(g => g.Active), l = few.Sum(g => g.Licensed);
            bars.Add(new Bar(few.Count == 1 ? "A smaller group" : $"{few.Count:#,0} smaller groups, combined", a / (double)l, Note: $"{a:#,0} of {l:#,0} licensed, across {few.Count:#,0}", Slot: 2, Shown: $"{a:#,0} of {l:#,0}"));
        }
        return Bars(bars, Fmt.Percent, aria, 1);
    }

    public static HtmlString Legend(IEnumerable<Series> series) =>
        new("<div class=\"legend\">" + string.Concat(series.Select(s =>
            $"<span><i class=\"sw\" style=\"background:var(--s{s.Slot})\"></i>{E(s.Name)}</span>")) + "</div>");

    /// <summary>Lines over the weeks, one axis from zero. Direct labels at the line ends for up to four series.</summary>
    public static HtmlString Line(IReadOnlyList<string> x, IReadOnlyList<Series> series, Fmt f, string aria, double? max = null)
    {
        var (wx, ws) = Whole(x, series);
        return Svg(() => LineAt(wx, ws, f, aria, max));
    }

    static HtmlString LineAt(IReadOnlyList<string> x, IReadOnlyList<Series> series, Fmt f, string aria, double? max)
    {
        if (x.Count == 0 || series.All(s => s.Values.All(v => v is null))) return new(Empty("No data for this period."));
        var top0 = max ?? series.SelectMany(s => s.Values).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max();
        var (top, step) = Nice(top0, f);
        /* Drawn narrow (a phone, 2.4.10) with a legend above it, a line's end carries its value alone: the name is in the
           legend, and beside the line it took half the chart. So too where a name and its value would not fit the widest
           margin allowed, as on the forecast chart: the name is then in the legend, whole, rather than cut with "…". */
        var fullLabel = series.Count > 4 ? 0 : series.Select(s => TextW(s.Name + " " + Format(s.Values.LastOrDefault(v => v.HasValue), f))).DefaultIfEmpty(0).Max();
        var compact = series.Count <= 4 && ((W <= 380 && series.Count >= 2) || fullLabel + 16 > Math.Max(110, W * 0.42));
        var endLabel = series.Count > 4 ? 0 : series.Select(s => TextW((compact ? "" : s.Name + " ") + Format(s.Values.LastOrDefault(v => v.HasValue), f))).DefaultIfEmpty(0).Max();
        var r = (int)Math.Clamp(endLabel + 16, compact ? 48 : 110, Math.Max(110, W * 0.42));
        var l = LeftFor(top, f);
        using var layout = new Layout(r, BottomFor(x, W - r - l), TopFor(x), l);
        double X(int i) => x.Count == 1 ? (L + W - R) / 2.0 : L + i * (W - R - L) / (double)(x.Count - 1);
        double Y(double v) => T + (H - T - B) * (1 - v / top);
        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {W} {H}\"{MaxWidth} role=\"img\" aria-label=\"{E(aria)}\">");
        Grid(sb, top, step, f, Y);
        XLabels(sb, x, X);
        var labelYs = new List<double>();
        foreach (var s in series)
        {
            var pts = s.Values.Select((v, i) => (v, i)).Where(p => p.v.HasValue).ToList();
            if (pts.Count == 0) continue;
            var d = string.Join(" ", pts.Select((p, j) => $"{(j == 0 ? "M" : "L")}{N(X(p.i))},{N(Y(p.v!.Value))}"));
            sb.Append($"<path class=\"line\" d=\"{d}\" style=\"stroke:var(--s{s.Slot})\"/>");
            var last = pts[^1];
            sb.Append($"<circle class=\"end\" cx=\"{N(X(last.i))}\" cy=\"{N(Y(last.v!.Value))}\" r=\"4\" style=\"fill:var(--s{s.Slot})\"/>");
            if (series.Count <= 4)
            {
                var ly = Place(labelYs, Y(last.v!.Value) + 4);
                var val = Format(last.v, f);
                sb.Append($"<text class=\"dlabel\" x=\"{N(X(last.i) + 9)}\" y=\"{N(ly)}\">{E(compact ? val : s.Name + " " + val)}</text>");
            }
        }
        /* Hover: one column per week carrying every series' value. */
        var toEndFrom = (x as Axis)?.ToEndFrom;
        for (var i = 0; i < x.Count; i++)
        {
            /* A point drawn only for the lines that run to the end names those lines alone, not the others as "—". */
            var tip = x[i] + ": " + string.Join("; ", series.Where(s => toEndFrom is not { } te || i < te || s.ToEnd).Select(s => $"{s.Name} {Format(s.Values.ElementAtOrDefault(i), f)}"));
            var w = x.Count == 1 ? 60 : (W - R - L) / (double)(x.Count - 1);
            sb.Append($"<rect class=\"hit\" x=\"{N(X(i) - w / 2)}\" y=\"{T}\" width=\"{N(w)}\" height=\"{H - T - B}\" data-tip=\"{E(tip)}\" data-x=\"{N(X(i))}\"/>");
        }
        var events = Markers(sb, x, X);
        sb.Append($"<line class=\"cross\" x1=\"0\" x2=\"0\" y1=\"{T}\" y2=\"{H - B}\"/></svg>");
        return new((series.Count >= 2 || compact ? Legend(series).Value : "") + sb + events + Held(x));
    }

    /// <summary>
    /// The weekly Copilot email's chart, drawn as the email draws its picture (tools\Send-CopilotWeeklyReport.ps1,
    /// New-WeeklyChartPng), so the page shows what the email showed: actions taken as a shaded area on the right axis,
    /// users enabled and users active as lines on the left one, each point labeled with its value and the last week's
    /// label bold and larger, every week labeled, the legend under the chart in the email's order (the area, then the
    /// lines), the email's colors on its white ground, and each axis's top and step as the email works them out
    /// (<see cref="Data.WeeklyEmail.Scale"/>). A missing users enabled value is a gap with no label.
    /// </summary>
    public static HtmlString EmailCombo(IReadOnlyList<string> x, Series enabled, Series active, Series actions, string aria,
                                        string leftTitle, string rightTitle, string xTitle) =>
        Svg(() => EmailComboAt(x, enabled, active, actions, aria, leftTitle, rightTitle, xTitle));

    /// <summary>The email chart's size, its image's: drawn at it whatever the screen, in a box that scrolls sideways when narrower.</summary>
    public const int EmailWidth = 900, EmailHeight = 340;

    /// <summary>The email chart's colors (its $script:Palette): the users enabled line, the users active line, the area and its edge.</summary>
    public const string EmailNavy = "#1F3B5A", EmailOrange = "#E8743B", EmailAreaFill = "#BCCFE0", EmailAreaEdge = "#8FAAC4";

    /// <summary>The area's opacity in the email: its fill drawn at alpha 190 of 255.</summary>
    public const double EmailAreaOpacity = 190 / 255.0;

    static HtmlString EmailComboAt(IReadOnlyList<string> x, Series enabled, Series active, Series actions, string aria,
                                   string leftTitle, string rightTitle, string xTitle)
    {
        if (x.Count == 0) return new(Empty("No data for these weeks."));
        var (top, step, top2, step2) = Data.WeeklyEmail.Scale(enabled.Values, active.Values, actions.Values);
        static string Count(double v) => v.ToString("#,##0", Ci);
        /* At the email's own size, as its image is: 900 wide, in a box that scrolls sideways on a narrow screen rather
           than shrinking the chart's text (site.css). Room on each side for the axis's longest label and its title. */
        const int W = EmailWidth, H = EmailHeight, T = 26, B = 52;
        var R = (int)Math.Max(72, Math.Ceiling(TextW(Count(top2))) + 40);
        var left = (int)Math.Max(66, Math.Ceiling(TextW(Count(top))) + 32);
        double X(int i) => x.Count == 1 ? (left + W - R) / 2.0 : left + (i + 0.5) * (W - R - left) / x.Count;
        double Y(double v) => T + (H - T - B) * (1 - v / top);
        double Y2(double v) => T + (H - T - B) * (1 - v / top2);
        /* Every label's box, so a point's value is put where it is clear of the rest (as the email's smart labels do). */
        var taken = new List<(double L, double T, double R, double B)>();
        static double Width(string s, double size, bool bold) => s.Sum(c => c is ',' or '.' ? 0.3 : 0.62) * size * (bold ? 1.06 : 1.0);
        (double L, double T, double R, double B) Box(double x0, double baseline, string s, double size, bool bold, string anchor)
        {
            var w = Width(s, size, bold);
            var l = anchor == "end" ? x0 - w : anchor == "start" ? x0 : x0 - w / 2;
            return (l - 1, baseline - size * 0.82, l + w + 1, baseline + size * 0.26);
        }
        var sb = new StringBuilder($"<svg class=\"chart email-chart\" viewBox=\"0 0 {W} {H}\" width=\"{W}\" height=\"{H}\" role=\"img\" aria-label=\"{E(aria)}\">");
        sb.Append($"<rect x=\"0\" y=\"0\" width=\"{W}\" height=\"{H}\" fill=\"#ffffff\"/>");
        for (var k = 0; k <= 5; k++)
        {
            var v = step * k;
            sb.Append($"<line class=\"grid\" x1=\"{left}\" x2=\"{W - R}\" y1=\"{N(Y(v))}\" y2=\"{N(Y(v))}\"/>");
            sb.Append($"<text class=\"tick yl\" x=\"{left - 8}\" y=\"{N(Y(v) + 4)}\" text-anchor=\"end\">{E(Count(v))}</text>");
            taken.Add(Box(left - 8, Y(v) + 4, Count(v), 11, false, "end"));
            var v2 = step2 * k;
            sb.Append($"<text class=\"tick yr\" x=\"{W - R + 8}\" y=\"{N(Y2(v2) + 4)}\" text-anchor=\"start\">{E(Count(v2))}</text>");
            taken.Add(Box(W - R + 8, Y2(v2) + 4, Count(v2), 11, false, "start"));
        }
        sb.Append($"<line class=\"axis\" x1=\"{left}\" x2=\"{W - R}\" y1=\"{N(Y(0))}\" y2=\"{N(Y(0))}\"/>");
        var mid = (T + H - B) / 2.0;
        sb.Append($"<text class=\"tick title yt\" transform=\"translate(14 {N(mid)}) rotate(-90)\" text-anchor=\"middle\">{E(leftTitle)}</text>");
        sb.Append($"<text class=\"tick title y2t\" transform=\"translate({W - 14} {N(mid)}) rotate(90)\" text-anchor=\"middle\">{E(rightTitle)}</text>");
        sb.Append($"<text class=\"tick title xt\" x=\"{N((left + W - R) / 2.0)}\" y=\"{H - 8}\" text-anchor=\"middle\">{E(xTitle)}</text>");
        /* Every week labeled, as the email's axis (an interval of one), below the axis's lowest tick. */
        for (var i = 0; i < x.Count; i++)
        {
            sb.Append($"<text class=\"tick xl\" x=\"{N(X(i))}\" y=\"{H - B + 22}\" text-anchor=\"middle\">{E(x[i])}</text>");
            taken.Add(Box(X(i), H - B + 22, x[i], 11, false, "middle"));
        }

        /* The area first, under the lines: each run of weeks with a value, closed down to zero. */
        var runs = new List<List<(int I, double V)>>();
        for (var i = 0; i < x.Count; i++)
        {
            if (actions.Values.ElementAtOrDefault(i) is not { } v) continue;
            if (runs.Count == 0 || runs[^1][^1].I != i - 1) runs.Add([]);
            runs[^1].Add((i, v));
        }
        foreach (var run in runs)
        {
            var edge = string.Join(" ", run.Select((p, j) => $"{(j == 0 ? "M" : "L")}{N(X(p.I))},{N(Y2(p.V))}"));
            sb.Append($"<path class=\"area\" data-s=\"0\" d=\"{edge} L{N(X(run[^1].I))},{N(Y2(0))} L{N(X(run[0].I))},{N(Y2(0))} Z\" fill=\"{EmailAreaFill}\" fill-opacity=\"{N3(EmailAreaOpacity)}\" stroke=\"none\"/>");
            sb.Append($"<path class=\"line\" data-s=\"0\" d=\"{edge}\" style=\"stroke:{EmailAreaEdge};stroke-width:2\"/>");
        }
        foreach (var (s, color, index) in new[] { (enabled, EmailNavy, 1), (active, EmailOrange, 2) })
        {
            var pts = s.Values.Select((v, i) => (v, i)).Where(p => p.v.HasValue).ToList();
            if (pts.Count == 0) continue;
            /* A week without a value breaks the line rather than joining across it. */
            var d = new StringBuilder();
            for (var j = 0; j < pts.Count; j++)
                d.Append(j == 0 || pts[j].i != pts[j - 1].i + 1 ? " M" : " L").Append($"{N(X(pts[j].i))},{N(Y(pts[j].v!.Value))}");
            sb.Append($"<path class=\"line\" data-s=\"{index}\" d=\"{d.ToString().Trim()}\" style=\"stroke:{color};stroke-width:3\"/>");
            foreach (var (v, i) in pts)
                sb.Append($"<circle class=\"pt\" cx=\"{N(X(i))}\" cy=\"{N(Y(v!.Value))}\" r=\"3.5\" fill=\"#ffffff\" stroke=\"{color}\" stroke-width=\"2\"/>");
        }
        /* Each point's value: the area's above its edge, users enabled above its line, users active under its own; the
           last week's bold and larger. Where that place is taken (an axis label, a week, another value) it moves up or
           down to the nearest clear place, and a value with none is left out, as the email's chart does (its smart
           labels, which hide a value they cannot place). The last week's go first, then the lines', then the area's. */
        var wanted = new List<(int S, int I, double V, string Color, double Y, double Dy, bool Bold)>();
        foreach (var (s, index, color, y, dy, bold) in new[] { (enabled, 1, EmailNavy, (Func<double, double>)Y, -9.0, true), (active, 2, EmailOrange, Y, 17.0, true), (actions, 0, "#46586A", Y2, -7.0, false) })
            for (var i = 0; i < x.Count; i++)
                if (s.Values.ElementAtOrDefault(i) is { } v) wanted.Add((index, i, v, color, y(v), dy, bold));
        var labels = new SortedDictionary<(int S, int I), string>();
        foreach (var p in wanted.OrderByDescending(p => p.I == x.Count - 1).ThenBy(p => p.S == 0))
        {
            var last = p.I == x.Count - 1;
            var size = last ? 12.0 : 10.5;
            var bold = p.Bold || last;
            var text = Count(p.V);
            var away = p.Dy < 0 ? -1 : 1;
            foreach (var shift in new[] { 0.0, 12, -12, 24, -24, 36, -36 })
            {
                var baseline = p.Y + p.Dy + away * shift;
                var box = Box(X(p.I), baseline, text, size, bold, "middle");
                if (box.T < 2 || box.B > H - B + 6 || box.L < left - 4 || box.R > W - R + 4) continue;
                if (taken.Any(t => Math.Min(t.R, box.R) - Math.Max(t.L, box.L) > 0 && Math.Min(t.B, box.B) - Math.Max(t.T, box.T) > 0)) continue;
                taken.Add(box);
                labels[(p.S, p.I)] = $"<text class=\"plabel{(last ? " last" : "")}\" data-s=\"{p.S}\" x=\"{N(X(p.I))}\" y=\"{N(baseline)}\" text-anchor=\"middle\" fill=\"{p.Color}\"" +
                                     $"{(bold ? " font-weight=\"700\"" : "")} font-size=\"{(last ? "12" : "10.5")}\">{E(text)}</text>";
                break;
            }
        }
        foreach (var l in labels.Values) sb.Append(l);
        var all = new[] { actions, enabled, active };
        for (var i = 0; i < x.Count; i++)
        {
            var tip = x[i] + ": " + string.Join("; ", all.Select(s => $"{s.Name} {(s.Values.ElementAtOrDefault(i) is { } v ? Count(v) : "\u2013")}"));
            var w = (W - R - left) / (double)x.Count;
            sb.Append($"<rect class=\"hit\" x=\"{N(X(i) - w / 2)}\" y=\"{T}\" width=\"{N(w)}\" height=\"{H - T - B}\" data-tip=\"{E(tip)}\" data-x=\"{N(X(i))}\"/>");
        }
        sb.Append($"<line class=\"cross\" x1=\"0\" x2=\"0\" y1=\"{T}\" y2=\"{H - B}\"/></svg>");
        /* The legend under the chart, in the email's order, its swatches in the email's colors. */
        var legend = "<div class=\"legend email-legend\">" +
            $"<span><i class=\"sw\" style=\"background:{EmailAreaFill};border:1px solid {EmailAreaEdge}\"></i>{E(actions.Name)}</span>" +
            $"<span><i class=\"sw\" style=\"background:{EmailNavy}\"></i>{E(enabled.Name)}</span>" +
            $"<span><i class=\"sw\" style=\"background:{EmailOrange}\"></i>{E(active.Name)}</span></div>";
        return new("<div class=\"email-chart-wrap\">" + sb + legend + "</div>");
    }

    static string N3(double d) => d.ToString("0.###", Ci);

    /// <summary>
    /// History and its projection on one axis: each history series solid, its
    /// forecast dashed from the last actual point with a shaded 95% band, and a
    /// line where history ends. <paramref name="x"/> covers history then forecast.
    /// </summary>
    public static HtmlString Projection(IReadOnlyList<string> x, int historyCount,
        IReadOnlyList<(Series History, IReadOnlyList<double> Forecast, IReadOnlyList<double> Low, IReadOnlyList<double> High)> lines,
        Fmt f, string aria) => Svg(() => ProjectionAt(x, historyCount, lines, f, aria));

    static HtmlString ProjectionAt(IReadOnlyList<string> x, int historyCount,
        IReadOnlyList<(Series History, IReadOnlyList<double> Forecast, IReadOnlyList<double> Low, IReadOnlyList<double> High)> lines,
        Fmt f, string aria)
    {
        if (x.Count == 0 || lines.Count == 0 || lines.All(l => l.History.Values.All(v => v is null))) return new(Empty("Not enough history to forecast yet."));
        var top0 = lines.SelectMany(l => l.History.Values.Where(v => v.HasValue).Select(v => v!.Value).Concat(l.High)).DefaultIfEmpty(0).Max();
        var (top, step) = Nice(top0, f);
        /* Narrow, the end carries its value alone; also when the name and value would not fit the widest margin allowed (at 390px "Free Copilot Chat only 229" ran 4px past the edge). The chart's title names a single line. */
        var fullLabel = lines.Select(l => TextW(l.History.Name + " " + Format(l.Forecast.Count > 0 ? l.Forecast[^1] : l.History.Values.LastOrDefault(v => v.HasValue), f))).DefaultIfEmpty(0).Max();
        var compact = (W <= 380 && lines.Count >= 2) || fullLabel + 16 > Math.Max(110, W * 0.42);
        var endLabel = lines.Select(l => TextW((compact ? "" : l.History.Name + " ") + Format(l.Forecast.Count > 0 ? l.Forecast[^1] : l.History.Values.LastOrDefault(v => v.HasValue), f))).DefaultIfEmpty(0).Max();
        var r = (int)Math.Clamp(endLabel + 16, compact ? 48 : 110, Math.Max(110, W * 0.42));
        var l = LeftFor(top, f);
        using var layout = new Layout(r, BottomFor(x, W - r - l), l: l);
        double X(int i) => x.Count == 1 ? (L + W - R) / 2.0 : L + i * (W - R - L) / (double)(x.Count - 1);
        double Y(double v) => T + (H - T - B) * (1 - Math.Min(v, top) / top);
        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {W} {H}\"{MaxWidth} role=\"img\" aria-label=\"{E(aria)}\">");
        Grid(sb, top, step, f, Y);
        XLabels(sb, x, X);
        var now = X(historyCount - 1);
        sb.Append($"<line class=\"grid now\" x1=\"{N(now)}\" x2=\"{N(now)}\" y1=\"{T}\" y2=\"{H - B}\"/>");
        sb.Append($"<text class=\"tick\" x=\"{N(now + 4)}\" y=\"{T + 10}\">forecast</text>");
        var labelYs = new List<double>();
        foreach (var (s, fc, lo, hi) in lines)
        {
            var pts = s.Values.Select((v, i) => (v, i)).Where(p => p.v.HasValue).ToList();
            if (pts.Count == 0) continue;
            var last = pts[^1];
            /* the band: along the interval's top, and back along its bottom */
            var band = new StringBuilder($"M{N(X(last.i))},{N(Y(last.v!.Value))}");
            for (var h = 0; h < hi.Count; h++) band.Append($" L{N(X(historyCount + h))},{N(Y(hi[h]))}");
            for (var h = lo.Count - 1; h >= 0; h--) band.Append($" L{N(X(historyCount + h))},{N(Y(lo[h]))}");
            sb.Append($"<path class=\"band\" d=\"{band} Z\" style=\"fill:var(--s{s.Slot})\"/>");
            var d = string.Join(" ", pts.Select((p, j) => $"{(j == 0 ? "M" : "L")}{N(X(p.i))},{N(Y(p.v!.Value))}"));
            sb.Append($"<path class=\"line\" d=\"{d}\" style=\"stroke:var(--s{s.Slot})\"/>");
            var fd = $"M{N(X(last.i))},{N(Y(last.v!.Value))} " + string.Join(" ", fc.Select((v, h) => $"L{N(X(historyCount + h))},{N(Y(v))}"));
            sb.Append($"<path class=\"line dashed\" d=\"{fd}\" style=\"stroke:var(--s{s.Slot})\"/>");
            var endV = fc.Count > 0 ? fc[^1] : last.v!.Value;
            var endX = fc.Count > 0 ? X(historyCount + fc.Count - 1) : X(last.i);
            sb.Append($"<circle class=\"end\" cx=\"{N(endX)}\" cy=\"{N(Y(endV))}\" r=\"4\" style=\"fill:var(--s{s.Slot})\"/>");
            var ly = Place(labelYs, Y(endV) + 4);
            var endVal = Format(endV, f);
            sb.Append($"<text class=\"dlabel\" x=\"{N(endX + 9)}\" y=\"{N(ly)}\">{E(compact ? endVal : s.Name + " " + endVal)}</text>");
        }
        for (var i = 0; i < x.Count; i++)
        {
            var parts = lines.Select(l => i < historyCount
                ? $"{l.History.Name} {Format(l.History.Values.ElementAtOrDefault(i), f)}"
                : $"{l.History.Name} {Format(l.Forecast.ElementAtOrDefault(i - historyCount), f)} (95%: {Format(l.Low.ElementAtOrDefault(i - historyCount), f)} to {Format(l.High.ElementAtOrDefault(i - historyCount), f)})");
            var tip = x[i] + (i < historyCount ? ": " : " (forecast): ") + string.Join("; ", parts);
            var w = x.Count == 1 ? 60 : (W - R - L) / (double)(x.Count - 1);
            sb.Append($"<rect class=\"hit\" x=\"{N(X(i) - w / 2)}\" y=\"{T}\" width=\"{N(w)}\" height=\"{H - T - B}\" data-tip=\"{E(tip)}\" data-x=\"{N(X(i))}\"/>");
        }
        sb.Append($"<line class=\"cross\" x1=\"0\" x2=\"0\" y1=\"{T}\" y2=\"{H - B}\"/></svg>");
        return new((lines.Count >= 2 ? Legend(lines.Select(l => l.History)).Value : "") + sb);
    }

    /// <summary>Columns per week, stacked (parts of a whole) or grouped (side by side).</summary>
    public static HtmlString Columns(IReadOnlyList<string> x, IReadOnlyList<Series> series, Fmt f, string aria, bool stacked = true)
    {
        var (wx, ws) = Whole(x, series);
        return Svg(() => ColumnsAt(wx, ws, f, aria, stacked));
    }

    static HtmlString ColumnsAt(IReadOnlyList<string> x, IReadOnlyList<Series> series, Fmt f, string aria, bool stacked)
    {
        if (x.Count == 0 || series.All(s => s.Values.All(v => v is null or 0))) return new(Empty("Nothing in this period."));
        var totals = Enumerable.Range(0, x.Count).Select(i => stacked
            ? series.Sum(s => s.Values.ElementAtOrDefault(i) ?? 0)
            : series.Max(s => s.Values.ElementAtOrDefault(i) ?? 0)).ToList();
        var (top, step) = Nice(totals.DefaultIfEmpty(0).Max(), f);
        var l = LeftFor(top, f);
        using var layout = new Layout(110, BottomFor(x, (W - 110 + 40 - l) / (double)x.Count * Math.Max(1, x.Count - 1)), TopFor(x), l);
        var band = (W - R + 40 - L) / (double)x.Count;
        var bw = Math.Max(3, band * 0.72);
        double X0(int i) => L + i * band + (band - bw) / 2;
        double Y(double v) => T + (H - T - B) * (1 - v / top);
        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {W} {H}\"{MaxWidth} role=\"img\" aria-label=\"{E(aria)}\">");
        Grid(sb, top, step, f, Y);
        XLabels(sb, x, i => X0(i) + bw / 2);
        for (var i = 0; i < x.Count; i++)
        {
            double acc = 0;
            var sub = stacked ? bw : Math.Max(2, (bw - 2 * (series.Count - 1)) / series.Count);
            for (var k = 0; k < series.Count; k++)
            {
                var v = series[k].Values.ElementAtOrDefault(i) ?? 0;
                if (v <= 0) continue;
                var x0 = stacked ? X0(i) : X0(i) + k * (sub + 2);
                var y0 = stacked ? Y(acc + v) : Y(v);
                var y1 = stacked ? Y(acc) : Y(0);
                var isTop = !stacked || series.Skip(k + 1).All(s => (s.Values.ElementAtOrDefault(i) ?? 0) <= 0);
                var h = Math.Max(0, y1 - y0 - (stacked && acc > 0 ? 2 : 0));
                sb.Append(Rect(x0, y0, sub, h, isTop, $"var(--s{series[k].Slot})",
                    $"{x[i]}: {series[k].Name} {Format(v, f)}"));
                acc += v;
            }
        }
        var events = Markers(sb, x, i => X0(i) + bw / 2);
        sb.Append("</svg>");
        return new((series.Count >= 2 ? Legend(series).Value : "") + sb + events + Held(x));
    }

    /// <summary>A rectangle with its data end (the top) rounded 4px, anchored square at the baseline.</summary>
    static string Rect(double x, double y, double w, double h, bool roundTop, string fill, string tip)
    {
        if (h <= 0) return "";
        var r = roundTop ? Math.Min(4, Math.Min(w / 2, h)) : 0;
        var d = r > 0
            ? $"M{N(x)},{N(y + h)} V{N(y + r)} Q{N(x)},{N(y)} {N(x + r)},{N(y)} H{N(x + w - r)} Q{N(x + w)},{N(y)} {N(x + w)},{N(y + r)} V{N(y + h)} Z"
            : $"M{N(x)},{N(y + h)} V{N(y)} H{N(x + w)} V{N(y + h)} Z";
        return $"<path class=\"mark\" d=\"{d}\" style=\"fill:{fill}\" data-tip=\"{E(tip)}\"/>";
    }

    /// <summary>Horizontal bars with labels and values, for rankings and comparisons.</summary>
    public static HtmlString Bars(IReadOnlyList<Bar> bars, Fmt f, string aria, double? max = null) =>
        Svg(() => BarsAt(bars, f, aria, max));

    static HtmlString BarsAt(IReadOnlyList<Bar> bars, Fmt f, string aria, double? max)
    {
        if (bars.Count == 0) return new(Empty("Nothing to compare."));
        var top = max ?? bars.Max(b => b.Value ?? 0);
        var low = Math.Min(0, bars.Min(b => b.Value ?? 0));   // a change can be negative: bars grow left from zero
        if (top <= 0 && low >= 0) top = 1;
        top = Math.Max(0, top);
        /* The value column fits the widest value and what is shown beside it. */
        var valueW = (int)Math.Clamp(bars.Max(b => TextW(Format(b.Value, f) + (b.Shown is null ? "" : "  " + b.Shown))) + 12, 70, 200);
        var BW = W;
        /* The label column fits the longest name up to 300; longer names wrap onto a second line. */
        var labelW = (int)Math.Clamp(bars.Max(b => b.Label.Length * 6.9) + 18, Math.Min(190, BW * 0.3), BW * 0.42);
        var perLine = Math.Max(10, (int)((labelW - 18) / 6.9));
        var wrapped = bars.Select(b => WrapLines(b.Label, perLine)).ToList();
        /* Up to three lines of name; drawn narrow (a phone), where a line holds little, up to five. */
        var maxLines = BW <= 380 ? 5 : 3;
        var lineCount = Math.Min(maxLines, wrapped.Max(w => w.Count));
        var rowH = lineCount switch { 1 => 26, 2 => 36, 3 => 48, _ => 48 + (lineCount - 3) * 12 };
        var span = BW - labelW - valueW - (low < 0 ? valueW : 0);
        var zero = labelW + (low < 0 ? valueW : 0) + span * (-low) / (top - low);
        /* A name sits around the middle of its bar, so one of three lines or more starts above the bar: the first row
           is given that room, or its name left the top of the chart. */
        var pad = Math.Max(4, (lineCount - 1) * 6 - 2);
        var h = bars.Count * rowH + pad + 2;
        var sb = new StringBuilder($"<svg class=\"chart bars\" viewBox=\"0 0 {BW} {h}\"{MaxWidth} role=\"img\" aria-label=\"{E(aria)}\">");
        if (low < 0) sb.Append($"<line class=\"grid\" x1=\"{N(zero)}\" x2=\"{N(zero)}\" y1=\"0\" y2=\"{h}\"/>");
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var y = i * rowH + pad;
            var v = b.Value ?? 0;
            var w = span * Math.Abs(v) / (top - low);
            var lines = wrapped[i].Take(maxLines).ToList();
            if (wrapped[i].Count > maxLines) lines[maxLines - 1] = string.Concat(wrapped[i].Skip(maxLines - 1));   // never cut: the rest joins the last line
            var ly = y + 15 - (lines.Count - 1) * 6;
            var text = Tspans(lines, labelW - 10, 12);
            sb.Append(b.Href is null
                ? $"<text class=\"blabel\" x=\"{labelW - 10}\" y=\"{ly}\" text-anchor=\"end\">{text}</text>"
                : $"<a href=\"{E(b.Href)}\"><text class=\"blabel link\" x=\"{labelW - 10}\" y=\"{ly}\" text-anchor=\"end\">{text}</text></a>");
            var tip = E(b.Label + ": " + Format(b.Value, f) + (b.Note is null ? "" : " — " + b.Note));
            if (w > 0.5)
            {
                var r = Math.Min(4, w / 2);
                var bh = 16;
                /* The data end (away from zero) is rounded; the zero end is square. */
                var d = v >= 0
                    ? $"M{N(zero)},{y} H{N(zero + w - r)} Q{N(zero + w)},{y} {N(zero + w)},{N(y + r)} V{N(y + bh - r)} Q{N(zero + w)},{N(y + bh)} {N(zero + w - r)},{N(y + bh)} H{N(zero)} Z"
                    : $"M{N(zero)},{y} H{N(zero - w + r)} Q{N(zero - w)},{y} {N(zero - w)},{N(y + r)} V{N(y + bh - r)} Q{N(zero - w)},{N(y + bh)} {N(zero - w + r)},{N(y + bh)} H{N(zero)} Z";
                sb.Append($"<path class=\"mark\" d=\"{d}\" style=\"fill:var(--s{b.Slot})\" data-tip=\"{tip}\"/>");
            }
            var shown = b.Shown is null ? "" : $"<tspan class=\"bshown\">  {E(b.Shown)}</tspan>";
            sb.Append(v >= 0
                ? $"<text class=\"bvalue\" x=\"{N(zero + w + 6)}\" y=\"{y + 15}\">{E(Format(b.Value, f))}{shown}</text>"
                : $"<text class=\"bvalue\" x=\"{N(zero - w - 6)}\" y=\"{y + 15}\" text-anchor=\"end\">{E(Format(b.Value, f))}{shown}</text>");
        }
        sb.Append("</svg>");
        return new(sb.ToString());
    }

    /// <summary>A grid of cells shaded on the blue sequential ramp (q0 lightest to q8 darkest).</summary>
    /// <param name="unit">What a cell's figure counts, said after it in the cell's hover text: "20 interactions", "45% active".</param>
    /// <param name="unitOne">The same for a count of one: "1 interaction".</param>
    /// <param name="column">A column's label in full for the hover text, where the axis has room only for a short one: "14" is "14:00 to 14:59".</param>
    public static HtmlString Heatmap(IReadOnlyList<string> rows, IReadOnlyList<string> cols, double?[,] values, Fmt f, string aria, double? max = null,
        string? unit = null, string? unitOne = null, Func<string, string>? column = null)
    {
        var (wc, wv) = Whole(cols, values);
        return Svg(() => HeatmapAt(rows, wc, wv, f, aria, max, unit, unitOne, column));
    }

    /// <summary>A cell's hover text: its row, its column, its figure and what the figure counts.</summary>
    public static string CellTip(string row, string col, double? v, Fmt f, string? unit = null, string? unitOne = null) =>
        $"{row}, {col}: {Format(v, f)}" + (v is null || unit is null ? "" : " " + (f == Fmt.Count && v == 1 ? unitOne ?? unit : unit));

    static HtmlString HeatmapAt(IReadOnlyList<string> rows, IReadOnlyList<string> cols, double?[,] values, Fmt f, string aria, double? max,
        string? unit, string? unitOne, Func<string, string>? column)
    {
        if (rows.Count == 0 || cols.Count == 0) return new(Empty("No data for this period."));
        var top = max ?? values.Cast<double?>().Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max();
        var HW = W;
        /* Row names are drawn as bar names are (6.9 a character, not a tick's 6.3), and a phone gives them up to 45% of
           the width: at 390px, "Employee Experience" started 4px left of the chart. A name longer than its column wraps,
           and every row is given room for the most lines a name takes, so no name is cut with "…". */
        var labelW = (int)Math.Clamp(rows.Max(r => r.Length * 6.9) + 14, 110, Math.Max(110, HW * (HW <= 420 ? 0.45 : 0.36)));
        var perLine = Math.Max(6, (int)((labelW - 14) / 6.9));
        var wrapped = rows.Select(r => r.Length * 6.9 + 14 <= labelW ? [r] : WrapLines(r, perLine)).ToList();
        const int lineH = 13;
        var rowH = 24 + (wrapped.Max(w => w.Count) - 1) * lineH;
        var cw = (HW - labelW - 8) / (double)cols.Count;
        var h = rows.Count * rowH + 24;
        var sb = new StringBuilder($"<svg class=\"chart heat\" viewBox=\"0 0 {HW} {h}\"{MaxWidth} role=\"img\" aria-label=\"{E(aria)}\">");
        /* A label over every so many columns: twelve across at most, and fewer where the columns are narrower than a label.
           One over the last columns is moved in until it is whole inside the chart, and left out where that would crowd the
           one before it (over the last of 25 weeks, "w/e 2 Oct" ran 5px past the right edge). */
        var every = Math.Max(Math.Max(1, (int)Math.Ceiling(cols.Count / 12.0)), (int)Math.Ceiling((cols.Max(c => TextW(c)) + 6) / Math.Max(1, cw)));
        var drawnTo = double.MinValue;
        for (var c = 0; c < cols.Count; c++)
        {
            if (c % every != 0) continue;
            var half = TextW(cols[c]) / 2;
            var x = Math.Min(labelW + c * cw + cw / 2, HW - half);
            if (x - half < drawnTo + 4) continue;
            drawnTo = x + half;
            sb.Append($"<text class=\"tick\" x=\"{N(x)}\" y=\"14\" text-anchor=\"middle\">{E(cols[c])}</text>");
        }
        for (var r = 0; r < rows.Count; r++)
        {
            var y = 20 + r * rowH;
            var lines = wrapped[r];
            var label = lines.Count == 1 ? E(lines[0]) : Tspans(lines, labelW - 8, lineH);
            sb.Append($"<text class=\"blabel\" x=\"{labelW - 8}\" y=\"{N(y + rowH / 2.0 + 3 - (lines.Count - 1) * lineH / 2.0)}\" text-anchor=\"end\">{label}</text>");
            for (var c = 0; c < cols.Count; c++)
            {
                var v = values[r, c];
                var q = v is null || top <= 0 ? -1 : Math.Min(8, (int)Math.Floor(v.Value / top * 8.999));
                var cls = q < 0 ? "cell none" : $"cell";
                var fill = q < 0 ? "" : $" style=\"fill:var(--q{q})\"";
                sb.Append($"<rect class=\"{cls}\" x=\"{N(labelW + c * cw + 1)}\" y=\"{y}\" width=\"{N(cw - 2)}\" height=\"{rowH - 2}\" rx=\"2\"{fill} data-tip=\"{E(CellTip(rows[r], column?.Invoke(cols[c]) ?? cols[c], v, f, unit, unitOne))}\"/>");
            }
        }
        sb.Append("</svg>");
        var scale = "<div class=\"scale\"><span>" + E(Format(0, f)) + "</span>" +
                    string.Concat(Enumerable.Range(0, 9).Select(i => $"<i style=\"background:var(--q{i})\"></i>")) +
                    "<span>" + E(Format(top, f)) + "</span></div>";
        return new(sb + scale + Held(cols));
    }

    /// <summary>A small line for a table cell, over the page's trend points <paramref name="x"/>: drawn without the partial ones, as the trend charts are.</summary>
    public static HtmlString Sparkline(IReadOnlyList<string> x, IReadOnlyList<double?> values, string tip)
    {
        if (Drawn(x) is { } keep) values = keep.Select(i => values.ElementAtOrDefault(i)).ToList();
        var pts = values.Select((v, i) => (v, i)).Where(p => p.v.HasValue).ToList();
        if (pts.Count < 2) return new("");
        var max = pts.Max(p => p.v!.Value); if (max <= 0) max = 1;
        const int SW = 96, SH = 22;
        double X(int i) => 2 + i * (SW - 4) / (double)Math.Max(1, values.Count - 1);
        double Y(double v) => SH - 3 - (SH - 6) * v / max;
        var d = string.Join(" ", pts.Select((p, j) => $"{(j == 0 ? "M" : "L")}{N(X(p.i))},{N(Y(p.v!.Value))}"));
        return new($"<svg class=\"spark\" viewBox=\"0 0 {SW} {SH}\" data-tip=\"{E(tip)}\"><path d=\"{d}\"/></svg>");
    }

    /// <summary>
    /// Where a line-end label goes: as near its line as it can without touching another label,
    /// trying below then above, and never outside the chart.
    /// </summary>
    static double Place(List<double> used, double want)
    {
        const double gap = 14;
        double lo = T + 10;
        double hi = H - B - 2;   // above the axis labels
        want = Math.Clamp(want, lo, hi);
        for (var step = 0; step < 30; step++)
            foreach (var y in new[] { want + step * gap, want - step * gap })
                if (y >= lo && y <= hi && !used.Any(o => Math.Abs(o - y) < gap)) { used.Add(y); return y; }
        used.Add(want);
        return want;
    }
}
