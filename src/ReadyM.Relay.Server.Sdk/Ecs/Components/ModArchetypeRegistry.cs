using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;

namespace ReadyM.Relay.Server.Sdk.Ecs.Components;

/// <summary>
/// The managed mod side's twin of ArchetypeRegistry: every archetype registration runs in its constructor, then it
/// seals. Bound in step 3 it carries each staged call to ModArchetypeRegistration's same-named one, then completes it;
/// bound in step 4b its lookups carry to ArchetypeRegistry's. It holds no ids and folds nothing: ArchetypeRegistry does
/// both at its seal.
/// </summary>
internal sealed class ModArchetypeRegistry : IArchetypeRegistry, IArchetypeNames
{
    /// <summary>
    /// What it calls on the AOT side: step 3 fills ModArchetypeRegistration's three, step 4b the sealed
    /// ArchetypeRegistry's two.
    /// </summary>
    public struct NativeBinding
    {
        public IntPtr RegisterArchetype;   // RegisterArchetypeDelegate
        public IntPtr ModifyArchetype;     // ModifyArchetypeDelegate
        public IntPtr Complete;            // CompleteModArchetypeRegistrationDelegate
        public IntPtr TryGetArchetypeId;   // TryGetArchetypeIdDelegate
        public IntPtr TryGetName;          // TryGetNameDelegate
    }

    /// <summary>A builder's components and tags by full type name, for crossing to the AOT side.</summary>
    private sealed class CollectNamesCallback(ArchetypeName archetype) : IArchetypeBuilderCallback
    {
        public readonly List<string> Components = [];
        public readonly List<string> Tags = [];

        public void AcceptComponentType<T>(ArchetypeBuilder builder) where T : struct, IComponent
            => Components.Add(typeof(T).FullName!);

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue) where T : struct, IComponent
            => throw new NotSupportedException(
                $"The archetype '{archetype}' gives {typeof(T).FullName} a default value, which does not cross to the AOT side.");

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
            => throw new NotSupportedException(
                $"The archetype '{archetype}' adds a component by struct index {structIndex}, which does not cross to the AOT side.");

