namespace DisplayBrightness;

internal static class BrightnessMath
{
    public const int Step = 6;

    public static int Percent(uint maximum, uint current) =>
        Math.Clamp((int)Math.Round(100d * current / maximum, MidpointRounding.AwayFromZero), 1, 100);

    public static uint Target(uint minimum, uint maximum, uint current, int desired, int direction)
    {
        var target = Math.Clamp((uint)Math.Round(maximum * (desired / 100d), MidpointRounding.AwayFromZero),
            minimum, maximum);
        if (target == current && direction > 0 && current < maximum)
            return current + 1;
        if (target == current && direction < 0 && current > minimum)
            return current - 1;
        return target;
    }

    public static byte PanelTarget(byte[] levels, byte current, int desired, int direction)
    {
        // Some panels advertise only a few discrete levels. A key press must still move.
        var candidates = levels.Where(level => direction > 0 ? level > current : level < current);
        return candidates.OrderBy(level => Math.Abs(level - desired))
            .ThenBy(level => direction > 0 ? level : -level)
            .DefaultIfEmpty(current).First();
    }

    public static byte ShadeOpacity(int percent) => (byte)Math.Round(255 * (100 - percent) / 100d);
}
