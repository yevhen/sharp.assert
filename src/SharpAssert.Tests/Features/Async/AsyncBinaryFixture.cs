using static SharpAssert.Sharp;
using FluentAssertions;

namespace SharpAssert.Features.Async;

[TestFixture]
public class AsyncBinaryFixture : TestBase
{
    [TestFixture]
    class LogicTests
    {
        [Test]
        public async Task Should_handle_async_binary_comparison()
        {
            async Task<int> Left() { await Task.Yield(); return 42; }
            async Task<int> Right() { await Task.Yield(); return 24; }

            var expected = BinaryComparison(
                "await Left() == await Right()",
                Equal,
                Comparison(42, 24));

            await AssertFailsAsync(async () => Assert(await Left() == await Right()), expected);
        }

        [Test]
        public async Task Should_handle_mixed_async_sync()
        {
            async Task<int> GetAsyncValue() { await Task.Yield(); return 42; }

            var expected = BinaryComparison(
                "await GetAsyncValue() == 24",
                Equal,
                Comparison(42, 24));

            await AssertFailsAsync(async () => Assert(await GetAsyncValue() == 24), expected);
        }

        [Test]
        public async Task Should_compare_different_number_types_by_value()
        {
            async Task<long> NextId() { await Task.Yield(); return 101L; }

            Assert(await NextId() == 101);
        }

        [Test]
        public async Task Should_order_different_number_types_by_value()
        {
            async Task<long> NextId() { await Task.Yield(); return 101L; }

            Assert(await NextId() > 100);
        }

        [Test]
        public async Task Should_compare_unsigned_long_with_int_constant()
        {
            async Task<ulong> Size() { await Task.Yield(); return 5UL; }

            Assert(await Size() == 5);
        }

        [Test]
        public async Task Should_order_unsigned_long_against_int_constant()
        {
            async Task<ulong> Size() { await Task.Yield(); return 5UL; }

            Assert(await Size() > 0);
        }

        [Test]
        public async Task Should_compare_char_with_its_code()
        {
            async Task<char> Letter() { await Task.Yield(); return 'a'; }

            Assert(await Letter() == 97);
        }

        [Test]
        public async Task Should_not_treat_nan_as_equal_to_itself()
        {
            async Task<double> Ratio() { await Task.Yield(); return double.NaN; }

            Assert(await Ratio() != double.NaN);
        }

        [Test]
        public async Task Should_fail_when_different_number_types_differ()
        {
            async Task<long> NextId() { await Task.Yield(); return 101L; }

            var expected = BinaryComparison(
                "await NextId() == 102",
                Equal,
                Comparison(101L, 102));

            await AssertFailsAsync(async () => Assert(await NextId() == 102), expected);
        }

        [Test]
        public async Task Should_compare_objects_with_their_equals()
        {
            async Task<Point> Origin() { await Task.Yield(); return new Point(0, 0); }

            Assert(await Origin() == new Point(0, 0));
        }

        [Test]
        public async Task Should_evaluate_in_source_order()
        {
            var evaluationOrder = new List<string>();

            async Task<int> First()
            {
                await Task.Yield();
                evaluationOrder.Add("First");
                return 1;
            }

            async Task<int> Second()
            {
                await Task.Yield();
                evaluationOrder.Add("Second");
                return 2;
            }

            var expected = BinaryComparison(
                "await First() == await Second()",
                Equal,
                Comparison(1, 2));

            await AssertFailsAsync(async () => Assert(await First() == await Second()), expected);

            evaluationOrder.Should().Equal("First", "Second");
        }
    }

    [TestFixture]
    class FormattingTests
    {
        [Test]
        public void Should_render_async_comparison()
        {
            var result = BinaryComparison(
                "await Left() == await Right()",
                Equal,
                Comparison(42, 24));

            AssertRendersExactly(result,
                "await Left() == await Right()",
                "Left:  42",
                "Right: 24");
        }
    }

    static BinaryComparison.DefaultComparisonResult Comparison(object? left, object? right) =>
        new(Operand(left), Operand(right));

    class Point(int x, int y)
    {
        public int X { get; } = x;
        public int Y { get; } = y;

        public override bool Equals(object? other) => other is Point point && point.X == X && point.Y == Y;
        public override int GetHashCode() => HashCode.Combine(X, Y);
    }
}
