namespace ReadyM.Abi;

/// <summary>One exported method on the host's side: reads the call's arguments, runs, writes its returns or its error.</summary>
public unsafe delegate int RmDispatch(RmCall* call);
