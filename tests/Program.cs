using DisplayBrightness;

static void Check<T>(string description, T expected, T actual) where T : IEquatable<T>
{
    if (!expected.Equals(actual))
        throw new InvalidOperationException($"{description}: expected {expected}, got {actual}");
    Console.WriteLine($"PASS {description}");
}

Check("DDC percentage uses the reported maximum", 38, BrightnessMath.Percent(200u, 75u));
Check("hardware minimum reserves zero for blackout", 1, BrightnessMath.Percent(100u, 0u));
Check("DDC writes honor a nonzero minimum", 10u, BrightnessMath.Target(10u, 100u, 12u, 6, -1));
Check("DDC short ranges move up even after rounding", 2u, BrightnessMath.Target(0u, 3u, 1u, 39, 1));
Check("DDC short ranges move down even after rounding", 1u, BrightnessMath.Target(0u, 3u, 2u, 61, -1));
Check("sparse panel levels move in the requested direction", (byte)50, BrightnessMath.PanelTarget([10, 50, 100], 10, 16, 1));
Check("panel stops at the maximum", (byte)100, BrightnessMath.PanelTarget([10, 50, 100], 100, 100, 1));
Check("full software brightness is transparent", (byte)0, BrightnessMath.ShadeOpacity(100));
Check("software blackout is opaque", (byte)255, BrightnessMath.ShadeOpacity(0));
