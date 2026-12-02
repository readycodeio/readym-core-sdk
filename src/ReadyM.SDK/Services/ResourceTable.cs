using System.Globalization;
using System.Text;

namespace ReadyM.SDK.Services;

/// <summary>Writes a <see cref="ResourceReport"/> as the table the resource monitor logs.</summary>
internal static class ResourceTable
{
    private const int ListedSystems = 10;

    /// <summary>Between two columns, the name's and the numbers'.</summary>
    private const int Gap = 2;

    private const string Calls = "calls";
    private const string Average = "avg ms/frame";
    private const string Max = "max ms";
    private const string Share = "share";
    private const string Bytes = "alloc bytes";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Format(ResourceReport report)
    {
        var modMilliseconds = report.Mods.Sum(mod => mod.Milliseconds);
        var listed = report.Systems.Take(ListedSystems).ToList();

        // The name, the calls, the average, the max, the share and the bytes; a cell left out stays empty
        var rows = new List<string[]> { Row("mod services", Calls, Average, Max, Share, Bytes) };

        foreach (var mod in report.Mods)
        {
            rows.Add(Row(
                mod.Name,
                average: FormatAverage(mod.Milliseconds),
                share: FormatShare(mod.Milliseconds),
                bytes: FormatCount(mod.Bytes)));

            foreach (var service in mod.Services)
            {
                rows.Add(Row(
                    "  " + service.Name,
                    FormatCount(service.Calls),
                    FormatAverage(service.Milliseconds),
                    service.MaxMilliseconds is { } max ? FormatMilliseconds(max) : "",
                    FormatShare(service.Milliseconds),
                    FormatCount(service.Bytes)));
            }
        }

        rows.Add(Row(
            "all mod services",
            average: FormatAverage(modMilliseconds),
            share: FormatShare(modMilliseconds),
            bytes: FormatCount(report.Mods.Sum(mod => mod.Bytes))));

        rows.Add(Row($"systems, top {listed.Count} of {report.Systems.Count}", Calls, Average, bytes: Bytes));

        foreach (var system in listed)
        {
            rows.Add(Row(
                system.Name,
                FormatCount(system.Calls),
                FormatAverage(system.Milliseconds),
                bytes: FormatCount(system.Bytes)));
        }

        rows.Add(Row(
            "whole update, mod services included",
            average: FormatAverage(report.WholeUpdate.Milliseconds),
            bytes: FormatCount(report.WholeUpdate.Bytes)));

        var table = new StringBuilder();

        table.AppendFormat(
            Invariant,
            "Resource monitor: {0:F2} s, {1} frames, average frame delta {2:F2} ms",
            report.Seconds,
            report.Frames,
            1000d * report.DeltaSeconds / report.Frames);

        AppendRows(table, rows);
        return table.ToString();

        string FormatAverage(double milliseconds) => FormatMilliseconds(milliseconds / report.Frames);

        string FormatShare(double milliseconds)
            => (modMilliseconds == 0 ? 0d : 100d * milliseconds / modMilliseconds).ToString("F1", Invariant) + "%";
    }

    private static string[] Row(
        string name,
        string calls = "",
        string average = "",
        string max = "",
        string share = "",
        string bytes = "")
        => [name, calls, average, max, share, bytes];

    /// <summary>Each column as wide as its widest cell: the names to the left, the numbers to the right.</summary>
    private static void AppendRows(StringBuilder table, List<string[]> rows)
    {
        var widths = rows[0].Select((_, column) => rows.Max(row => row[column].Length) + Gap).ToArray();

        foreach (var row in rows)
        {
            table.Append('\n').Append(row[0].PadRight(widths[0]));

            for (var column = 1; column < row.Length; column++)
                table.Append(row[column].PadLeft(widths[column]));
        }
    }

    private static string FormatMilliseconds(double milliseconds) => milliseconds.ToString("F4", Invariant);

    private static string FormatCount(long value) => value.ToString("N0", Invariant);
}
