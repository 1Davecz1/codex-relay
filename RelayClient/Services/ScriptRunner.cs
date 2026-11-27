using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Scripting;

namespace RelayClient.Services;

public record SnippetResult(string Output, int ExitCode, bool TimedOut);

// "Run Snippet" in the Code Sandbox. The code runs in a second RelayClient process, so a crash or an
// endless loop can't take the app down. It is NOT a security sandbox: the code has the user's permissions.
public static class ScriptRunner
{
    public const string ChildSwitch = "--run-snippet";
    private const int MaxOutput = 60_000;

    private static readonly string[] Imports =
    {
        "System", "System.IO", "System.Linq", "System.Text", "System.Collections.Generic", "System.Threading", "System.Threading.Tasks",
    };

    // ---- in the app -----------------------------------------------------------------------------

    public static async Task<SnippetResult> RunAsync(string code, TimeSpan timeout)
    {
        string folder = Path.Combine(Path.GetTempPath(), "RelayClientSnippet_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "snippet.cs");
            await File.WriteAllTextAsync(file, code);

            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "RelayClient.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = folder,
            };
            start.ArgumentList.Add(ChildSwitch);
            start.ArgumentList.Add(file);
            start.Environment.Remove("RELAY_KEY");

            using var process = Process.Start(start) ?? throw new InvalidOperationException("The snippet process didn't start.");
            var output = new StringBuilder();
            Task reading = Task.WhenAll(Collect(process.StandardOutput, output), Collect(process.StandardError, output));

            bool timedOut = false;
            using (var limit = new CancellationTokenSource(timeout))
            {
                try { await process.WaitForExitAsync(limit.Token); }
                catch (OperationCanceledException)
                {
                    timedOut = true;
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }
            }
            await Task.WhenAny(reading, Task.Delay(2000)); // a program the snippet started may keep the pipe open
            string text;
            lock (output) text = output.ToString().TrimEnd();
            return new SnippetResult(text, process.ExitCode, timedOut);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* still in use: Windows cleans temp */ }
        }
    }

    // Reads everything (so the child never blocks on a full pipe) but keeps only the first part.
    private static async Task Collect(StreamReader reader, StringBuilder into)
    {
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
        {
            lock (into)
            {
                if (into.Length >= MaxOutput) continue;
                into.Append(buffer, 0, Math.Min(read, MaxOutput - into.Length));
                if (into.Length >= MaxOutput) into.AppendLine().Append("… output cut off …");
            }
        }
    }

    // ---- in the child process (no window) -------------------------------------------------------

    public static int RunChild(string file)
    {
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        var error = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(output);
        Console.SetError(error);
        Console.SetIn(TextReader.Null); // nobody can type: ReadLine returns null
        try
        {
            string code = File.ReadAllText(file);
            return HasMainMethod(code) ? RunProgram(code) : RunScript(code).GetAwaiter().GetResult();
        }
        catch (CompilationErrorException ex)
        {
            foreach (var d in ex.Diagnostics) Console.Error.WriteLine("Compile error: " + d);
            return 1;
        }
        catch (Exception ex)
        {
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            Console.Error.WriteLine($"Unhandled {cause.GetType().Name}: {cause.Message}");
            return 2;
        }
    }

    private static bool HasMainMethod(string code) =>
        CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Any(m => m.Identifier.Text == "Main" && m.Modifiers.Any(SyntaxKind.StaticKeyword) && m.Parent is TypeDeclarationSyntax);

    private static List<MetadataReference> References() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is var name && (name.StartsWith("System.") || name is "mscorlib.dll" or "netstandard.dll" or "Microsoft.CSharp.dll"))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();

    // Statements and expressions without a Main method.
    private static async Task<int> RunScript(string code)
    {
        var options = ScriptOptions.Default.WithReferences(References()).WithImports(Imports);
        var state = await CSharpScript.RunAsync(code, options);
        if (state.ReturnValue != null) Console.WriteLine("=> " + state.ReturnValue);
        return 0;
    }

    // A complete program: compiled in memory, then its Main is called.
    private static int RunProgram(string code)
    {
        var usings = string.Concat(Imports.Select(i => $"global using {i};\n"));
        var compilation = CSharpCompilation.Create("Snippet",
            new[] { CSharpSyntaxTree.ParseText(code), CSharpSyntaxTree.ParseText(usings) },
            References(), new CSharpCompilationOptions(OutputKind.ConsoleApplication));
        using var memory = new MemoryStream();
        var emitted = compilation.Emit(memory);
        if (!emitted.Success)
        {
            foreach (var d in emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) Console.Error.WriteLine("Compile error: " + d);
            return 1;
        }
        var main = Assembly.Load(memory.ToArray()).EntryPoint!;
        object? result = main.Invoke(null, main.GetParameters().Length == 0 ? null : new object[] { Array.Empty<string>() });
        return result is int exit ? exit : 0;
    }
}
