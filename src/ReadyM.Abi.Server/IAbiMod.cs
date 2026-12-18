namespace ReadyM.Abi.Server;

/// <summary>
/// The entry of a C# mod built against SDK major 2, for this proof of concept: its constructor takes the exported
/// interfaces it needs, Start runs once after creation, Update once per ECS tick. Services and DI come later.
/// </summary>
public interface IAbiMod
{
    void Start();

    void Update();
}
