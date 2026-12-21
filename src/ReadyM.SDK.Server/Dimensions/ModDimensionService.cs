using System.Runtime.InteropServices;
using ReadyM.Api.Idents;
using ReadyM.Native.Container;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Dimensions;

/// <summary>The dimensions, asked of the host; every refusal comes back as the exception the host's service throws.</summary>
internal sealed class ModDimensionService : IDimensions
{
    public struct NativeBinding
    {
        public required IntPtr Create;                    // CreateDimensionDelegate
        public required IntPtr Delete;                    // DeleteDimensionDelegate
        public required IntPtr SetPlayerDimension;        // SetPlayerDimensionDelegate
        public required IntPtr Exists;                    // DimensionExistsDelegate
        public required IntPtr TryFind;                   // TryFindDimensionDelegate
        public required IntPtr GetPlayerDimension;        // PlayerDimensionDelegate
        public required IntPtr GetCurrentDimension;       // CurrentDimensionDelegate
        public required IntPtr GetEntityDimension;        // EntityDimensionDelegate
        public required IntPtr IsEntityOriginDimension;   // IsEntityOriginDimensionDelegate
        public required IntPtr ResolveArea;               // ResolveAreaDelegate
    }

    private CreateDimensionDelegate? _create;
    private DeleteDimensionDelegate? _delete;
    private SetPlayerDimensionDelegate? _setPlayerDimension;
    private DimensionExistsDelegate? _exists;
    private TryFindDimensionDelegate? _tryFind;
    private PlayerDimensionDelegate? _playerDimension;
    private CurrentDimensionDelegate? _currentDimension;
    private EntityDimensionDelegate? _entityDimension;
    private IsEntityOriginDimensionDelegate? _isEntityOriginDimension;
    private ResolveAreaDelegate? _resolveArea;

    public void Bind(NativeBinding binding)
    {
        _create = Marshal.GetDelegateForFunctionPointer<CreateDimensionDelegate>(binding.Create);
        _delete = Marshal.GetDelegateForFunctionPointer<DeleteDimensionDelegate>(binding.Delete);
        _setPlayerDimension = Marshal.GetDelegateForFunctionPointer<SetPlayerDimensionDelegate>(binding.SetPlayerDimension);
        _exists = Marshal.GetDelegateForFunctionPointer<DimensionExistsDelegate>(binding.Exists);
        _tryFind = Marshal.GetDelegateForFunctionPointer<TryFindDimensionDelegate>(binding.TryFind);
        _playerDimension = Marshal.GetDelegateForFunctionPointer<PlayerDimensionDelegate>(binding.GetPlayerDimension);
        _currentDimension = Marshal.GetDelegateForFunctionPointer<CurrentDimensionDelegate>(binding.GetCurrentDimension);
        _entityDimension = Marshal.GetDelegateForFunctionPointer<EntityDimensionDelegate>(binding.GetEntityDimension);
        _isEntityOriginDimension =
            Marshal.GetDelegateForFunctionPointer<IsEntityOriginDimensionDelegate>(binding.IsEntityOriginDimension);
        _resolveArea = Marshal.GetDelegateForFunctionPointer<ResolveAreaDelegate>(binding.ResolveArea);
    }

    /// <summary>The entity's dimension by its raw identity, for the entity api's own lookups.</summary>
    internal DimensionId EntityDimensionOf(Friflo.Engine.ECS.RawEntity entity) => Bound(_entityDimension)(entity);

    public bool Exists(DimensionId id) => Bound(_exists)(id) != 0;

    public unsafe bool TryFind(string name, out DimensionId id)
    {
        DimensionId found;
        var ok = Bound(_tryFind)(new NativeString256(name, useWide: false), &found) != 0;
        id = found;
        return ok;
    }

    public unsafe DimensionId Create(DimensionOptions options)
    {
        var areas = options.Areas is { } set ? set.ToArray() : null;

        fixed (AreaId* areaPointer = areas)
        {
            var data = new DimensionOptionsData
            {
                Name = new NativeString256(options.Name ?? string.Empty, useWide: false),
                HasName = options.Name is null ? (byte)0 : (byte)1,
                Parent = options.Parent,
                Areas = areaPointer,
                AreaCount = areas?.Length ?? -1,
                Persistent = options.Persistent ? (byte)1 : (byte)0,
                Seed = options.Seed ? (byte)1 : (byte)0,
                DeleteWhenEmpty = options.DeleteWhenEmpty ? (byte)1 : (byte)0,
            };

            DimensionId created;
            Check(Bound(_create)(&data, &created), options.Name ?? "a dimension");
            return created;
        }
    }

    public void Delete(DimensionId id) => Check(Bound(_delete)(id), id.ToString());

    public DimensionId GetPlayerDimension(PlayerId player) => Bound(_playerDimension)(player);

    public DimensionId GetCurrentDimension(PlayerId player) => Bound(_currentDimension)(player);

    public DimensionId GetEntityDimension(EntityHandle entity) => Bound(_entityDimension)(entity.RawEntity);

    public bool IsEntityOriginDimension(EntityHandle entity, DimensionId dimension)
        => Bound(_isEntityOriginDimension)(entity.RawEntity, dimension) != 0;

    public FullAreaId ResolveArea(DimensionId from, AreaId area) => new(Bound(_resolveArea)(from, area), area);

    public void SetPlayerDimension(PlayerId player, DimensionId id)
        => Check(Bound(_setPlayerDimension)(player, id), $"{player} to {id}");

    private static void Check(DimensionCallResult result, string what)
    {
        switch (result)
        {
            case DimensionCallResult.Done:
                return;
            case DimensionCallResult.NotLive:
                throw new KeyNotFoundException($"The dimension is not live ({what}).");
            case DimensionCallResult.NotConnected:
                throw new KeyNotFoundException($"The player is not connected ({what}).");
            case DimensionCallResult.NameRequired:
                throw new ArgumentException($"A persistent dimension needs a name ({what}).");
            case DimensionCallResult.NameTaken:
                throw new InvalidOperationException($"A dimension with this name is live ({what}).");
            case DimensionCallResult.ParentNotLive:
                throw new InvalidOperationException($"The parent dimension is not live ({what}).");
            case DimensionCallResult.HasChildren:
                throw new InvalidOperationException($"The dimension has child dimensions; delete them first ({what}).");
            case DimensionCallResult.IsMain:
                throw new InvalidOperationException($"The main dimension cannot be deleted ({what}).");
            case DimensionCallResult.Deleting:
                throw new InvalidOperationException($"The dimension is being deleted ({what}).");
            default:
                throw new ArgumentOutOfRangeException(nameof(result), result, "Unknown dimension call result.");
        }
    }

    private static T Bound<T>(T? member) where T : Delegate
        => member ?? throw new InvalidOperationException(
            "ModDimensionService is bound in BindModDimensionService, and was called before it.");
}
