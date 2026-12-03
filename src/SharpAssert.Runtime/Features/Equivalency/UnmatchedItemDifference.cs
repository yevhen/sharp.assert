// ABOUTME: A difference for a collection item that has no equivalent item on the other side.
// ABOUTME: Lets the failure message say "extra item" or "missing item" instead of comparing with null.

using KellermanSoftware.CompareNetObjects;

namespace SharpAssert;

enum UnmatchedItem
{
    Extra,
    Missing
}

sealed class UnmatchedItemDifference(UnmatchedItem kind) : Difference
{
    public UnmatchedItem Kind { get; } = kind;
}
