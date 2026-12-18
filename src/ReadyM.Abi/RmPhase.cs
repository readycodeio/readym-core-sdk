namespace ReadyM.Abi;

/// <summary>The phases the host drives each runtime instance through.</summary>
public enum RmPhase : int
{
    Start = 1,

    // FixMe(2026-12-18-lua-poc-milestone-3): ticks arrive as phase Update. Mods register a tick ref through invoke and the host calls it.
    Update = 2,
}
