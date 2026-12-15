using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ReadyM.Api.Compat;

namespace ReadyM.Api.ECS.Registry;

/// <summary>
/// The components the native side shares. Ids are the base's, in full name order; the native side takes each one's id
/// from its place in <see cref="GetComponentTypes"/>, which is in id order.
/// <para>
/// Thread affinity: single-threaded (<c>2026-09-16-public-single-thread</c>), as <see cref="IdComponentRegistryBase{TRegistry,TComponent,TContext}"/>.
/// </para>
/// </summary>
internal class NativeComponentRegistry(IEnumerable<INativeComponentRegistration> registrations)
    : IdComponentRegistryBase<INativeComponentRegistry, ValueType>(registrations, MaxComponents), INativeComponentRegistry
{
    // Each id crosses to the native side as an int (the types' static Id fields, the C++ side's IdSetter)
    private const int MaxComponents = int.MaxValue;

    // FixMe(2026-10-19-twins-scan-sdk): sets each type's static Id field to its id, a stateful static. It goes with the
    // SDK's other statics.
    protected override void OnIdAssigned(int id, RegisteredComponent component)
        => component.Type!.GetField("Id", BindingFlags.Static | BindingFlags.Public)?.SetValue(null, id);

    public List<Type> GetComponentTypes()
        => RegisteredComponents.Select(component => component.Type!).ToList();

    public INativeComponentRegistry RegisterComponent<T>(T defaultValue = default) where T : struct
        => RegisterComponentImpl(defaultValue);

    public Type? GetComponentType(int componentId)
        => componentId >= 0 && componentId < RegisteredComponents.Count ? RegisteredComponents[componentId].Type : null;
}
