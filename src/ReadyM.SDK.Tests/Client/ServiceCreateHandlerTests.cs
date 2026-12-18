using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// A [CreateHandler(typeof(Shape))] in a service watches a shape the service did not declare, and
/// the shape it watches may live in another assembly.
/// </summary>
public class ServiceCreateHandlerTests : ClientSdkTest
{
    [Fact]
    public void A_service_is_told_when_a_shape_it_watches_appears()
    {
        Entities.Create<Parcel>();
        Entities.Create<Parcel>();

        Assert.Equal(2, Container.Resolve<Bookkeeping>().Seen.Count);
    }

    /// <summary>The shape's own handler runs first, over the whole entity, so a watcher reads what it left.</summary>
    [Fact]
    public void A_service_sees_what_the_shape_set_for_itself()
    {
        Entities.Create<Parcel>();

        Assert.Equal([7], Container.Resolve<Bookkeeping>().Seen);
    }
}
