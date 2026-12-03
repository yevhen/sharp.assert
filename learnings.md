# SharpAssert Development Learnings

This document is organized by topic to consolidate key learnings about the project's architecture, implementation, and testing.

## Project & Solution Structure

- **Namespaces:** The main library code resides in the `SharpAssert` namespace, but the public `Sharp.Assert` API is exposed in the global scope for ease of use. The custom `SharpAssertionException` lives within the `SharpAssert` namespace.
- **Test Project:** The test project (`SharpAssert.Tests`) should share the same `RootNamespace` as the main project (`SharpAssert`) but exist in its own separate physical namespace to mirror the structure of the code under test.
- **File Organization:**
    - `/SharpAssert/Sharp.cs`: Public API entry point.
    - `/SharpAssert/SharpAssertionException.cs`: Custom exception.
    - `/SharpAssert/SharpInternal.cs`: Internal API for rewriter targets.
    - `/SharpAssert/ExpressionAnalyzer.cs`: Core expression tree visitor.
    - `/SharpAssert.Tests/`: Contains all test fixtures.
- **Build Configuration:**
    - The project targets `net9.0` to leverage modern C# language features.
    - Careful attention is needed for compatibility with features like file-scoped namespaces and implicit usings when working with the rewriter.

## Runtime: Expression Tree Analysis

- **Single Evaluation Principle:** `ExpressionAnalyzer` uses a per-assertion dictionary of evaluated expression values; do not share expression caches across assertions because expression trees capture local values and concurrent writes corrupt a normal dictionary.
- **Parallel Assertion Benchmark:** Release comparison benchmarks under .NET 10 roll-forward show that a rewritten successful numeric comparison dropped from ~5,073 ns and 3,864 B to ~10 ns and 0 B with direct operand evaluation and lazy failure-only expression metadata; repeat on the target .NET 9 runtime.
- **Fast Comparison Rewriting:** Only rewrite built-in primitive comparisons without a message or constant-folded result; capture each operand once, preserve the real operator, and defer `ExprNode` construction until failure. Keep the expression-tree route for all other cases.
- **Eager AND Benchmark:** On .NET 10.0.9, the final Release logical success benchmark changed from 67 ns/424 B to 65 ns/424 B; primitive comparison stayed at 9 ns/0 B. Benchmark builds used `GenerateDocumentationFile=false` because of the separate CS1591 defect.
- **Boolean Identifier Fast Path:** A rewritten `Assert(actual)` where `actual` is a bool variable needs only its value and name, not an expression tree; Release success dropped from ~2,813 ns/2,096 B to ~4 ns/0 B on .NET 10 roll-forward.
- **Failure-Only Metadata:** Built-in comparisons with a message, bool properties, argumentless non-LINQ methods, single-argument instance calls (including `Contains`), and typed `Expectation` expressions can skip expression-tree construction; retain the old path for logical operations and static/multi-argument calls until their operand snapshots cover every diagnostic.
- **Failure Snapshot Semantics:** When analyzing a method call, capture receiver and argument values during the first invocation and pass the same per-assertion cache to LINQ/SequenceEqual formatters; otherwise formatting re-runs side-effectful arguments. `&&` and `||` keep C# short-circuit evaluation; only reached checks run.
- **Array SequenceEqual Capture:** `array.SequenceEqual(...)` can bind to `MemoryExtensions.SequenceEqual(ReadOnlySpan<T>, ...)`; capture the array expressions before the implicit span conversion and build sequence diagnostics from those arrays to avoid invoking argument factories twice.
- **Captured Boolean Analysis:** Wrap typed subexpressions with a per-assertion `Record` call, strip the wrappers and seed the analyzer cache only on failure; this keeps operand order and defers expression-tree construction. Exclude ref-like operands, value-type receivers, constant-folded and custom comparisons until their semantics are verified.
- **Implicit Using Symbols:** The per-file rewriter misses SDK-generated `global using` directives unless the MSBuild task supplies the project's `.GlobalUsings.g.cs`; missing `System` caused delegate calls to remain on the old path.
- **Local Functions:** Expression trees cannot reference local functions; rewrite bool assertions containing them to direct boolean validation instead of a captured expression tree.
- **All Diagnostic Trade-off:** `Enumerable.All` stops at the first false item, so a no-replay diagnostic can show only that item; pass the original predicate through a recording wrapper and render the recorded item without re-enumerating or invoking the predicate again.
- **Any Failure Preview:** Failed `Enumerable.Any(predicate)` visits every item; record a bounded preview during that traversal so diagnostics do not enumerate the source again. Failed `Enumerable.Any()` needs only the empty-collection message.
- **Non-Replayable Collections:** On `Contains`/`SequenceEqual` failures, inspect arrays, strings, and exact `List<T>` instances only; for a custom `IEnumerable`, omit the preview or diff rather than enumerate user code again.
- **Enumerable Binding:** `typeof(Enumerable).Assembly` alone does not let the isolated Roslyn compilation bind `Enumerable.All`; add the runtime `System.Runtime.dll` reference to resolve `IEnumerable<T>` and detect the actual LINQ method.
- **Expression Tree Limitations:** Expression trees cannot contain local functions or C# pattern matching. Use executable boolean code for those assertion shapes.
- **Native Patterns:** Evaluate root property patterns with a typed delegate and report only the source and input type; object formatting can read properties again. Keep variable-binding and composed patterns in direct boolean code to retain C# scope and native matching semantics.
- **Binary Comparisons (`==`, `!=`, `>`, etc.):**
    - These are analyzed to extract the final values of the left and right operands for inclusion in the failure message.
    - A `BinaryOp` enum is used to represent all C# comparison operators.