        public void AcceptTag<T>(ArchetypeBuilder builder) where T : struct, ITag
            => Tags.Add(typeof(T).FullName!);

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
        {
            foreach (var tag in tags)
                Tags.Add(tag.Type.FullName!);
        }
    }

    private readonly List<(ArchetypeName Name, ArchetypeBuilder Builder)> _archetypes = [];

    // Each on a fresh builder holding only what it adds
    private readonly List<(ArchetypeName Name, ArchetypeBuilder Added)> _modifications = [];

    private readonly List<IArchetypeBuilderCallback> _filters = [];

    private bool _sealed;

    // Null until BindIds
    private TryGetArchetypeIdDelegate? _tryGetArchetypeId;
    private TryGetNameDelegate? _tryGetName;

    /// <summary>Every registration registers here, then it seals.</summary>
    public ModArchetypeRegistry(IEnumerable<IArchetypeRegistration> registrations)
    {
        foreach (var registration in registrations)
            registration.Register(this);

        Seal();
    }

    /// <summary>Stages the archetype; throws on an empty name, a name registered twice, or once sealed.</summary>
    public void RegisterArchetype(ArchetypeName name, ArchetypeBuilder builder)
    {
        ThrowIfSealed($"register the archetype '{name}'");

        if (string.IsNullOrEmpty(name.Value))
            throw new ArgumentException("An archetype name must not be empty.", nameof(name));

        if (_archetypes.Exists(archetype => archetype.Name == name))
            throw new InvalidOperationException($"An archetype named '{name}' is already registered.");

        _archetypes.Add((name, builder));
    }

    /// <summary>Stages what the callback adds to the archetype, on a fresh builder; throws once sealed.</summary>
    public void ModifyArchetype(ArchetypeName name, Action<ArchetypeBuilder> callback)
    {
        ThrowIfSealed($"modify the archetype '{name}'");

        var added = new ArchetypeBuilder();
        callback(added);
        _modifications.Add((name, added));
    }

    /// <summary>Stages a filter every builder gets as it seals; throws once sealed.</summary>
    public void RegisterFilter(IArchetypeBuilderCallback filter)
    {
        ThrowIfSealed($"add the filter {filter.GetType().Name}");
        _filters.Add(filter);
    }

    /// <summary>
    /// Every filter on every builder, so each mod networked component's change component crosses too: the AOT side's
    /// copy of the filter skips mod components.
    /// </summary>
    private void Seal()
    {
        foreach (var filter in _filters)
        {
            foreach (var (_, builder) in _archetypes)
                builder.RegisterFilter(filter);

            foreach (var (_, added) in _modifications)
                added.RegisterFilter(filter);
        }

        _sealed = true;
    }

    /// <summary>
    /// Bind step 3: each staged archetype, then each modification, to its same-named call on ModArchetypeRegistration,
    /// components and tags by full type name; then Complete.
    /// </summary>
    public void Bind(NativeBinding binding)
    {
        var registerArchetype = Marshal.GetDelegateForFunctionPointer<RegisterArchetypeDelegate>(binding.RegisterArchetype);
        var modifyArchetype = Marshal.GetDelegateForFunctionPointer<ModifyArchetypeDelegate>(binding.ModifyArchetype);

        foreach (var (name, builder) in _archetypes)
        {
            var collected = Collect(name, builder);
            var components = ToNative(collected.Components);
            var tags = ToNative(collected.Tags);

            try
            {
                registerArchetype(new NativeString256(name.Value, false), builder.IsReplicated ? (byte)1 : (byte)0, components, tags);
            }
            finally
            {
                components.Dispose();
                tags.Dispose();
            }
        }

        foreach (var (name, added) in _modifications)
        {
            var collected = Collect(name, added);
            var components = ToNative(collected.Components);
            var tags = ToNative(collected.Tags);

            try
            {
                modifyArchetype(new NativeString256(name.Value, false), components, tags);
            }
            finally
            {
                components.Dispose();
                tags.Dispose();
            }
        }

        Marshal.GetDelegateForFunctionPointer<CompleteModArchetypeRegistrationDelegate>(binding.Complete)();
    }

    /// <summary>Bind step 4b: from here each lookup carries to ArchetypeRegistry's.</summary>
    public void BindIds(NativeBinding binding)
    {
        _tryGetArchetypeId = Marshal.GetDelegateForFunctionPointer<TryGetArchetypeIdDelegate>(binding.TryGetArchetypeId);
        _tryGetName = Marshal.GetDelegateForFunctionPointer<TryGetNameDelegate>(binding.TryGetName);
    }

    /// <summary>ArchetypeRegistry's id for the name; throws before BindIds.</summary>
    public unsafe bool TryGetArchetypeId(ArchetypeName name, out ArchetypeId archetypeId)
    {
        var tryGetArchetypeId = _tryGetArchetypeId ?? throw new InvalidOperationException(
            $"ModArchetypeRegistry's lookups are not bound yet, so the archetype '{name}' has no id here.");

        ArchetypeId found;
        var hit = tryGetArchetypeId(new NativeString256(name.Value, false), &found) != 0;

        archetypeId = found;
        return hit;
    }

    /// <summary>ArchetypeRegistry's name for the id; throws before BindIds.</summary>
    public unsafe bool TryGetName(ArchetypeId archetypeId, out ArchetypeName name)
    {
        var tryGetName = _tryGetName ?? throw new InvalidOperationException(
            $"ModArchetypeRegistry's lookups are not bound yet, so the archetype {archetypeId} has no name here.");

        NativeString256 found;

        if (tryGetName(archetypeId, &found) == 0)
        {
            name = default;
            return false;
        }

        name = new ArchetypeName(found.ToString());
        return true;
    }

    public ArchetypeId GetArchetypeId(ArchetypeName name)
        => TryGetArchetypeId(name, out var archetypeId)
            ? archetypeId
            : throw new InvalidOperationException($"No archetype named '{name}' is registered.");

    private static CollectNamesCallback Collect(ArchetypeName name, ArchetypeBuilder builder)
    {
        var collected = new CollectNamesCallback(name);
        builder.Accept(collected);
        return collected;
    }

    private static NativeList<NativeString256> ToNative(List<string> names)
    {
        var list = new NativeList<NativeString256>(names.Count, AllocatorKind.Default);

        foreach (var name in names)
            list.Add(new NativeString256(name, false));

        return list;
    }

    private void ThrowIfSealed(string what)
    {
        if (_sealed)
            throw new InvalidOperationException(
                $"ModArchetypeRegistry is sealed, so it cannot {what}: register through an IArchetypeRegistration it receives.");
    }
}
