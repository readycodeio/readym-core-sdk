using System.Globalization;
using System.Text;

namespace ReadyM.SDK.Services;

/// <summary>Writes a <see cref="ResourceReport"/> as the table the resource monitor logs.</summary>
internal static class ResourceTable
{
    /// <summary>How many systems a table lists, the most expensive ones.</summary>
    private const int ListedSystems = 10;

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

        var rows = new List<Row> { new("mod services", Calls, Average, Max, Share, Bytes) };

        foreach (var mod in report.Mods)
        {
            rows.Add(new Row(
                mod.Name,
                average: FormatAverage(mod.Milliseconds),
                share: FormatShare(mod.Milliseconds),
                bytes: FormatCount(mod.Bytes)));

            foreach (var service in mod.Services)
            {
                rows.Add(new Row(
                    "  " + service.Name,
                    FormatCount(service.Calls),
                    FormatAverage(service.Milliseconds),
                    service.MaxMilliseconds is { } max ? FormatMilliseconds(max) : "",
                    FormatShare(service.Milliseconds),
                    FormatCount(service.Bytes)));
            }
        }

        rows.Add(new Row(
            "all mod services",
            average: FormatAverage(modMilliseconds),
            share: FormatShare(modMilliseconds),
            bytes: FormatCount(report.Mods.Sum(mod => mod.Bytes))));

        rows.Add(new Row($"systems, top {listed.Count} of {report.Systems.Count}", Calls, Average, bytes: Bytes));

        foreach (var system in listed)
        {
            rows.Add(new Row(
                system.Name,
                FormatCount(system.Calls),
                FormatAverage(system.Milliseconds),
                bytes: FormatCount(system.Bytes)));
        }

        rows.Add(new Row(
            "whole update, mod services included",
            average: FormatAverage(report.WholeUpdate.Milliseconds),
            bytes: FormatCount(report.WholeUpdate.Bytes)));

        var nameWidth = rows.Max(row => row.Name.Length) + 2;
        var table = new StringBuilder();

        table.AppendFormat(
            Invariant,
            "Resource monitor: {0:F2} s, {1} frames, average frame delta {2:F2} ms",
            report.Seconds,
            report.Frames,
            1000d * report.DeltaSeconds / report.Frames);

        foreach (var row in rows)
        {
            table.Append('\n');
            row.AppendTo(table, nameWidth);
        }

        return table.ToString();

        string FormatAverage(double milliseconds) => FormatMilliseconds(milliseconds / report.Frames);

        string FormatShare(double milliseconds)
            => (modMilliseconds == 0 ? 0d : 100d * milliseconds / modMilliseconds).ToString("F1", Invariant) + "%";
    }

    private static string FormatMilliseconds(double milliseconds) => milliseconds.ToString("F4", Invariant);

    private static string FormatCount(long value) => value.ToString("N0", Invariant);

    /// <summary>One line of the table. A cell that is left out stays empty.</summary>
    private readonly struct Row(
        string name,
        string calls = "",
        string average = "",
        string max = "",
        string share = "",
        string bytes = "")
    {
        public string Name { get; } = name;

        public void AppendTo(StringBuilder table, int nameWidth)
            => table
                .Append(Name.PadRight(nameWidth))
                .Append(calls.PadLeft(7))
                .Append(average.PadLeft(14))
                .Append(max.PadLeft(10))
                .Append(share.PadLeft(8))
                .Append(bytes.PadLeft(13));
    }
}