- **Logical Operators (`&&`, `||`, `!`):**
    - These require special handling separate from binary comparisons.
    - `&&` maps to `ExpressionType.AndAlso`, `||` to `ExpressionType.OrElse`, and `!` to `ExpressionType.Not`.
    - **Evaluation:** Assertion `&&` and `||` keep native short-circuit evaluation. Capture the original operators and stop analysis before a skipped branch; its capture slots have no values. Do not change operators inside user predicates.
    - **Other Routes:** Keep the original operators in async, dynamic, local-function, and pattern assertions too; these routes do not all use the expression analyzer.
    - **Negation:** Use the analyzed operand result for `!`; a second value evaluation repeats calls and can change the assertion result.
    - The `!` operator is a `UnaryExpression` and requires its own handling path.

## Runtime: Diagnostics & Formatting

- Inline exception reads need a context-aware capture call before fast-path argument evaluation. Pass the action directly and validate captured results without reading properties; extra source lambdas hide `out var`. Keep user lambdas and type syntax unchanged. Do not catch arbitrary InvalidOperationException.
- Bind `Throws<T>(...).Message` or its `ExceptionResult<T>` with `is var` inside one assertion for related exception checks. The action runs once; single-use delegate and result variables are not required.

- **Standard Failure Message:** The exception format is inspired by pytest: `Assertion failed: {expr} at {file}:{line}`.
- **Binary Comparison Message:** For failed binary comparisons, the message is augmented with the evaluated operands:
  Left: {value}
  Right: {value}
- **Logical Operator Message:** Show the decisive AND condition or successful OR branch. Failed OR groups show both failed alternatives; true AND groups remain visible under negation. Do not render repeated expression prefixes or binary-tree labels.
- **Complete Message Tests:** `AssertRendersExactly` ignores indentation. `CompoundFailureMessageFixture` checks the complete public exception message, including indentation, long chains, mixed groups, and negation.
- **Enum Operand Metadata:** C# lowers enum equality to numeric operands. Rebuild diagnostic enum values with `Enum.ToObject` from the existing values, including nullable and unsigned values; keep the boolean result based on the original operands. The rewriter marks explicit numeric casts with `ExprNode.IsExplicitNumericConversion`, including aliases and checked/nullable casts, without changing the constructor signature.
- **Readability:** Private helper methods are used extensively to keep the formatting logic clean and maintainable.

## MSBuild Source Rewriter

- **Constant operands in generic helpers:** `AssertComparison<TLeft, TRight>` and `session.Record<T>` give a literal its natural type (`int`), so `ulong == 5` in the generated lambda is ambiguous (CS0034). Cast a constant operand to its `ConvertedType` at the comparison; keep the recorded value unchanged for diagnostics.

- **Preprocessor symbols:** Parse each source with `$(DefineConstants)` as preprocessor symbols; without them an `Assert` inside `#if DEBUG` or `#if NET9_0_OR_GREATER` is disabled text and stays unrewritten. The SDK adds the implicit framework symbols after `PrepareForBuild`, so they are in `$(DefineConstants)` before `CoreCompile`. Split on `;`, `,` and space, as the `Csc` task does.
- **LangVersion has no effect on rewriting:** Roslyn 4.8 knows C# 12 at most, and the parse tree and binding that the rewriter uses do not change with the language version, so the task does not use it.
- **Task tests:** `SharpLambdaRewriteTaskFixture` runs the task in a temporary project folder with a silent `IBuildEngine` stub; the test project already references the MSBuild packages.

- **Core Technology:** The rewriter is implemented using Roslyn's `CSharpSyntaxRewriter` to perform AST transformation.
- **Invocation Detection:** Simple and fast identifier matching (`identifier.Identifier.ValueText == "Assert"`) is sufficient to find `Sharp.Assert` calls, avoiding the need for a full semantic model resolution in many cases.
- **Lambda Creation:** `SyntaxFactory.ParenthesizedLambdaExpression()` is used to wrap the user's expression into a lambda (`() => ...`). The factory produces compact but functionally correct code.
- **Async Prevention:** The rewriter detects `await` expressions (`.DescendantNodes().OfType<AwaitExpressionSyntax>().Any()`) and skips rewriting them to avoid generating invalid expression trees.
- **MSBuild Integration:**
    - The rewrite task is injected `BeforeTargets="CoreCompile"` to ensure it runs before the compiler.
    - The output is written to a standard pattern: `$(IntermediateOutputPath)SharpRewritten\**\*.sharp.g.cs`.
