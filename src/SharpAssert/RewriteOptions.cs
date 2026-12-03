using Microsoft.CodeAnalysis.CSharp;

namespace SharpAssert;

public sealed record RewriteOptions
{
    public string? GlobalUsings { get; init; }
    public CSharpParseOptions ParseOptions { get; init; } = CSharpParseOptions.Default;
}
