using System.ComponentModel;

namespace ReadyM.SDK.Services;

/// <summary>
/// One updating [Service]'s type and where its update runs. A plain declaration, registered as an instance in the
/// scan; the updater reads the order from it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract record ServiceDeclaration(Type Service, ServiceOrder Order);

/// <summary>
/// The declaration of <typeparamref name="TService"/>: a type of its own, since the container keeps one instance
/// registration per implementation type.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record ServiceDeclaration<TService>(ServiceOrder Order) : ServiceDeclaration(typeof(TService), Order);