- **Graceful Fallback:** This is a critical principle. The MSBuild task is designed to fail gracefully. If the rewriter encounters an error, it copies the original source file, ensuring that a rewriter bug **does not break the user's build**.
- **Overload Gotcha:** Because the rewriter builds a semantic model per-file (single syntax tree), adding overloads to `Sharp.Assert(...)` can make binding ambiguous for expressions that reference symbols from other files and cause those calls to stop rewriting; prefer a distinct entry point name (e.g., `AssertThat`) for non-bool asserts.
- **Single Assert Alternative:** A single `Assert(AssertValue ...)` entry point avoids overload ambiguity; the rewriter can always rewrite to `SharpInternal.AssertValue(Expression<Func<AssertValue>> ...)` and route at runtime based on which `op_Implicit` conversion the expression tree uses.
- **Conversion Gotchas:** C# forbids user-defined conversions to/from interfaces (so `AssertValue` cannot convert from `IExpectation`), and only allows one user-defined conversion in a chain (so types with `implicit operator bool` may need a direct conversion to `AssertValue` unless they inherit `Expectation`).
- **Avoid bool Conversions on Expectations:** Keeping `Throws<T>` results purely as `Expectation` (no `implicit operator bool`) keeps `!Throws(...)` and composition (`.Not()/.And()/.Or()`) on the expectation path without ExpressionAnalyzer special casing.
- **ExprNode for Method Calls:** For invocation expressions, capturing the receiver (e.g., as `ExprNode.Left`) in addition to arguments enables expectation composition to label operands (receiver vs argument) accurately.
- **Expectation Operators:** Supporting `&`/`|` for `Expectation` composition requires ExprNode generation for `&`/`|` and composition evaluators that understand `ExprNode.Left`/`Right`.
- **Async Rewrite Discrimination:** `Assert(await ...)` must still rewrite to `SharpInternal.AssertAsync` for awaited booleans, but `Assert(await ThrowsAsync(...))` must NOT be rewritten (expression trees can't contain await and `AssertAsync` expects `Task<bool>`); discriminating by awaiting `Task<bool>`/`ValueTask<bool>` keeps both working.
- **Expectation Ergonomics:** Prefer extension methods that construct expectations (e.g., `4.IsEven()`) and suffix expectation types with `Expectation` for clean call sites.
- **Two Construction Styles:** Provide both `using static` factories (great for unary: `Assert(IsEven(4))`) and extension methods (great for binary/parameterized: `Assert(actual.IsEquivalentTo(expected))`).
- **Record Inheritance Gotcha:** `record` types can only inherit from `object` or another `record`, so `ExceptionResult<T>` cannot be a record if it must inherit the `Expectation` base class.
- **Source Trivia:** Prepend file directives without replacing the source header. Map the suffix after each assertion to its original end line, not `#line default`, and start directives on a new line even for inline statements.
- **Compile Probes:** Copy `@(ReferencePath)` into test output `CompilationReferences` for Roslyn tests; runtime TPA assemblies can produce CS1701 under .NET 9 to .NET 10 roll-forward.
- **Line Directive Implementation:** 
    - Use `SyntaxFactory.PreprocessingMessage()` instead of `SyntaxFactory.LineDirectiveTrivia()` for proper formatting of #line directives
    - Only add #line directives when actual rewrites occur to preserve unchanged files
    - Track rewrite state with `HasRewrites` property to conditionally add file-level #line directive
    - #line directives enable proper stack traces and debugging in original source files
- **Line Number Tracking (Phase 4):**
    - `GetLineSpan(node.Span).StartLinePosition.Line + 1` correctly extracts line numbers from syntax nodes
    - Multi-line expressions correctly use the start line of the Assert call for line mapping
    - Line numbers flow through the entire rewriting pipeline via the 4th parameter to SharpInternal.Assert
    - #line directives around rewritten Assert calls ensure accurate debugging and stack traces

## API Design & Dependencies

- `ExceptionResult<T>` needs only `operator T`: C# then permits a base reference conversion, while a second `operator Exception` makes `T = Exception` ambiguous (CS0457).
- NUnit appends an exception's public `Result` property with `ToString()`; bound the top-level result summary, not the structured graph or primary message.
- `scripts/test-nunit-output.sh` checks an intentional failure outside the solution with NUnit 4.6.1 and adapter 6.3.0; a nonzero test exit alone is not enough to prove diagnostics.

- DateTimeOffset equivalency needs a native `==` comparer: the dependency's built-in comparer compares local clock values and ignores sub-millisecond differences. Put explicit custom comparers before the default so `EqualsExact` can compare offsets.
- Unordered equivalency must not use the dependency's `IgnoreCollectionOrder` matching: it keys items by settable simple properties only, so get-only objects all get the type name as key and only the first pair is compared. Pair items by full deep comparison instead.
- Awaited binary comparisons receive boxed operands: `Equals` and `Comparer.Default` treat a boxed `long` and `int` as different types. Compare two numbers (including `char`) as `decimal`, or as `double` when one is `float`/`double`; `dynamic` operators fail for `ulong` with `int` and the binder error became a silent false. Keep `Equals` for other values to match the synchronous path, where `==` on a class with its own `Equals` passes.

- Nullable equivalency selectors use generic overloads. The legacy non-generic signatures use nullable-oblivious annotations: `Expression<Func<T, object?>>` would cause CS8620 for existing `Expression<Func<T, object>>` variables. Keep nullable warnings enabled and test both forms. For a generic selector, unwrap only conversion nodes; a unary operation such as `-item.Id` is not a member selector.

- CompareNETObjects 4.84.0 uses System.Drawing.Common 8 for FontComparer; NuGet selects that dependency on Linux too and can replace a consumer's System.Drawing.Common 6. Use SharpAssert.CompareNETObjects 4.84.0-sharpassert.1, built from upstream v4.84 without font comparison. Publish the fork package before a SharpAssert release.
- ComparisonDependencyFixture checks assembly references and retained dictionary, DateOnly, TimeOnly, and DataTable comparison. Check packed NuGet dependencies too; assembly checks alone do not prove the restore graph.

- **Public API:** The user-facing API is minimal, relying on `[CallerArgumentExpression]`, `[CallerFilePath]`, and `[CallerLineNumber]` to capture the assertion context automatically. These attributes work seamlessly in .NET 9.0.
- **Dependencies:** `FluentAssertions` is used within the test suite (`SharpAssert.Tests`) for creating readable and maintainable test assertions.

## Testing Strategy

- **Unit Tests:** The core rewriter functionality is tested using "golden file" tests, comparing the output of the rewriter against a known-good rewritten source file.
- **Integration Tests:** End-to-end tests are run on a sample project where `EnableSharpLambdaRewrite` is set to `true`, verifying that the entire process (rewrite -> compile -> run -> fail) works as expected.
- **MSBuild Task Testing:** Direct unit testing of SharpLambdaRewriteTask provides fast, comprehensive coverage without MSBuild complexity. Key insights:
  - MSBuild tasks require a `BuildEngine` to log messages - use MockBuildEngine in tests
  - Test the task directly by setting properties and calling Execute() 
  - Verify file processing, error handling, and configuration properties
  - Use temp directories for isolated file operations in tests
- **MSBuild Task Enhancement (Phase 3):** Key improvements for production-ready MSBuild tasks:
  - Add [Output] properties for MSBuild to track generated files
  - Implement comprehensive generated file detection (AssemblyInfo.cs, GlobalUsings.g.cs, .designer., etc.)
  - Use MessageImportance.Low for diagnostic messages to respect MSBuild verbosity levels
  - Maintain backward compatibility - existing tests expect files without Assert calls to be skipped entirely
  - Provide detailed file mapping diagnostics for troubleshooting rewriter issues
- **Fixtures:** Test fixtures are organized by functionality (e.g., `AssertionFixture`, `ExpressionAnalysisFixture`, `RewriterFixture`, `SharpLambdaRewriteTaskFixture`).

## MSBuild Integration Testing Innovation

- **No Inputs/Outputs on the rewrite target:** a skipped target does not run the task, so `Compile` keeps the original sources while `CoreCompile` can still run. Keep the target always on; the task writes a generated file only when its content changes, so `CoreCompile` stays up to date. `scripts/test-incremental-rewrite.sh` checks both.
- **Script checks on macOS:** `/usr/bin/env bash` is bash 3.2 there; a failed `[[ ... ]]` does not stop a `set -e` script, and `! command` never stops one in any bash. Use `if ...; then exit 1; fi`. `scripts/test-nunit-output.sh` still has such checks.

- **`ReferenceOutputAssembly="false"` Pattern:** Critical for MSBuild task testing - include rewriter project in build order without assembly reference pollution
- **Direct `.targets` Import Strategy:** Import `.targets` file directly instead of via NuGet package for true integration testing without packaging overhead
- **`SharpAssertRewriterPath` Override:** Custom property to point to local development build instead of packaged tools directory (`$(MSBuildThisFileDirectory)..\SharpAssert.Rewriter\bin\$(Configuration)\net9.0\`)
- **MSBuild Task Assembly Loading:** Tasks loaded via `AssemblyFile` in UsingTask are cached by MSBuild process - recompiling rewriter doesn't reload task without MSBuild restart
- **Generated File Directory Pattern:** `$(IntermediateOutputPath)SharpRewritten\` provides predictable output location separate from source files
- **Design-Time Build Exclusion:** Critical to exclude rewriter during `$(DesignTimeBuild)` and `$(BuildingForLiveUnitTesting)` to preserve IDE experience
- **File Pattern Exclusion Logic:** Complex but necessary exclusion patterns for generated files: `Microsoft.NET.Test.Sdk.Program.cs`, `*.AssemblyInfo.cs`, `*.GlobalUsings.g.cs`

## Package Testing Isolation Techniques

- **Stable Pack Warning:** Bo approved permanent suppression of NU5104 in `SharpAssert.Runtime.csproj` for the known `SharpAssert.CompareNETObjects 4.84.0-sharpassert.1` dependency; keep all other package warnings enabled.
- **Release Publishing:** A `v*` tag triggers `.github/workflows/publish.yml` to publish both NuGet packages with trusted publishing and create a GitHub release. Keep shared version and release notes in `Directory.Build.props`.
- **CI Package Version:** `scripts/publish-local.sh` creates `1.0.0-local`; pass `SharpAssertPackageVersion=1.0.0-local` to isolated restore and build. Release validation must instead pack and test the exact release version.
- **Package Test Version:** Use `$(Version)` for normal restore and `SharpAssertPackageVersion=1.0.0-local` for the local feed; an unavailable `1.0.0-local` can resolve to public 1.0.0 and pull PowerAssert with vulnerable .NET Core 1.1 packages. Treat NU1603 and transitive audit warnings as errors.

- **Source Mapping:** Match only `SharpAssert` and `SharpAssert.Runtime` to the local feed. A `SharpAssert*` pattern also captures the published `SharpAssert.CompareNETObjects` dependency and breaks isolated restore with NU1101.
- **Separate Solution Files:** Main solution (`SharpAssert.sln`) vs package testing (`SharpAssert.PackageTesting.sln`) prevents dev workflow contamination
- **NuGet Source Mapping:** `packageSourceMapping` in `nuget.package-tests.config` ensures SharpAssert packages only come from local feed, preventing version conflicts
- **Package Cache Isolation:** Use `--packages ./test-packages` for isolated cache that doesn't pollute global NuGet cache
- **File Linking with MSBuild:** `<Compile Include="..\SharpAssert.IntegrationTests\**\*.cs" Link="..."/>` shares test files without duplication
- **Wildcard Version References:** `Version="1.0.0-dev*"` allows testing against latest local builds without hardcoding timestamps
- **Config File Isolation:** Separate `nuget.package-tests.config` with `<clear/>` prevents interference from user/machine level configs
- **PR Validation Format Check:** Run `dotnet format whitespace` and `dotnet format style` on `SharpAssert.sln`. Full `dotnet format` runs analyzers on the original test sources, which the build does not compile, so it reports NUnit analyzer changes that the build never shows.
- **Fork Pull Requests:** Workflows from forks get no secrets, no OIDC token and a read-only `GITHUB_TOKEN`. `claude-review` fails on them, and `dorny/test-reporter` must run only for same-repository pull requests.
- **Local Culture:** On a macOS machine with a non-US region, `EquivalencyFixture.Should_use_culture_invariant_formatting_for_dates` fails on `main` because the equivalency diff formats dates with the current culture. Linux CI does not show it; use `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` to reproduce the CI result.

## Package Architecture & Structure

- **Conditional Project/Package References:** Use `Condition="Exists('..\SharpAssert.Runtime\SharpAssert.csproj')"` to enable local development with ProjectReference while maintaining PackageReference for NuGet packaging
- **Dependency Order in Packaging:** When packages depend on each other, pack dependencies first then reference local feed: `--source local-feed --source https://api.nuget.org/v3/index.json`
- **Single Package Strategy:** Users prefer installing one main package (e.g., "SharpAssert") with transitive dependencies (e.g., "SharpAssert.Runtime") rather than multiple packages
- **Wildcard Version Matching:** `Version="1.0.0-dev*"` enables flexible local development while maintaining precise version control in production

## Development Process & Workflow Insights

- `dotnet format analyzers SharpAssert.sln --verify-no-changes --no-restore --severity warn` reports existing NUnit2007/NUnit2009 warnings at `AssertDiscriminationFixture.cs:23` for its intentional NUnit discrimination probe. Track that probe separately; do not suppress these warnings for other tests.

- Collection quantifier APIs need XML documentation in Release builds. Document record parameters and inherited overrides too; adding type documentation can expose further CS1591 warnings on overrides.
- On macOS, an in-place `dotnet-install` host replacement caused SIGKILL despite a valid disk signature. An atomic replacement with identical signed bytes on a fresh inode restored execution.

- **Multi-Layer Testing Strategy Benefits:** Unit (fast dev) → Integration (MSBuild behavior) → Package (real-world usage) → CI (clean environment)
- **Timestamp-Based Dev Versions:** `1.0.0-dev20250812155111` pattern enables rapid iteration without version conflicts
- **Cache Management Critical:** NuGet cache pollution is a major source of "works on my machine" issues - isolated caches prevent false positives
- **MSBuild vs Package Testing Trade-offs:** Integration tests faster but miss packaging issues; package tests slower but catch real deployment problems
- **Script-Based Automation:** `./dev-test.sh` (fast dev cycle) vs `./test-local.sh` (full validation) provides appropriate tool for each workflow stage

## Technical Gotchas & Problems Solved

- **MSBuild Property Evaluation Order:** Properties must be defined before UsingTask - `SharpAssertRewriterPath` must have default before being used in AssemblyFile
- **NuGet Package Source Precedence:** Without source mapping, higher priority sources can override local packages even with version wildcards
- **Project.Assets.Json Staleness:** Incremental MSBuild restore doesn't always detect new packages with same version pattern - requires `--force-evaluate`
- **Assembly Loading Context:** MSBuild tasks run in separate AppDomain - assembly conflicts between task dependencies and target project dependencies
- **Generated File Cleanup:** `dotnet clean` doesn't automatically remove custom output directories - requires explicit `<RemoveDir>` target with `BeforeTargets="Clean"`
- **MSBuild Incremental Builds:** Custom targets without `Inputs`/`Outputs` attributes run on every build - proper tracking requires moving ItemGroups outside target scope for evaluation
- **Cross-Platform Path Handling:** MSBuild path handling differences between Windows/Unix require careful attention to separators and absolute vs relative paths
- **Package Source Discovery:** NuGet source discovery during package testing can fail silently if local feed structure is incorrect - verify with `--verbosity detailed`
- **DateTime Culture-Dependent Formatting:** DateTime.ToString() produces different output across platforms (macOS: "1/1/2023", Linux: "01/01/2023 00:00:00") - use `dt.ToString("M/d/yyyy", CultureInfo.InvariantCulture)` for consistent cross-platform formatting in error messages
- **DynamicInvoke Cross-Platform Issues:** Using `Expression.Lambda(expression).Compile().DynamicInvoke()` can fail on CI/certain runtimes with `NotSupportedException: Specified method is not supported` - use strongly-typed `Expression.Lambda<Func<object>>(Expression.Convert(expression, typeof(object))).Compile()()` for direct invocation without reflection
- **Expression.Compile InvalidProgramException:** Expression compilation can emit invalid IL on some runtimes; prefer `Compile(preferInterpretation: true)` or catch `InvalidProgramException` and recompile in interpreted mode to ensure value extraction works on CI
- **ByRef-like expression evaluation:** Ref structs (e.g., `Span<T>`, `ReadOnlySpan<T>`) cannot be boxed to `object`; convert them to arrays (e.g., `MemoryExtensions.ToArray`) before value extraction to avoid interpreter `TypeLoadException`/`ArgumentException`.
- **Reflection resilience:** Do not assume specific overloads exist across runtimes; when reflecting for helpers like `MemoryExtensions.ToArray`, select via tolerant predicate and allow null fallback to avoid type initializer failures.
- **Compilation fallback breadth:** Expression compilation can also fail with `TypeLoadException`/`ArgumentException` on byref-like conversions; wrap compilation and fall back to interpreted mode or a null-returning delegate when both paths fail.
- **Interpretation-first evaluation:** Prefer `Lambda.Compile(preferInterpretation: true)` for expression value extraction to avoid invalid IL generation issues; only return null when both interpreted compilation and span-to-array normalization fail.
- **Evaluation sentinels:** When evaluation fails, return a recognizable sentinel (e.g., `EvaluationUnavailable`) and have formatters render `<unavailable: reason>` instead of null/incorrect data to keep diagnostics honest.
- **NUnit Assert.ThrowsAsync return type:** `Assert.ThrowsAsync<T>()` returns the exception instance, not a `Task`, so async test methods need an explicit awaitable (e.g., `action.Should().ThrowAsync<T>()`) to avoid CS1998 warnings.

## String Diffing Implementation (Increment 5)

- **DiffPlex Character-Level Diffs:** Use `Differ.CreateCharacterDiffs()` for single-line strings to show precise character changes like `h[-e][+a]llo`
- **DiffPlex Line-Level Diffs:** Use `Differ.CreateLineDiffs()` for multiline strings to show `- line2` and `+ MODIFIED` format
- **String vs Object Detection:** Check `leftValue is string && rightValue is string` for pure string-string comparisons, plus handle mixed null cases
- **Test-Driven Approach:** Write failing tests first, verify they fail for right reasons (PowerAssert fallback), then implement feature and update test expectations
- **FluentAssertions Wildcard Matching:** Use `*pattern*` in AssertExpressionThrows expectations to match partial message content flexibly

## Collection Comparison Implementation (Increment 6)

- **IEnumerable Detection:** Use `IsEnumerable(value) => value is IEnumerable && value is not string` to identify collections while excluding strings
- **Materialization Strategy:** Convert IEnumerable to `List<object?>` once to avoid re-enumeration issues when analyzing differences
- **First Difference Algorithm:** Use linear scan with index tracking to find first non-equal elements for precise error location
- **Missing/Extra Elements Detection:** Compare collection lengths and use `Skip()` + `Take()` for efficient subset extraction
- **Collection Preview Formatting:** Limit preview to first N elements with "... (X items)" suffix for large collections
- **List<T> Reference Equality:** List<T> uses reference equality by default, making `list1 == list2` perfect for testing collection formatter triggering
- **Expression Type Verification:** Collections trigger BinaryExpression with NodeType.Equal, confirming proper expression tree analysis path
- **Value Formatting Strategy:** Use pattern matching (`null => "null"`, `string s => $"\"{s}\""`, `_ => value.ToString()!`) for consistent display

## Test Pattern Consistency & TestBase Utilities

- **TestBase Utility Methods:** All test fixtures should inherit from TestBase and use the provided utility methods for consistency
  - `AssertExpressionThrows<T>()` - For testing expected exception scenarios with message pattern matching
  - `AssertExpressionDoesNotThrow()` - For testing successful assertion scenarios
- **CollectionComparisonFixture Inconsistency:** Originally called `SharpInternal.Assert()` directly instead of using TestBase utilities, breaking the established pattern used by other fixtures like LogicalOperatorFixture, BinaryComparisonFixture, StringComparisonFixture
- **Expression Tree Pattern:** All test fixtures should use `Expression<Func<bool>> expr = () => condition;` pattern for proper expression tree creation in tests
- **Parameter Order Awareness:** SharpInternal.Assert signature: (condition, expr, file, line, message=null, usePowerAssert=false) - must pass parameters in correct order

## Object Comparison Implementation (Increment 7)

- **CompareNETObjects Package:** Use package name `CompareNETObjects` (not `KellermanSoftware.CompareNETObjects`) and namespace `KellermanSoftware.CompareNetObjects`
- **CompareLogic Configuration:** Simple configuration approach `var logic = new CompareLogic(); logic.Config.MaxDifferences = MaxObjectDifferences;` is more reliable than complex object initializers
- **Object Detection Strategy:** Exclude strings (handled by StringComparisonFormatter), IEnumerable (handled by CollectionComparisonFormatter), primitives, and common value types from object comparison
- **Property Path Formatting:** CompareNETObjects provides property paths like "Address.City" automatically - no need to manually construct nested paths
- **Test Pattern Consistency:** All ObjectComparisonFixture tests should use the same `Expression<Func<bool>> expr = () => condition;` pattern with AssertExpressionThrows/DoesNotThrow from TestBase
- **Configuration Constants:** Use hardcoded constants like `MaxObjectDifferences = 20` following same pattern as StringDiffer, rather than premature configuration system integration
- **Custom Equals Handling:** C# `==` operator naturally respects overridden Equals methods - no special handling needed in formatter, just let binary comparison work normally

## SequenceEqual Implementation (Increment 9)

- **DiffPlex Import Requirements:** Need both `using DiffPlex.Model;` and the qualified `DiffResult` type for proper compilation
- **SequenceEqual Method Detection:** Added to ExpressionAnalyzer MethodCallExpression handling alongside Contains/Any/All for LINQ operations
- **Unified Diff Strategy:** Use DiffPlex `Differ.CreateLineDiffs()` for sequence comparison, treating each element as a "line"
- **Materialization Pattern:** Convert IEnumerable to List<object?> once to avoid multiple enumeration issues during analysis
- **Length Mismatch Handling:** Special case formatting when sequences have different lengths vs different content
- **Custom Comparer Detection:** Check `methodCall.Arguments.Count` to detect when custom IEqualityComparer is provided
- **Truncation Logic:** Apply MaxDiffLines limit to unified diff output with "truncated" message for large diffs
- **Static Extension Support:** Works with both instance method syntax (`seq1.SequenceEqual(seq2)`) and static syntax (`Enumerable.SequenceEqual(seq1, seq2)`)
- **Test Structure Consistency:** Used same pattern as LinqOperationsFixture with nested TestFixture classes (PositiveTestCases, FailureFormatting, StaticExtensionMethods)

## Async Support Implementation (Increment 10)

- **AssertAsync Method Design:** Create async method with signature `AssertAsync(Func<Task<bool>>, string, string, int)` for basic async support
- **Minimal Diagnostics Philosophy:** For async cases, provide basic failure information (expression text and "Result: False") rather than complex expression tree analysis
- **Exception Propagation Strategy:** Let async exceptions bubble up naturally - don't catch and wrap them unless necessary
- **BinaryOp Enum Addition:** Required for future async binary comparison support (Increment 11), defines comparison operators: Eq, Ne, Lt, Le, Gt, Ge
- **Test Migration Strategy:** Convert ignored placeholder tests to real async tests using FluentAssertions async assertion patterns (`await action.Should().NotThrowAsync()`)
- **Async Context Preservation:** AssertAsync naturally preserves SynchronizationContext through proper async/await usage - no special handling needed
- **Async Test Patterns:** Use `async Task` test methods with `await` for assertions, test both success and failure paths with appropriate exception expectations

## Async Binary Comparison Implementation (Increment 11)

- **Rewriter Architecture:** Async binary comparisons are handled at the rewriter level, since they are rewritten before becoming expression trees
- **Binary Operation Detection:** Use `IsBinaryOperation()` to detect comparison operators: ==, !=, <, <=, >, >= - requires proper parentheses grouping for operator precedence
- **SyntaxKind Token Names:** Use correct Roslyn token names: `LessThanEqualsToken` and `GreaterThanEqualsToken` (not the incorrect `LessThanOrEqualToken`)
- **Async Thunk Generation:** Generate thunks for both operands - `async () => operand` for await expressions, `() => Task.FromResult<object?>(operand)` for sync
- **Source Order Evaluation:** AssertAsyncBinary evaluates left operand first, then right operand (`await leftAsync(); await rightAsync()`) preserving source order as required
- **Formatter Reuse:** Async binary formatting reuses existing IComparisonFormatter infrastructure (StringComparisonFormatter, CollectionComparisonFormatter, etc.)
- **Type System Integration:** Cast nullable types properly with `SingletonSeparatedList<TypeSyntax>(objectType)` for SyntaxFactory TypeArgumentList
- **BinaryOp Enum Mapping:** Map SyntaxKind tokens to BinaryOp enum values for runtime evaluation: EqualsEqualsToken => "Eq", etc.
- **Test Strategy:** Use FluentAssertions `.Where(ex => ex.Message.Contains(...))` pattern for async exception testing with complex message validation

## Dynamic Support Implementation (Increment 12)

- **Dynamic Language Runtime (DLR) Integration:** Use `(dynamic?)leftValue == (dynamic?)rightValue` pattern for dynamic operator semantics in `EvaluateDynamicBinaryComparison`
- **Exception Handling Strategy:** Wrap dynamic operations in try-catch blocks and return false on failure - let comparison fail gracefully rather than propagate exceptions
- **Formatter Reuse:** Dynamic binary comparisons reuse existing `IComparisonFormatter` infrastructure (StringComparisonFormatter, CollectionComparisonFormatter, etc.) for consistent diff output
- **Minimal Diagnostics Philosophy:** For general dynamic expressions, provide basic failure information (expression text + "Result: False") following same pattern as async support
- **Method Signature Consistency:** Both `AssertDynamic` and `AssertDynamicBinary` follow same parameter pattern as async counterparts for consistency
- **Test Pattern Migration:** Convert ignored placeholder tests to real implementation tests using FluentAssertions `.Should().Throw<T>()` and `.Should().NotThrow()` patterns
- **Object Type Casting:** Dynamic thunks cast to `object?` for compatibility with comparison formatter system that expects object references

## Roslyn Syntax Trivia Patterns

- **Await Expression Construction:** Must use explicit token with spacing to avoid concatenation - `SyntaxFactory.Token(TriviaList(), SyntaxKind.AwaitKeyword, TriviaList(Space))` prevents `awaitglobal::` bug
- **Line Directive Placement:** Preprocessor directives must appear as first non-whitespace on line - attach to outer expression (AwaitExpression) not inner (InvocationExpression)
- **Trivia Attachment Strategy:** Use `WithLeadingTrivia()` and `WithTrailingTrivia()` on the outermost rewritten node to ensure directives wrap entire statement correctly
- **Spacing Between Tokens:** Always use `SyntaxFactory.Space` in trailing trivia of keywords when followed by identifiers/expressions
- **Return Type Changes:** Changing rewrite method return types (e.g., InvocationExpression to AwaitExpression) requires new trivia attachment methods to handle different node types
- **Line Directive Format:** Use `SyntaxFactory.PreprocessingMessage($"#line {lineNumber} \"{escapedPath}\"")` for file/line mapping, `PreprocessingMessage("#line default")` to reset
- **Trivia Ordering:** Leading trivia order: original trivia → line directive → newline; Trailing trivia order: newline → default directive → newline → original trivia
- **Expression Wrapping:** When wrapping expressions (e.g., adding await), construct inner expression first, then wrap with factory methods, then attach trivia to outer node

## Testing Infrastructure Refactoring

- **Decoupled Testing:** Separated logic verification (`LogicTests`) from formatting verification (`FormattingTests`) to reduce brittleness and improve maintenance.
- **Structural Verification:** Using `EvaluationResult` record hierarchy to verify assertion logic structurally via `AssertFails(action, expectedResult)` using `BeEquivalentTo` structural equality.
- **Rendering Verification:** Using `AssertRendersExactly(result, lines...)` to verify string output independent of logic execution.
- **DSL Helpers:** `TestBase` provides composable helpers like `BinaryComparison`, `Value`, `Operand` to construct expected results concisely.
- **Nested Fixtures:** Grouping tests by concern (`LogicTests` vs `FormattingTests`) keeps fixture files organized.
- **Result Records:** Rendering logic pushed down to data records (e.g. `InlineStringDiff.Render()`), making them self-rendering and composable.

## Collection Quantifier Expectations

- **Context Propagation:** Child context gets `[index]` appended to expression (e.g., `numbers.Each(...)[1]`) for precise failure location.
- **No Short-Circuit:** Evaluate ALL items to report ALL failures - complete diagnostics more useful than early exit.
- **Vacuous Truth:** Empty collections pass for Each/None (no items can fail/violate), but fail for Some/One (no items can satisfy).
- **Two Overloads Pattern:** `Func<T, Expectation>` for composed expectations, `Expression<Func<T, bool>>` for simple predicates.
- **PredicateExpectation Wrapper:** Internal class converts bool predicates to Expectation via `Expression.Body.ToString()` for diagnostic text.
- **Rendering Pattern:** `CollectionQuantifierResult` shows summary ("3 of 5 failed") then iterates failures with `[index]: BooleanValue` format.
- **AssertRendersExactly Gotcha:** Test helper ignores `IndentLevel` and just joins `Text` - test expectations shouldn't include leading spaces.
- **CollectionQuantifierResult Passed Parameter:** Each quantifier computes its own pass/fail logic (e.g., `passCount > 0` for Some, `passCount == expectedCount` for Exactly) and passes it to the result constructor; `BooleanValue` derives from `Passed` rather than hardcoded logic.
- **Inverted Semantics (None):** For None quantifier, items that PASS the inner expectation are VIOLATIONS - collect "violations" (passes) not "failures".
- **Context-Dependent Failure (One/Exactly):** Show failures when too few match, show extra passes when too many match - what's "relevant" depends on which direction we're off by.
- **Quantifier Equivalences:** `AtLeast(0)` always passes, `AtLeast(1)` ≈ `Some`, `AtMost(0)` ≈ `None`, `Exactly(0)` ≈ `None`, `Exactly(1)` ≈ `One`.
