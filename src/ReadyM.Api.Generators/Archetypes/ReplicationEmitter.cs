using System.Text;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Declares that a shape's component replicates, and how its changes travel.</summary>
internal static class ReplicationEmitter
{
    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        if (!model.RegistersReplication)
            return;

        sb.AppendLine($$"""

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
internal static class {{model.Name}}Replication
{
    public static void Register({{ArchetypeNames.DependencyContainer}} services)
        => {{ArchetypeNames.ReplicationRegistrationHelper}}.Register<{{model.QualifiedComponent}}>(
            services, {{ArchetypeNames.Delivery}}.{{model.Delivery}});
}
""");
    }
}
