using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis.CSharp;

namespace SharpAssert;

public class SharpLambdaRewriteTask : Microsoft.Build.Utilities.Task
{
    [Required]
    public ITaskItem[] Sources { get; set; } = Array.Empty<ITaskItem>();

    [Required]
    public string ProjectDir { get; set; } = string.Empty;

    [Required]
    public string IntermediateDir { get; set; } = string.Empty;
    public string OutputDir { get; set; } = string.Empty;
    public string DefineConstants { get; set; } = string.Empty;

    [Output]
    public ITaskItem[] GeneratedFiles { get; set; } = [];

    [Output]
    public ITaskItem[] ProcessedSourceFiles { get; set; } = [];

    public override bool Execute()
    {
        try
        {
            return ExecuteInternal();
        }
        catch (Exception ex)
        {
            HandleExecutionError(ex);
            return true;
        }
    }

    bool ExecuteInternal()
    {
        Log.LogMessage(MessageImportance.Normal, $"SharpAssert: Rewriting {Sources.Length} source files");

        LogDiagnostics($"Project directory: {ProjectDir}");
        LogDiagnostics($"Output directory: {OutputDir}");

        EnsureDirectoryExists(OutputDir);

        var options = new RewriteOptions { GlobalUsings = ReadGlobalUsings(), ParseOptions = CreateParseOptions() };
        var outputPaths = new string?[Sources.Length];
        Parallel.For(0, Sources.Length, i => outputPaths[i] = ProcessSourceFile(Sources[i].ItemSpec, options));

        var rewritten = Sources.Zip(outputPaths, (source, output) => (source, output))
            .Where(each => each.output is not null)
            .ToArray();
        ProcessedSourceFiles = rewritten.Select(each => each.source).ToArray();
        GeneratedFiles = rewritten.Select(each => (ITaskItem)new Microsoft.Build.Utilities.TaskItem(each.output)).ToArray();

        Log.LogMessage(MessageImportance.Normal, $"SharpAssert: Processed {ProcessedSourceFiles.Length} files with rewrites");

        return true;
    }

    void HandleExecutionError(Exception ex)
    {
        Log.LogError($"SharpAssert rewriter failed: {ex.Message}");
        LogDiagnostics($"Exception details: {ex}");

        Log.LogWarning("SharpAssert: Falling back to original Assert behavior due to rewriter error");
        FallbackToOriginalFiles();
    }

    static void EnsureDirectoryExists(string directory)
    {
        if (!Directory.Exists(directory))
            Directory.CreateDirectory(directory);
    }

    static bool ContainsAssertCalls(string sourceContent) => sourceContent.Contains("Assert(");

    static void WriteOutputFile(string outputPath, string content)
    {
        if (HasContent(outputPath, content))
            return;

        EnsureDirectoryExists(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(outputPath, content);
    }

    static bool HasContent(string path, string content) =>
        File.Exists(path) && File.ReadAllText(path) == content;

    string GetOutputPath(string sourcePath)
    {
        var relativePath = Path.GetRelativePath(ProjectDir, sourcePath);
        return Path.Combine(OutputDir, relativePath + ".sharp.g.cs");
    }

    void FallbackToOriginalFiles()
    {
        foreach (var sourceItem in Sources)
        {
            try
            {
                var sourcePath = sourceItem.ItemSpec;
                var sourceContent = File.ReadAllText(sourcePath);
                WriteOutputFile(GetOutputPath(sourcePath), sourceContent);
            }
            catch
            {
                // ignored
            }
        }
    }

    string? ReadGlobalUsings()
    {
        var directory = Path.IsPathRooted(IntermediateDir)
            ? IntermediateDir
            : Path.Combine(ProjectDir, IntermediateDir);
        if (!Directory.Exists(directory))
            return null;

        var path = Directory.EnumerateFiles(directory, "*.GlobalUsings.g.cs").FirstOrDefault();
        return path is null ? null : File.ReadAllText(path);
    }

    CSharpParseOptions CreateParseOptions() =>
        CSharpParseOptions.Default.WithPreprocessorSymbols(
            DefineConstants.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries));

    string? ProcessSourceFile(string sourcePath, RewriteOptions options)
    {
        try
        {
            return RewriteSourceFile(sourcePath, options);
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Failed to process {sourcePath}: {ex.Message}");
            LogDiagnostics($"Processing error for {sourcePath}: {ex}");
            return null;
        }
    }

    string? RewriteSourceFile(string sourcePath, RewriteOptions options)
    {
        var relativePath = Path.GetRelativePath(ProjectDir, sourcePath);
        LogDiagnostics($"Processing: {relativePath}");

        if (IsGeneratedByFileName(sourcePath))
            return Skip($"Skipping generated file: {relativePath}");

        var sourceContent = File.ReadAllText(sourcePath);
        if (!ContainsAssertCalls(sourceContent))
            return Skip($"No Assert calls found, skipping: {relativePath}");

        if (IsGeneratedByContent(sourceContent))
            return Skip($"Skipping generated file: {relativePath}");

        var rewrittenContent = SharpAssertRewriter.Rewrite(sourceContent, Path.GetFullPath(sourcePath), options);
        if (rewrittenContent == sourceContent)
            return Skip($"No Assert calls found, skipping: {relativePath}");

        LogDiagnostics($"Rewrote Assert calls: {relativePath}");

        var outputPath = GetOutputPath(sourcePath);
        WriteOutputFile(outputPath, rewrittenContent);
        return outputPath;
    }

    string? Skip(string reason)
    {
        LogDiagnostics(reason);
        return null;
    }

    static bool IsGeneratedByFileName(string filePath)
    {
        var fileName = Path.GetFileName(filePath);

        return IsCommonGeneratedFile(fileName) || HasGeneratedFilePattern(fileName);
    }

    static bool IsCommonGeneratedFile(string fileName) =>
        fileName.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase) ||
        fileName.EndsWith(".AssemblyAttributes.cs", StringComparison.OrdinalIgnoreCase) ||
        fileName.EndsWith(".GlobalUsings.g.cs", StringComparison.OrdinalIgnoreCase) ||
        fileName.Contains("Microsoft.NET.Test.Sdk.Program.cs");

    static bool HasGeneratedFilePattern(string fileName) =>
        fileName.Contains(".g.cs") ||
        fileName.Contains(".designer.") ||
        fileName.Contains(".generated.");

    static bool IsGeneratedByContent(string content) =>
        content.Contains("<auto-generated") ||
        content.Contains("// <auto-generated>") ||
        (content.Contains("#pragma warning disable") && content.Contains("generated"));

    void LogDiagnostics(string message) =>
        Log.LogMessage(MessageImportance.Low, $"SharpAssert: {message}");
}
