# Changelog

## Unreleased

## 2.1.0

- Added `IsSequence(params T[])` to check a collection against items listed inline, in order, and `HasSameItems` to check the same items in any order with duplicates counted. Failures show the differing index, or the missing and extra items.
- Added `IsExactly<T>()` to check the exact runtime type of any value, including a caught exception.
- Documented the collection quantifiers in the README. The migration guide now maps `AllSatisfy`, `OnlyContain`, `ContainSingle(pred)`, `WithMessage`, `ThrowExactly` and `BeOfType` to checks with the same meaning.
- Fixed `WithoutStrictOrdering()` comparing only the first item of collections whose items have no settable simple properties or differ only in nested members. Items are now paired by full equivalency, and a failure shows the member differences of the items left without a pair. An item with no pair at all is shown as an extra item, or as a missing item with its index in the expected collection. Tests that passed with such differing items now fail.
- Fixed awaited comparisons of numbers with different types, such as `Assert(await GetLongAsync() == 101)`. Equality failed with two equal values in the message, and `<`, `>` threw `ArgumentException`. Numbers, including `ulong` against an `int` constant and `char` against a number, now compare by value, as in compiled C#; other values still compare with `Equals`.
- Fixed `Assert(size == 5)` with a `ulong` operand, which did not compile since 1.4.2 (`CS0034`). The rewriter now keeps the conversion that C# applies to a constant operand, also inside `&&` and `||` chains.
- Sped up the build-time rewriter on large test projects by loading its metadata references once and rewriting source files in parallel. Rewritten output is unchanged.
- Fixed a build that compiled the original sources without rewritten asserts. When every source file contained `Assert(`, MSBuild skipped the rewrite target as up to date, but still compiled again after a project file or reference change. The target now runs on every build, and the rewriter writes a generated file only when its content changes, so a build without changes does not compile again.
- Fixed asserts inside `#if` blocks that were not rewritten, for example under `#if DEBUG` or `#if NET9_0_OR_GREATER`. The rewriter now parses sources with the project `DefineConstants`, so such asserts show the same diagnostics as other asserts.

## 2.0.0

- **Breaking change:** Restored C# short-circuit evaluation for assertion `&&` operators, including async, dynamic, local-function, and pattern expressions. Conditions after the first false operand no longer run. Null and type guards keep their native behavior.
- Simplified compound failure messages to show the condition that stopped an AND expression or the failed alternatives of an OR expression. Removed repeated expression prefixes and logical `Left`/`Right` labels. Kept diagnostic values and logical groups without running conditions again.
- Preserved enum names in comparison diagnostics, including nullable enums, flags, and unsigned values. Explicit numeric casts still show numbers. Diagnostics use the captured values without reading operands again.

## 1.6.1

- Fixed ambiguous conversions from `ExceptionResult<Exception>`, including awaited `ThrowsAsync<Exception>`. Specific and base exception assignments remain supported. (#4)
- Bounded NUnit's appended assertion result to `Passed` or `Failed`. Structured result access and formatted failure diagnostics remain available. (#4)

## Earlier changes

- Changed default `DateTimeOffset` equivalency to compare instants with tick precision. Use `Using<DateTimeOffset>((left, right) => left.EqualsExact(right))` to compare offsets too. (#3)
- Restored evaluation of all independent `&&` checks without diagnostic replay. Kept `||` short-circuit evaluation and failure-only diagnostic construction. (#3)
- Added native C# property patterns without expression trees or a fluent API. Root pattern failures report the source pattern and input type without reading properties again. (#3)
- Preserved source headers, nullable directives, and original compiler diagnostic line numbers during rewriting. (#3)
- Added nullable equivalency selectors and kept the existing non-generic CLR signatures. (#3)
- Added assertion context to missing or wrong exceptions in inline synchronous and asynchronous checks. Actions execute once. (#3)

- Removed the System.Drawing.Common dependency from object comparison to prevent version conflicts in non-Windows consumers. The comparison engine now uses SharpAssert.CompareNETObjects without font comparison.

- Accelerated successful assertions for supported comparisons, logical expressions, and method calls by deferring diagnostic analysis until failure.
- Captured operand values during the original evaluation to retain evaluation order and avoid calling side-effectful expressions again when building failure diagnostics.
- Removed shared expression-analysis state that could corrupt diagnostics during parallel assertions.
- Recorded the first failed item for `Enumerable.All` and a bounded failure preview for `Enumerable.Any` without a second enumeration.
- Avoided replaying custom `IEnumerable` sources in failed `Contains` and `SequenceEqual` diagnostics; their collection preview or diff is omitted when it cannot be obtained safely.
