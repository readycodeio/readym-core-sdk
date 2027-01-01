using System.Runtime.InteropServices;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Interop;

namespace ReadyM.SDK.Server.Characters;

/// <summary>The players' characters, asked of the host; a refused call comes back as false, null or empty.</summary>
internal sealed class ModCharacterService : ICharacters
{
    public struct NativeBinding
    {
        public required IntPtr GetCharacters;             // GetCharactersDelegate
        public required IntPtr GetCurrentCharacter;       // GetCurrentCharacterDelegate
        public required IntPtr GetLastSelectedCharacter;  // GetLastSelectedCharacterDelegate
        public required IntPtr CreateCharacter;           // CreateCharacterDelegate
        public required IntPtr SelectCharacter;           // SelectCharacterDelegate
    }

    private GetCharactersDelegate? _getCharacters;
    private GetCurrentCharacterDelegate? _getCurrent;
    private GetLastSelectedCharacterDelegate? _getLastSelected;
    private CreateCharacterDelegate? _create;
    private SelectCharacterDelegate? _select;

    public void Bind(NativeBinding binding)
    {
        _getCharacters = Marshal.GetDelegateForFunctionPointer<GetCharactersDelegate>(binding.GetCharacters);
        _getCurrent = Marshal.GetDelegateForFunctionPointer<GetCurrentCharacterDelegate>(binding.GetCurrentCharacter);
        _getLastSelected =
            Marshal.GetDelegateForFunctionPointer<GetLastSelectedCharacterDelegate>(binding.GetLastSelectedCharacter);
        _create = Marshal.GetDelegateForFunctionPointer<CreateCharacterDelegate>(binding.CreateCharacter);
        _select = Marshal.GetDelegateForFunctionPointer<SelectCharacterDelegate>(binding.SelectCharacter);
    }

    public unsafe IReadOnlyList<CharacterInfo> GetCharacters(PlayerId player)
    {
        var getCharacters = Bound(_getCharacters);

        // Asked again when the list grew between the two calls
        var buffer = new CharacterInfoData[8];
        while (true)
        {
            int count;
            fixed (CharacterInfoData* pointer = buffer)
                count = getCharacters(player, pointer, buffer.Length);

            if (count <= buffer.Length)
                return buffer.Take(count).Select(ToInfo).ToArray();

            buffer = new CharacterInfoData[count];
        }
    }

    public unsafe CharacterId? GetCurrentCharacter(PlayerId player)
    {
        Guid id;
        return Bound(_getCurrent)(player, &id) != 0 ? new CharacterId(id) : null;
    }

    public unsafe CharacterId? GetLastSelectedCharacter(PlayerId player)
    {
        Guid id;
        return Bound(_getLastSelected)(player, &id) != 0 ? new CharacterId(id) : null;
    }

    public unsafe CharacterId? CreateCharacter(PlayerId player)
    {
        Guid id;
        return Bound(_create)(player, &id) != 0 ? new CharacterId(id) : null;
    }

    public bool SelectCharacter(PlayerId player, CharacterId id) => Bound(_select)(player, id.Value) != 0;

    private static CharacterInfo ToInfo(CharacterInfoData data) => new(
        new CharacterId(data.Id),
        new DateTime(data.CreatedTicks, DateTimeKind.Utc),
        new DateTime(data.LastPlayedTicks, DateTimeKind.Utc));

    private static T Bound<T>(T? member) where T : Delegate
        => member ?? throw new InvalidOperationException(
            "ModCharacterService is bound in BindModCharacterService, and was called before it.");
}
