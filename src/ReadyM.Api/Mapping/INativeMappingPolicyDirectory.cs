using Friflo.Engine.ECS;

namespace ReadyM.Api.Mapping;

internal interface INativeMappingPolicyDirectory : IMappingPolicyDirectory
{
    bool CanGameEventNotifyEcs(int eventId);
    bool CanGameEventNotifyEcs(int eventId, RawEntity context);

    bool CanEcsInvokeGameEvent(int eventId);
    bool CanEcsInvokeGameEvent(int eventId, RawEntity context);

    bool CanGameEventRunLocally(int eventId);
    bool CanGameEventRunLocally(int eventId, RawEntity context);
}