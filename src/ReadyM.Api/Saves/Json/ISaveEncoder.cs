using System;

namespace ReadyM.Api.Saves.Json;

internal interface ISaveEncoder : ISaveWriter, IDisposable
{
    /// <summary>The encoded content.</summary>
    byte[] ToBytes();
}
