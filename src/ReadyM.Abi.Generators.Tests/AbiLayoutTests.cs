using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ReadyM.Abi;

namespace ReadyM.Abi.Generators.Tests;

// The C# half of the layout contract: the same sizes and offsets native/rm_abi.h asserts at compile time.
public sealed class AbiLayoutTests
{
    [Fact]
    public void Every_struct_has_the_size_and_offsets_the_C_header_asserts()
    {
        Assert.Equal(32, Unsafe.SizeOf<RmValue>());
        Assert.Equal([8, 16, 24], new[] { nameof(RmValue.I), nameof(RmValue.F), nameof(RmValue.P) }.Select(f => (int)Marshal.OffsetOf<RmValue>(f)));
        Assert.Equal(260, Unsafe.SizeOf<RmError>());
        Assert.Equal(48, Unsafe.SizeOf<RmCall>());
        Assert.Equal([8, 16, 24, 40], new[] { nameof(RmCall.Caller), nameof(RmCall.Argc), nameof(RmCall.Args), nameof(RmCall.Error) }.Select(f => (int)Marshal.OffsetOf<RmCall>(f)));
        Assert.Equal(24, Unsafe.SizeOf<RmHostApi>());
        Assert.Equal(16, (int)Marshal.OffsetOf<RmHostApi>(nameof(RmHostApi.Provide)));
        Assert.Equal(40, Unsafe.SizeOf<RmModInfo>());
        Assert.Equal(32, (int)Marshal.OffsetOf<RmModInfo>(nameof(RmModInfo.SchemaLen)));
        Assert.Equal(48, Unsafe.SizeOf<RmRuntimeApi>());
        Assert.Equal([32, 40], new[] { nameof(RmRuntimeApi.Call), nameof(RmRuntimeApi.Release) }.Select(f => (int)Marshal.OffsetOf<RmRuntimeApi>(f)));
    }

    [Fact]
    public void An_error_message_longer_than_the_buffer_is_cut_on_a_character_boundary()
    {
        var error = new RmError();
        var message = new string('ą', 200);   // 400 bytes of UTF-8

        error.Set(RmStatus.Error, message);

        Assert.Equal(RmStatus.Error, error.Code);
        Assert.Equal(new string('ą', 127), error.GetMessage());
    }
}
