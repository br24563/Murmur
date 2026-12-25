namespace Murmur.Core;

/// <summary>
/// Where the bar's clear window goes: across the bottom of a monitor's work area. Physical pixels on the whole desktop, so a
/// monitor left of or above the main one has negative numbers.
/// </summary>
public readonly record struct Strip(int X, int Y, int Width, int Height)
{
    /// <summary>The bar never covers more of the screen than this.</summary>
    public const double Most = 0.8;

    /// <param name="dpi">96 at 100% scaling, 192 at 200%.</param>
    /// <param name="wanted">The height the text needs, in units of 1/96 inch.</param>
    public static Strip For(int left, int top, int right, int bottom, uint dpi, double wanted)
    {
        var height = Math.Min((int)Math.Ceiling(wanted * dpi / 96.0), (int)((bottom - top) * Most));
        return new(left, bottom - height, right - left, height);
    }

    /// <summary>The most height the bar can have there, in units of 1/96 inch.</summary>
    public static double Room(int top, int bottom, uint dpi) => (bottom - top) * Most * 96.0 / dpi;
}
