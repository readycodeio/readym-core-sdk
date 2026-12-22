using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ReadyM.Abi.Generators;

/// <summary>
/// What the files a project lists declare, read by the front ends the relay reads them with, so both agree on every
/// layout: a Lua entry file's literal tables, and a shapes.json. The mod's own files and those of the mods it uses.
/// </summary>
internal static class DeclaredSchema
{
    public const string FileName = "shapes.json";

    /// <summary>The file a mod of the SDK before ships its shapes in, for SDK 2.0 mods: read as shapes.json is.</summary>
    public const string BridgeFileName = "v1-schema.json";

    /// <summary>One file's declarations with the file they are in, for a diagnostic that points at a line of it.</summary>
    internal sealed record File(AdditionalText Source, SourceText Text, SchemaSet Schema, ImmutableArray<Diagnostic> Diagnostics);

    public static bool Reads(AdditionalText file) =>
        file.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
        || string.Equals(System.IO.Path.GetFileName(file.Path), FileName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(System.IO.Path.GetFileName(file.Path), BridgeFileName, StringComparison.OrdinalIgnoreCase);

    public static File? Read(AdditionalText file, CancellationToken ct)
    {
        var text = file.GetText(ct);
        if (text is null)
            return null;

        IReadOnlyList<LuaContractError> errors;
        var schema = file.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
            ? LuaSchemaParser.Parse(text.ToString(), out errors)
            : ShapeSchemaJson.Read(text.ToString(), out errors);

        var name = System.IO.Path.GetFileName(file.Path);
        return new File(file, text, schema,
            [.. errors.Select(e => Diagnostic.Create(SdkExportGenerator.Declaration, At(file, text, e.Line), $"{name}:{e.Line}: {e.Message}"))]);
    }

    /// <summary>
    /// Everything declared that can be used, as one set with its types: by the listed files, by this project's C#
    /// (<paramref name="here"/>) and by the C# mods it references. And what cannot be used: a name declared twice, a
    /// field whose type nothing declares, an include of no mixin.
    /// </summary>
    public static (SchemaSet Schema, SchemaTypes Types, ImmutableArray<Diagnostic> Diagnostics) Resolve(
        ImmutableArray<File?> files, SchemaSet here, ImmutableArray<SchemaSet> referenced)
    {
        var read = files.Where(f => f is not null).Select(f => f!).OrderBy(f => f.Source.Path, StringComparer.Ordinal).ToList();
        var diagnostics = read.SelectMany(f => f.Diagnostics).ToList();
        var sets = read.Select(f => f.Schema).Append(here).Concat(referenced).ToList();

        // What C# names of another mod, an included mixin, a base, an extended shape, is written by its C# name: that
        // mod's type is written by this same generator, so nothing by the name exists when the attribute is read. It is
        // the one mixin or shape known by that name, or by its last part
        var mixins = sets.SelectMany(s => s.Mixins).Select(m => m.Name).Distinct().ToList();
        var shapeNames = sets.SelectMany(s => s.Shapes).Select(m => m.Name).Distinct().ToList();
        here = here with
        {
            Shapes = [.. here.Shapes.Select(shape => shape with
            {
                Includes = [.. shape.Includes.Select(include => include with { Mixin = Known(include.Mixin, mixins) })],
                Base = shape.Base is null ? null : Known(shape.Base, shapeNames),
            })],
            Extends = [.. here.Extends.Select(extend => extend with { Shape = Known(extend.Shape, shapeNames) })],
        };
        // What a referenced mod adds to a shape this build never sees is that mod's business with the server, not this one's
        referenced = [.. referenced.Select(set => set with { Extends = [.. set.Extends.Where(e => shapeNames.Contains(e.Shape) && mixins.Contains(e.Mixin))] })];
        sets = [.. read.Select(f => f.Schema), here, .. referenced];

        var types = SchemaTypes.Resolve(sets, out var problems);

        var unusable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (declaration, message) in problems)
        {
            unusable.Add(declaration);
            var hint = message.Contains("nothing here declares")
                ? ": list the Lua entry file or the shapes.json of the mod that declares it as an AdditionalFiles item of this project, or reference its C# project with an alias"
                : "";
            if (Where(read, declaration) is var (file, line) && file is not null)
                diagnostics.Add(Diagnostic.Create(SdkExportGenerator.Declaration, At(file.Source, file.Text, line), $"{System.IO.Path.GetFileName(file.Source.Path)}:{line}: {message}{hint}"));
            else
                diagnostics.Add(Diagnostic.Create(SdkExportGenerator.Declaration, Location.None, message + hint));
        }

        // A shape two sources declare: the first stays, as a type declared twice does
        var shapes = new List<ShapeSchema>();
        foreach (var file in read)
        {
            foreach (var shape in file.Schema.Shapes)
            {
                if (shapes.Any(s => s.Name == shape.Name))
                    diagnostics.Add(Diagnostic.Create(SdkExportGenerator.Declaration, At(file.Source, file.Text, shape.Line),
                        $"{System.IO.Path.GetFileName(file.Source.Path)}:{shape.Line}: The shape {shape.Name} is declared twice"));
                else if (!unusable.Contains(shape.Name))
                    shapes.Add(shape);
            }
        }

        foreach (var shape in referenced.Prepend(here).SelectMany(s => s.Shapes))
        {
            if (shapes.Any(s => s.Name == shape.Name))
                diagnostics.Add(Diagnostic.Create(SdkExportGenerator.Declaration, Location.None, $"The shape {shape.Name} is declared twice"));
            else if (!unusable.Contains(shape.Name))
                shapes.Add(shape);
        }

        var schema = new SchemaSet(
            shapes,
            // The core's structs are in reach of every field and are no type to write: each language has its own for them
            [.. types.Structs.Where(s => !unusable.Contains(s.Name) && !CoreSchema.Declares(s.Name)).OrderBy(s => s.Name, StringComparer.Ordinal)],
            [.. types.Enums.OrderBy(e => e.Name, StringComparer.Ordinal)])
        {
            Mixins = [.. types.Mixins.Where(m => !unusable.Contains(m.Name)).OrderBy(m => m.Name, StringComparer.Ordinal)],
            // Those of this project alone: what it adds to shapes travels with it
            Extends = [.. here.Extends.Where(e => types.Shape(e.Shape) is not null && types.Mixin(e.Mixin) is not null)],
        };
        return (schema, types, [.. diagnostics]);
    }

