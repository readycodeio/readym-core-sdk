using BenchmarkDotNet.Running;
using Friflo.Engine.ECS;

namespace ReadyM.SDK.Tests.Benchmarks;

public static class Program
{
    public static void Main(string[] args)
    {
        SchemaBootstrap.InitializeFromLoadedAssemblies();
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
