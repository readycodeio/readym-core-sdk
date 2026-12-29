using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>An RPC walks the dictionary it sends for every message, so the usual kind is walked without an allocation.</summary>
public class DictionaryItemsTests
{
    [Fact]
    public void A_Dictionary_is_walked_without_an_allocation()
    {
        IReadOnlyDictionary<int, int> items = new Dictionary<int, int> { [1] = 10, [2] = 20 };
        Assert.Equal(33, Sum(items));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
            Sum(items);

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void Any_other_kind_is_walked_too_and_null_is_empty()
    {
        Assert.Equal(33, Sum(new SortedDictionary<int, int> { [1] = 10, [2] = 20 }));
        Assert.Equal(0, Sum(null));
    }

    private static int Sum(IReadOnlyDictionary<int, int>? items)
    {
        var sum = 0;
        foreach (var item in new DictionaryItems<int, int>(items))
            sum += item.Key + item.Value;

        return sum;
    }
}