    /// <summary>
    /// A name C# wrote for another mod's declaration, marked with a question mark, as the one declaration it means: the
    /// same name, or the only one ending in it. A name that is none stays one nothing declares, and is reported as such.
    /// </summary>
    public static string Known(string written, List<string> declared)
    {
        if (!written.StartsWith("?", StringComparison.Ordinal))
            return written;

        var name = written.Substring(1);
        if (declared.Contains(name))
            return name;

        var matches = declared.Where(d => d.EndsWith("." + name, StringComparison.Ordinal)).ToList();
        return matches.Count == 1 ? matches[0] : name.Contains(".") ? name : "Unknown." + name;
    }

    /// <summary>What this project's C# declares, as one set: a struct or an enum two shapes use is declared once.</summary>
    public static SchemaSet Merge(IEnumerable<SchemaSet> sets)
    {
        var all = sets.ToList();
        return new SchemaSet(
            [.. all.SelectMany(s => s.Shapes)],
            [.. all.SelectMany(s => s.Structs).GroupBy(s => s.Name).Select(g => g.First())],
            [.. all.SelectMany(s => s.Enums).GroupBy(e => e.Name).Select(g => g.First())])
        {
            Mixins = [.. all.SelectMany(s => s.Mixins)],
            Extends = [.. all.SelectMany(s => s.Extends)],
        };
    }

    private static (File? File, int Line) Where(List<File> files, string declaration)
    {
        foreach (var file in files)
        {
            var line = file.Schema.Shapes.FirstOrDefault(s => s.Name == declaration)?.Line
                ?? file.Schema.Mixins.FirstOrDefault(s => s.Name == declaration)?.Line
                ?? file.Schema.Structs.FirstOrDefault(s => s.Name == declaration)?.Line
                ?? file.Schema.Enums.LastOrDefault(e => e.Name == declaration)?.Line;
            if (line is { } found)
                return (file, found);
        }

        return (null, 1);
    }

    private static Location At(AdditionalText file, SourceText text, int line)
    {
        var span = text.Lines[Math.Max(0, Math.Min(line, text.Lines.Count) - 1)];
        return Location.Create(file.Path, span.Span, new LinePositionSpan(new LinePosition(span.LineNumber, 0), new LinePosition(span.LineNumber, span.Span.Length)));
    }
}
