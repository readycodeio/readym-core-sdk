using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Client;

/// <summary>How a report of the resource monitor reads as a table, on reports written out by hand.</summary>
public class ResourceTableTests
{
    private static ResourceReport CreateReport(
        IReadOnlyList<ResourceReport.Mod> mods,
        IReadOnlyList<ResourceReport.Cost> systems,
        ResourceReport.Total wholeUpdate = default)
        => new(Seconds: 5, Frames: 100, DeltaSeconds: 2, mods, systems, wholeUpdate);

    [Fact]
    public void A_table_has_a_row_for_each_mod_each_service_and_each_system()
    {
        var report = CreateReport(
            [
                new ResourceReport.Mod(
                    "Trading",
                    [new ResourceReport.Cost("Haggling", 100, 30, 2048, 1.5), new ResourceReport.Cost("Stock", 50, 10, 0, 0.25)]),
                new ResourceReport.Mod("Weather", [new ResourceReport.Cost("Rain", 100, 10, 512, 0.125)]),
            ],
            [new ResourceReport.Cost("Mod systems", 100, 55, 2560), new ResourceReport.Cost("Sync", 100, 20, 0)],
            new ResourceReport.Total(80, 4096));

        var expected = """
            Resource monitor: 5.00 s, 100 frames, average frame delta 20.00 ms
            mod services                           calls  avg ms/frame  max ms   share  alloc bytes
            Trading                                             0.4000           80.0%        2,048
              Haggling                               100        0.3000  1.5000   60.0%        2,048
              Stock                                   50        0.1000  0.2500   20.0%            0
            Weather                                             0.1000           20.0%          512
              Rain                                   100        0.1000  0.1250   20.0%          512
            all mod services                                    0.5000          100.0%        2,560
            systems, top 2 of 2                    calls  avg ms/frame                  alloc bytes
            Mod systems                              100        0.5500                        2,560
            Sync                                     100        0.2000                            0
            whole update, mod services included                 0.8000                        4,096
            """;

        Assert.Equal(expected.ReplaceLineEndings("\n"), ResourceTable.Format(report));
    }

    [Fact]
    public void A_table_lists_the_first_ten_systems_of_a_report_and_says_how_many_there_are()
    {
        var systems = Enumerable.Range(1, 12)
            .Select(system => new ResourceReport.Cost("System" + system, 100, 13 - system, 0))
            .ToList();

        var lines = ResourceTable.Format(CreateReport([], systems)).Split('\n');
        var header = Array.FindIndex(lines, line => line.StartsWith("systems, top 10 of 12 "));

        Assert.NotEqual(-1, header);
        Assert.StartsWith("System1 ", lines[header + 1]);
        Assert.StartsWith("System10 ", lines[header + 10]);
        Assert.StartsWith("whole update, mod services included ", lines[header + 11]);
        Assert.Equal(header + 12, lines.Length);
    }

    [Fact]
    public void A_name_longer_than_the_others_widens_the_first_column_of_every_row()
    {
        var name = new string('n', 60);

        var lines = ResourceTable.Format(CreateReport([], [new ResourceReport.Cost(name, 1, 1, 0)])).Split('\n');

        Assert.Equal("mod services".PadRight(62) + "  calls", lines[1][..69]);
        Assert.StartsWith(name + "        1", lines[4]);
    }

    /// <summary>A hitch of ten seconds or a gigabyte allocated is wider than the heading over it.</summary>
    [Fact]
    public void A_number_wider_than_its_heading_widens_its_column_and_keeps_a_gap()
    {
        var report = CreateReport(
            [new ResourceReport.Mod("Trading", [new ResourceReport.Cost("Haggling", 100, 1_000_000, 1_000_000_000_000, 10_000)])],
            []);

        var service = Assert.Single(ResourceTable.Format(report).Split('\n'), line => line.StartsWith("  Haggling "));

        Assert.EndsWith("  10000.0000  100.0%  1,000,000,000,000", service);
    }

    /// <summary>Services that took no time at all have no share to take.</summary>
    [Fact]
    public void Shares_are_zero_where_the_mod_services_cost_nothing()
    {
        var report = CreateReport([new ResourceReport.Mod("Trading", [new ResourceReport.Cost("Haggling", 100, 0, 0, 0)])], []);

        var service = Assert.Single(ResourceTable.Format(report).Split('\n'), line => line.StartsWith("  Haggling "));

        Assert.Equal("Haggling 100 0.0000 0.0000 0.0% 0", string.Join(' ', service.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
    }
}
