using static SharpAssert.Sharp;

var left = 1;

try
{
#if NET9_0_OR_GREATER
    Assert(left == 2);
#endif
}
catch (SharpAssert.SharpAssertionException failure)
{
    Console.WriteLine(failure.Message);
}
