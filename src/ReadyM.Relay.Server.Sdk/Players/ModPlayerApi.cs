using System.Runtime.InteropServices;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Interop;

namespace ReadyM.Relay.Server.Sdk.Players;

/// <summary>
/// Provides access to player events and actions on the server.
/// </summary>
internal class ModPlayerApi : IPlayers
{
    public struct NativeBinding
    {
        public required IntPtr Kick;                 // KickPlayerDelegate
        public required IntPtr GetReadyMId;          // GetReadyMIdDelegate
        public required IntPtr GetCurrentArea;       // GetCurrentAreaDelegate
        public required IntPtr InArea;               // GetAreaPlayersDelegate
        public required IntPtr InCell;               // GetCellPlayersDelegate
        public required IntPtr RotateCellMasters;    // RotateCellMastersDelegate
        public required IntPtr DropConnection;       // DropConnectionDelegate
    }

    private KickPlayerDelegate? _kick;
    private GetReadyMIdDelegate? _getReadyMId;
    private GetCurrentAreaDelegate? _getCurrentArea;
    private GetAreaPlayersDelegate? _inArea;
    private GetCellPlayersDelegate? _inCell;
    private RotateCellMastersDelegate? _rotateCellMasters;
    private DropConnectionDelegate? _dropConnection;

    public void Bind(NativeBinding binding)
    {
        _kick = Marshal.GetDelegateForFunctionPointer<KickPlayerDelegate>(binding.Kick);
        _getReadyMId = Marshal.GetDelegateForFunctionPointer<GetReadyMIdDelegate>(binding.GetReadyMId);
        _getCurrentArea = Marshal.GetDelegateForFunctionPointer<GetCurrentAreaDelegate>(binding.GetCurrentArea);
        _inArea = Marshal.GetDelegateForFunctionPointer<GetAreaPlayersDelegate>(binding.InArea);
        _inCell = Marshal.GetDelegateForFunctionPointer<GetCellPlayersDelegate>(binding.InCell);
        _rotateCellMasters = Marshal.GetDelegateForFunctionPointer<RotateCellMastersDelegate>(binding.RotateCellMasters);
        _dropConnection = Marshal.GetDelegateForFunctionPointer<DropConnectionDelegate>(binding.DropConnection);
    }

    /// <summary>
    /// Kicks the player from the server. This is a hard disconnect, and the player will not be able to reconnect until they restart the game.
    /// </summary>
    /// <param name="player">The player to kick.</param>
    public void Kick(PlayerId player) => Bound(_kick)(player);

    /// <summary>
    /// Test tool: every cell the requester has active gets the next player in it as master client,
    /// and every entity in that cell that allows ownership transfer follows to the new master.
    /// </summary>
    public void RotateCellMasters(PlayerId requester) => Bound(_rotateCellMasters)(requester);

    /// <summary>
    /// Test tool: the server forgets the player's connection without telling them, which is what a dead network
    /// looks like from both ends. Nothing is revoked, so the game can reconnect.
    /// </summary>
    public void DropConnection(PlayerId player) => Bound(_dropConnection)(player);

    /// <inheritdoc />
    public unsafe FullAreaId? GetCurrentArea(PlayerId player)
    {
        FullAreaId area;
        return Bound(_getCurrentArea)(player, &area) != 0 ? area : null;
    }

    /// <inheritdoc />
    public List<PlayerId> InArea(AreaId area) => InArea(new FullAreaId(DimensionId.Main, area), everyDimension: 1);

    /// <inheritdoc />
    public List<PlayerId> InArea(FullAreaId area) => InArea(area, everyDimension: 0);

    /// <inheritdoc />
    public List<PlayerId> InCell(AreaId area, CellId cell)
        => InCell(new FullCellId(DimensionId.Main, area, cell), everyDimension: 1);

    /// <inheritdoc />
    public List<PlayerId> InCell(FullCellId cell) => InCell(cell, everyDimension: 0);

    private unsafe List<PlayerId> InArea(FullAreaId area, byte everyDimension)
        => Collect((inArea: Bound(_inArea), area, everyDimension),
            static (state, b, c) => state.inArea(state.area, state.everyDimension, b, c));

    private unsafe List<PlayerId> InCell(FullCellId cell, byte everyDimension)
        => Collect((inCell: Bound(_inCell), cell, everyDimension),
            static (state, b, c) => state.inCell(state.cell, state.everyDimension, b, c));

    /// <summary>A pointer cannot be a generic argument, so the ask has a type of its own.</summary>
    private unsafe delegate int Ask<TState>(TState state, PlayerId* buffer, int capacity);

    /// <summary>
    /// Asks for the players, growing the buffer once if the first ask did not fit. The host answers with the
    /// count whether or not it wrote anything, so a second ask with that much room always works.
    /// </summary>
    private static unsafe List<PlayerId> Collect<TState>(TState state, Ask<TState> ask)
    {
        List<PlayerId> into = [];

        const int room = 64;
        var small = stackalloc PlayerId[room];
        var found = ask(state, small, room);

        if (found <= room)
        {
            for (var i = 0; i < found; i++)
                into.Add(small[i]);

            return into;
        }

        var large = new PlayerId[found];
        fixed (PlayerId* buffer = large)
        {
            found = ask(state, buffer, large.Length);
        }

        for (var i = 0; i < found && i < large.Length; i++)
            into.Add(large[i]);

        return into;
    }

    /// <summary>
    /// Get the id ReadyM assigned to this player's account, or null if this server has not seen them since it started.
    /// Global to the platform: the same player carries the same id every time, it survives reconnects
    /// and server restarts. <see cref="PlayerId"/> does none of that, so key anything you persist on this instead.
    /// </summary>
    public Guid? GetReadyMId(PlayerId player)
    {
        var readyMId = Bound(_getReadyMId)(player);
        return readyMId != Guid.Empty ? readyMId : null;
    }

    private static T Bound<T>(T? member) where T : Delegate
        => member ?? throw new InvalidOperationException(
            "ModPlayerApi is bound in BindModPlayerApi, and was called before it.");
}
