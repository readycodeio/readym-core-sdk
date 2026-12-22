using System;

namespace ReadyM.Api.Saves.Json;

internal interface ISaveDecoder : ISaveReader, IDisposable
{
    /// <summary>Moves back to the start of the content so the next pass reads it from the root.</summary>
    void Rewind();

    /// <summary>Steps over the value at the current position without decoding it.</summary>
    void SkipValue();
}
