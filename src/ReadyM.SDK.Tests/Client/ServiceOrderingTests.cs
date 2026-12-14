using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// The order services update in: Before and After are hard, the priority decides the rest, and the input order decides
/// between equal priorities.
/// </summary>
/// <remarks>
/// Worked on plain names rather than on real services, because what is being pinned is the rule,
/// and a fixture per case would say less than the constraint it stands for.
/// </remarks>
public class ServiceOrderingTests
{
    private sealed record Node(Type Type, ServiceOrder Order);

    private sealed class A;
    private sealed class B;
    private sealed class C;
    private sealed class D;

    private static Node Of<T>(int priority = 100, Type[]? before = null, Type[]? after = null)
        => new(typeof(T), new ServiceOrder(priority, before, after));

    private static string Sort(params Node[] nodes)
        => string.Join(
            " ",
            ServiceOrdering.Sort(nodes, node => node.Type, node => node.Order)
                .Select(node => node.Type.Name));

    // -- priority ----------------------------------------------------------------------------------

    /// <summary>Lower runs earlier, which is the whole of what a priority says.</summary>
    [Fact]
    public void A_lower_priority_runs_first()
        => Assert.Equal("B A", Sort(Of<A>(100), Of<B>(0)));

    /// <summary>Nothing distinguishes them, so the order they were given in does, whatever their names.</summary>
    [Fact]
    public void Equal_priorities_keep_the_input_order()
        => Assert.Equal("B C A", Sort(Of<B>(), Of<C>(), Of<A>()));

    [Fact]
    public void A_priority_beats_the_input_order()
        => Assert.Equal("C B A", Sort(Of<B>(), Of<A>(), Of<C>(0)));

    /// <summary>Before and After beat a priority, and the input order with it.</summary>
    [Fact]
    public void A_constraint_beats_the_priority_and_the_input_order()
        => Assert.Equal("A C B", Sort(Of<C>(0), Of<B>(0, after: [typeof(A)]), Of<A>(50, before: [typeof(C)])));

    [Fact]
    public void The_same_input_gives_the_same_output()
    {
        Node[] nodes = [Of<D>(), Of<B>(), Of<C>(), Of<A>()];

        Assert.Equal(Sort(nodes), Sort(nodes));
        Assert.Equal("D B C A", Sort(nodes));
    }

    // -- constraints -------------------------------------------------------------------------------

    [Fact]
    public void Before_puts_one_ahead_of_another()
        => Assert.Equal("A B", Sort(Of<A>(before: [typeof(B)]), Of<B>()));

    [Fact]
    public void After_puts_one_behind_another()
        => Assert.Equal("B A", Sort(Of<A>(after: [typeof(B)]), Of<B>()));

    /// <summary>The constraint wins: A asks to be first and is still held until B has run.</summary>
    [Fact]
    public void A_constraint_beats_a_priority()
        => Assert.Equal("B A", Sort(Of<A>(0, after: [typeof(B)]), Of<B>(100)));

    /// <summary>Among what the constraints leave free, the priority still decides.</summary>
    [Fact]
    public void The_priority_decides_what_the_constraints_leave_open()
        => Assert.Equal("C B A", Sort(Of<A>(100, after: [typeof(B)]), Of<B>(50), Of<C>(0)));

    // -- what cannot be ordered --------------------------------------------------------------------

    /// <summary>A mod naming another mod's service is ordinary, and that mod may not be installed.</summary>
    [Fact]
    public void A_target_that_is_not_here_is_dropped()
    {
        var dropped = new List<(Type Named, Type By)>();

        var sorted = ServiceOrdering.Sort(
            [Of<A>(after: [typeof(D)]), Of<B>()],
            node => node.Type,
            node => node.Order,
            (named, by) => dropped.Add((named, by)));

        Assert.Equal("A B", string.Join(" ", sorted.Select(node => node.Type.Name)));
        Assert.Equal((typeof(D), typeof(A)), Assert.Single(dropped));
    }

    [Fact]
    public void A_cycle_is_refused()
    {
        var refused = Assert.Throws<ServiceOrderException>(()
            => Sort(Of<A>(before: [typeof(B)]), Of<B>(before: [typeof(A)])));

        Assert.Contains("A", refused.Cycle);
        Assert.Contains("B", refused.Cycle);
    }

    /// <summary>Named rather than counted, so the message says which constraints to look at.</summary>
    [Fact]
    public void A_longer_cycle_is_named()
    {
        var refused = Assert.Throws<ServiceOrderException>(() => Sort(
            Of<A>(before: [typeof(B)]),
            Of<B>(before: [typeof(C)]),
            Of<C>(before: [typeof(A)])));

        Assert.Contains("->", refused.Cycle);
        Assert.Contains("C", refused.Cycle);
    }

    /// <summary>One service out of a loop is enough to keep the rest orderable.</summary>
    [Fact]
    public void Everything_outside_a_loop_still_orders()
        => Assert.Equal("A B C", Sort(Of<A>(before: [typeof(B)]), Of<B>(before: [typeof(C)]), Of<C>()));
}
