using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Services;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Services;

/// <summary>
/// What [Service] makes of a class, and what it refuses. The update and the two ends of the lifetime
/// are found by their name rather than by an attribute, so what counts as one is worth pinning from
/// both sides. The analyzer is what says so, since a generator's diagnostics never reach the editor.
/// </summary>
public class ServiceGeneratorTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk =
        [typeof(SDK.Attributes.ServiceAttribute).Assembly, typeof(SDK.Server.Seeding.ICellSeeder).Assembly];

    private static string Source(string service) =>
        $$"""
          using ReadyM.SDK.Attributes;
          using ReadyM.SDK.Services;

          namespace Mod;

          [Archetype(Networked = false)]
          public readonly partial struct Subject
          {
              public partial int Mark { get; set; }
          }

          [ArchetypeMixin(Replication.None)]
          public readonly partial struct Nothing;

          {{service}}
          """;

    private string Generated(string service)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Service.cs", Source(service))], [new ServiceGenerator()], output, Sdk);

        return string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));
    }

    private Diagnostic[] Reported(string service)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Service.cs", Source(service))], [new ServiceGenerator()], output, Sdk);

        return [.. SourceGeneratorTestHelper.Analyze(result.OutputCompilation, new ServiceAnalyzer())];
    }

    private void AssertReports(string id, string service)
    {
        var reported = Reported(service);

        Assert.Contains(reported, diagnostic => diagnostic.Id == id);
        Assert.All(reported.Where(d => d.Id == id), d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));

        // Nothing is written for a class the analyzer refuses, so the two never disagree.
        Assert.Empty(Generated(service));
    }

    [Fact]
    public void A_service_that_declares_no_update_is_registered_by_its_ServiceRegistration()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Ledger
            {
                private void Start() { }
            }
            """);

        Assert.Contains("internal static class ServiceRegistration", generated);
        Assert.Contains("global::ReadyM.SDK.Services.ServiceRegistrationHelper.Register<global::Mod.Ledger>(services);", generated);
        Assert.DoesNotContain("RegisterUpdating", generated);
        Assert.DoesNotContain("RegisterAs", generated);
    }

    [Fact]
    public void A_service_that_updates_is_registered_with_its_order()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Regeneration
            {
                [UpdateOrder(50)]
                private void Update() { }
            }
            """);

        Assert.Contains(
            "global::ReadyM.SDK.Services.ServiceRegistrationHelper.RegisterUpdating<global::Mod.Regeneration>(services, 50, null, null);",
            generated);
    }

    [Fact]
    public void A_seeder_is_registered_once_per_seeder_interface_it_implements()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Orchard : ReadyM.SDK.Server.Seeding.ICellSeeder, ReadyM.SDK.Server.Seeding.IAreaSeeder
            {
                public void Seed(ReadyM.SDK.Archetypes.Core.Area area) { }

                public void Seed(ReadyM.SDK.Archetypes.Core.Cell cell) { }
            }
            """);

        var area = generated.IndexOf(
            "ServiceRegistrationHelper.RegisterAs<global::Mod.Orchard, global::ReadyM.SDK.Server.Seeding.IAreaSeeder>(services);",
            StringComparison.Ordinal);
        var cell = generated.IndexOf(
            "ServiceRegistrationHelper.RegisterAs<global::Mod.Orchard, global::ReadyM.SDK.Server.Seeding.ICellSeeder>(services);",
            StringComparison.Ordinal);

        Assert.True(area >= 0 && cell > area, "Area's registration comes before Cell's:\n" + generated);
        Assert.Contains("ServiceRegistrationHelper.Register<global::Mod.Orchard>(services);", generated);
    }

    [Fact]
    public void A_service_updates_through_the_contract_a_game_holds()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Regeneration
            {
                private void Update() { }
            }
            """);

        Assert.Contains("partial class Regeneration : global::ReadyM.SDK.Services.IUpdatingService", generated);
        Assert.Contains("Update();", generated);
        Assert.Contains("ServiceRegistrationHelper.RegisterUpdating<global::Mod.Regeneration>(services)", generated);
    }

    /// <summary>
    /// An update takes nothing. The clock arrives as a property the service reads when it wants it,
    /// which is where a Unity author already looks for it.
    /// </summary>
    [Fact]
    public void A_service_reads_the_clock_off_itself()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Counting
            {
                private void Update() { }
            }
            """);

        Assert.Contains("private global::ReadyM.SDK.Services.UpdateTime Time { get; set; }", generated);
        Assert.Contains("Time = time;", generated);
    }

    /// <summary>Nothing is given a clock it never runs on.</summary>
    [Fact]
    public void A_service_that_does_not_update_has_no_clock()
        => Assert.DoesNotContain("Time", Generated("""
            [Service]
            public sealed partial class Settings
            {
                private void Start() { }
            }
            """));

    /// <summary>Nothing runs on it, but it is still one instance anything can ask for.</summary>
    [Fact]
    public void A_service_with_nothing_to_run_is_still_registered()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Settings
            {
                public int Difficulty { get; set; }
            }
            """);

        Assert.Contains("ServiceRegistrationHelper.Register<global::Mod.Settings>(services)", generated);
        Assert.DoesNotContain("IUpdatingService", generated);
        Assert.DoesNotContain("IHostedService", generated);
    }

    [Fact]
    public void A_service_that_is_not_partial_is_refused()
        => AssertReports("READYM022", """
            [Service]
            public sealed class Regeneration
            {
                private void Update() { }
            }
            """);

    /// <summary>
    /// The SDK builds one of it under its own name, so a second one down a derived type would never
    /// be reached.
    /// </summary>
    [Fact]
    public void A_service_that_is_not_sealed_is_refused()
        => AssertReports("READYM023", """
            [Service]
            public partial class Regeneration
            {
                private void Update() { }
            }
            """);

    /// <summary>
    /// A service asks for what it needs in its constructor and reads the clock off itself, so an
    /// update takes nothing at all.
    /// </summary>
    [Fact]
    public void An_update_asking_for_anything_is_refused()
        => AssertReports("READYM024", """
            [Service]
            public sealed partial class Regeneration
            {
                private void Update(float deltaTime) { }
            }
            """);

    [Fact]
    public void Nor_one_returning_something()
        => AssertReports("READYM024", """
            [Service]
            public sealed partial class Regeneration
            {
                private int Update() => 1;
            }
            """);

    [Fact]
    public void Nor_a_static_one()
        => AssertReports("READYM024", """
            [Service]
            public sealed partial class Regeneration
            {
                private static void Update() { }
            }
            """);

    /// <summary>
    /// Only the SDK calls it, and the generated half sits inside the class, so nothing is gained by
    /// letting anyone else in.
    /// </summary>
    [Fact]
    public void Nor_a_public_one()
        => AssertReports("READYM024", """
            [Service]
            public sealed partial class Regeneration
            {
                public void Update() { }
            }
            """);

    [Fact]
    public void A_service_with_both_ends_is_started_and_stopped()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Bookends
            {
                private void Start() { }

                private void Stop() { }
            }
            """);

        Assert.Contains(
            "partial class Bookends : global::ReadyM.SDK.Services.IService, "
            + "global::ReadyM.SDK.Services.IStartedService, global::ReadyM.SDK.Services.IStoppedService",
            generated);
        Assert.Contains("global::ReadyM.SDK.Services.IStartedService.Start()", generated);
        Assert.Contains("Start();", generated);
        Assert.Contains("void global::ReadyM.SDK.Services.IStoppedService.Stop()", generated);
        Assert.Contains("=> Stop();", generated);
        Assert.DoesNotContain("IDisposable", generated);
    }

    [Fact]
    public void A_service_with_only_a_stop_is_not_started()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class StopOnly
            {
                private void Stop() { }
            }
            """);

        Assert.Contains(
            "partial class StopOnly : global::ReadyM.SDK.Services.IService, "
            + "global::ReadyM.SDK.Services.IStoppedService",
            generated);
        Assert.DoesNotContain("IStartedService", generated);
    }

    /// <summary>The two ends are separate, and a service may declare either one alone.</summary>
    [Fact]
    public void A_service_with_only_a_start_is_not_stopped()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class StartOnly
            {
                private void Start() { }
            }
            """);

        Assert.Contains(
            "partial class StartOnly : global::ReadyM.SDK.Services.IService, "
            + "global::ReadyM.SDK.Services.IStartedService",
            generated);
        Assert.Contains("Start();", generated);
        Assert.DoesNotContain("IStoppedService", generated);
    }

    /// <summary>An update and a lifetime are separate things, and a service may hold both.</summary>
    [Fact]
    public void A_service_may_update_and_be_started()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Both
            {
                private void Start() { }

                private void Update() { }
            }
            """);

        Assert.Contains(
            "partial class Both : global::ReadyM.SDK.Services.IUpdatingService, "
            + "global::ReadyM.SDK.Services.IStartedService",
            generated);
        Assert.Contains("ServiceRegistrationHelper.RegisterUpdating<global::Mod.Both>(services)", generated);
    }

    [Fact]
    public void A_start_taking_anything_is_refused()
        => AssertReports("READYM024", """
            [Service]
            public sealed partial class Regeneration
            {
                private void Start(float seconds) { }
            }
            """);

    [Fact]
    public void A_stop_that_is_not_private_is_refused()
        => AssertReports("READYM024", """
            [Service]
            public sealed partial class Regeneration
            {
                internal void Stop() { }
            }
            """);

    /// <summary>A service that only watches a shape needs no update and no lifetime.</summary>
    [Fact]
    public void A_service_with_only_a_create_handler_is_accepted()
        => Assert.Empty(Reported("""
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler(typeof(Subject))]
                private void Track(Subject subject) { }
            }
            """));

    /// <summary>It has nothing to tick, so it is held rather than added to the update list.</summary>
    [Fact]
    public void A_service_with_only_a_create_handler_does_not_update()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler(typeof(Subject))]
                private void Track(Subject subject) { }
            }
            """);

        Assert.Contains("ServiceRegistrationHelper.Register<global::Mod.Bookkeeping>(services)", generated);
        Assert.Contains("class TrackWatch : global::ReadyM.SDK.Archetypes.CreateHandlerRegistration", generated);
        Assert.DoesNotContain("IUpdatingService", generated);
    }

    /// <summary>One service may watch a shape more than once, and update as well.</summary>
    [Fact]
    public void A_service_may_update_and_watch()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Both
            {
                private void Update() { }

                [CreateHandler(typeof(Subject))]
                private void First(Subject subject) { }

                [CreateHandler(typeof(Subject))]
                private void Second(Subject subject) { }
            }
            """);

        Assert.Contains("ServiceRegistrationHelper.RegisterUpdating<global::Mod.Both>(services)", generated);
        Assert.Contains(".First(new global::Mod.Subject(handle))", generated);
        Assert.Contains(".Second(new global::Mod.Subject(handle))", generated);
    }

    /// <summary>The other end of the same thing, and a service may watch both.</summary>
    [Fact]
    public void A_service_may_watch_a_shape_arriving_and_going()
    {
        var generated = Generated("""
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler(typeof(Subject))]
                private void Arrived(Subject subject) { }

                [DeleteHandler(typeof(Subject))]
                private void Going(Subject subject) { }
            }
            """);

        Assert.Contains("class ArrivedWatch : global::ReadyM.SDK.Archetypes.CreateHandlerRegistration", generated);
        Assert.Contains("class GoingDeleteWatch : global::ReadyM.SDK.Archetypes.DeleteHandlerRegistration", generated);
        Assert.Contains("    : base(global::Mod.Subject.WatchedComponents, declaredByShape: false)", generated);
        Assert.Contains("ServiceRegistrationHelper.Register<global::Mod.Bookkeeping>(services)", generated);
    }

    /// <summary>The rules are the same whichever end it watches.</summary>
    [Fact]
    public void A_delete_handler_taking_the_wrong_thing_is_refused()
        => AssertReports("READYM025", """
            [Service]
            public sealed partial class Bookkeeping
            {
                [DeleteHandler(typeof(Subject))]
                private void Track(int other) { }
            }
            """);

    /// <summary>A handler takes the shape it watches and nothing else.</summary>
    [Fact]
    public void A_create_handler_taking_the_wrong_thing_is_refused()
        => AssertReports("READYM025", """
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler(typeof(Subject))]
                private void Track(int other) { }
            }
            """);

    /// <summary>
    /// A shape's own handler watches itself. One sitting in a service has to say what it watches,
    /// and would otherwise be built and never called.
    /// </summary>
    [Fact]
    public void A_create_handler_naming_no_shape_is_refused()
        => AssertReports("READYM026", """
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler]
                private void Track(Subject subject) { }
            }
            """);

    /// <summary>A type that is not a shape carries no watch point, and nothing would ever call the handler.</summary>
    [Fact]
    public void A_create_handler_watching_something_that_is_not_a_shape_is_refused()
        => AssertReports("READYM026", """
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler(typeof(string))]
                private void Track(string other) { }
            }
            """);

    /// <summary>
    /// A shape holding nothing of its own is exactly the shapes it includes, and is recognised the
    /// way a query recognises it: by everything it is made of. People write archetypes and rarely
    /// name a mixin, so refusing this would be an arbitrary hole in the API.
    /// </summary>
    [Fact]
    public void A_handler_may_watch_a_shape_that_holds_nothing_of_its_own()
        => Assert.Empty(Reported("""
            [Service]
            public sealed partial class Bookkeeping
            {
                [CreateHandler(typeof(Nothing))]
                private void Track(Nothing nothing) { }
            }
            """));

    /// <summary>A class nobody declared a service is nobody's business, whatever it is called.</summary>
    [Fact]
    public void A_class_that_is_not_a_service_is_left_alone()
        => Assert.Empty(Reported("""
            public class Regeneration
            {
                private int Update() => 1;
            }
            """));
}
