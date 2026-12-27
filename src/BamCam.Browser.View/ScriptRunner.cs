using System.ComponentModel;
using System.Reflection;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BamCam.App.Services;

/// <summary>One compile error of a script.</summary>
public sealed record ScriptProblem(
    [property: Browsable(false)] int Line,
    [property: Browsable(false)] int Column,
    [property: Browsable(false)] string Message);

/// <summary>Result of a script of the Scripts menu: stopped by the user, or an error text, or neither.</summary>
public sealed record ScriptRunResult([property: Browsable(false)] bool Stopped, [property: Browsable(false)] string? Error);

/// <summary>
/// The C# scripts in the browser. There are no assembly files to compile against, which the script classes of the
/// compiler rely on: the reference assemblies are resources, and the compiled script is loaded and called here.
/// </summary>
public static class ScriptRunner
{
    /// <summary>Not kept in the browser: with one thread nothing can stop a script that does not end.</summary>
    public static TimeSpan TimeLimit { get; set; } = TimeSpan.FromSeconds(5);

    private static readonly string[] ObjectImports = ["System", "System.Linq", "System.Collections.Generic", "BamCam.Core.Geometry", "BamCam.Core.Model"];
    private static readonly string[] MenuImports = [.. ObjectImports, "BamCam.Core.Cam", "BamCam.Core.Cad"];

    private static readonly Lazy<List<MetadataReference>> References = new(() =>
    {
        var own = typeof(ScriptRunner).Assembly;
        return own.GetManifestResourceNames().Where(n => n.StartsWith("ref/", StringComparison.Ordinal))
            .Select(n =>
            {
                using var stream = own.GetManifestResourceStream(n)!;
                return (MetadataReference)MetadataReference.CreateFromStream(stream);
            }).ToList();
    });

    private sealed record Compiled(Func<object, Task>? Run, string? Error);

    private static readonly Dictionary<(string, Type), Compiled> Cache = [];

    public static IReadOnlyList<ScriptProblem> CheckObject(string code) => Problems(Compilation(code, ObjectImports, typeof(ScriptContext)));

    public static IReadOnlyList<ScriptProblem> CheckMenuScript(string code) => Problems(Compilation(code, MenuImports, typeof(CommandScriptContext)));

    private static CSharpCompilation Compilation(string code, string[] imports, Type globals) =>
        CSharpCompilation.CreateScriptCompilation("Script" + Guid.NewGuid().ToString("N"),
            CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script)), References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, usings: imports, optimizationLevel: OptimizationLevel.Release, concurrentBuild: false),
            globalsType: globals);

    private static List<ScriptProblem> Problems(CSharpCompilation compilation) =>
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d =>
        {
            var start = d.Location.GetLineSpan().StartLinePosition;
            return new ScriptProblem(start.Line + 1, start.Character + 1, d.GetMessage());
        }).OrderBy(p => p.Line).ThenBy(p => p.Column).ToList();

    private static Compiled Compile(string code, string[] imports, Type globals)
    {
        if (Cache.TryGetValue((code, globals), out var known)) return known;
        return Cache[(code, globals)] = Make();

        Compiled Make()
        {
            var compilation = Compilation(code, imports, globals);
            var errors = Problems(compilation);
            if (errors.Count > 0)
                return new Compiled(null, Core.Localization.Tr.F("Line {0}: {1}", errors[0].Line, errors[0].Message) +
                                          (errors.Count > 1 ? Core.Localization.Tr.F(" (+{0} more)", errors.Count - 1) : ""));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            if (!result.Success) return new Compiled(null, result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error).GetMessage());
            var entry = compilation.GetEntryPoint(CancellationToken.None)!;
            var method = Assembly.Load(stream.ToArray()).GetType(entry.ContainingType.MetadataName)!
                .GetMethod(entry.MetadataName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
            // The array of a submission: the globals, and a place for the script itself.
            var run = method.CreateDelegate<Func<object?[], Task<object>>>();
            return new Compiled(context => run([context, null]), null);
        }
    }

    public static (IReadOnlyList<Path2>? Paths, string? Error) Run(string code)
    {
        var script = Compile(code, ObjectImports, typeof(ScriptContext));
        if (script.Run == null) return (null, script.Error);
        var context = new ScriptContext();
        try
        {
            var run = script.Run(context);
            if (run.IsFaulted) return (null, run.Exception.InnerException?.Message ?? run.Exception.Message);
            return (context.Paths, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public static async Task<ScriptRunResult> RunMenuScript(string code, CommandScriptContext context, CancellationToken cancel)
    {
        var script = Compile(code, MenuImports, typeof(CommandScriptContext));
        if (script.Run == null) return new ScriptRunResult(false, script.Error);
        var stopped = new TaskCompletionSource();
        await using var registration = cancel.Register(() => stopped.TrySetResult());
        try
        {
            var run = script.Run(context);
            if (await Task.WhenAny(run, stopped.Task) == stopped.Task) return new ScriptRunResult(true, null);
            await run;
            return new ScriptRunResult(false, null);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return new ScriptRunResult(true, null);
        }
        catch (Exception ex)
        {
            return new ScriptRunResult(false, ex.Message);
        }
    }
}
