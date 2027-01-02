using ReadyM.Api.Idents;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Dimensions;

/// <summary>What a server handler of a game event can read about its dimension.</summary>
public static class EventContextExtensions
{
    extension(in EventContext context)
    {
        /// <summary>
        /// The event's dimension. A local event uses <see cref="DimensionId.Main"/> unless raised with RaiseIn.
        /// A replicated event uses the sender's dimension or the one the server resolved for it.
        /// </summary>
        public DimensionId Dimension => context.EventDimension;
    }
}
