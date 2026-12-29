using System.ComponentModel;

namespace ReadyM.SDK.Services;

/// <summary>
/// What a [Service] declaring a Stop compiles down to.
/// Implemented by generated code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IStoppedService
{
    /// <summary>Runs the service's own Stop.</summary>
    void Stop();
}
