using Xunit;

// The client keeps its mod systems' gate in a static, which tests open and close.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
