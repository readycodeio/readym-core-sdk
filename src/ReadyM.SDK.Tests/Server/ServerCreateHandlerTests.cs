using ReadyM.SDK.Server;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Tests.Server.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// A server mod's create runs its shape's create handlers once, through the relay's post-create callback, for a local and
/// a networked entity alike.
/// </summary>
public class ServerCreateHandlerTests : ServerSdkTest
{
    /// <summary>Parcel's own handler sets the mark, and the service watching Parcel sees it, once.</summary>
    [Fact]
    public void A_local_shapes_handler_runs_once_on_create()
    {
        var parcel = Entities.Create<Parcel>();

        Assert.Equal(7, parcel.Mark);
        Assert.Equal([7], Container.Resolve<Bookkeeping>().Seen);
    }

    [Fact]
    public void A_local_shapes_handlers_run_once()
    {
        var parcel = Entities.Create<CountedParcel>();

        Assert.Equal(7, parcel.Mark);
        Assert.Equal(1, parcel.Runs);
    }

    [Fact]
    public void A_networked_shapes_handlers_run_once()
    {
        var beacon = Entities.Create<CountedBeacon>();

        Assert.NotNull(Relay.NetworkedOf(IdentityOf(beacon)));
        Assert.Equal(7, beacon.Mark);
        Assert.Equal(1, beacon.Runs);
    }
}
