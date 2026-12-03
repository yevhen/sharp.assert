using static SharpAssert.Sharp;

var left = 1;

try
{
    Assert(left == 2);
}
catch (SharpAssert.SharpAssertionException failure)
{
    Console.WriteLine(failure.Message);
}
