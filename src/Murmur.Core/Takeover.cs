namespace Murmur.Core;

/// <summary>Tells the owner reaching for the mouse from a bump of the desk. Only real mouse moves are given to it, never Murmur's own.</summary>
public sealed class Takeover
{
    /// <summary>Pixels moved within <see cref="SpanMs"/> that count as taking over.</summary>
    public const double Distance = 120;
    public const long SpanMs = 400;
    private readonly Queue<(long At, double Far)> moves = new();
    private (int X, int Y)? last;

    public bool Moved(int x, int y, long now)
    {
        var far = last is { } l ? Math.Sqrt(Math.Pow(x - l.X, 2) + Math.Pow(y - l.Y, 2)) : 0;
        last = (x, y);
        moves.Enqueue((now, far));
        while (moves.Count > 0 && now - moves.Peek().At > SpanMs) moves.Dequeue();
        if (moves.Sum(m => m.Far) < Distance) return false;
        moves.Clear();
        return true;
    }

    /// <summary>Murmur moved the mouse itself, or the owner just answered a question: what came before does not count.</summary>
    public void Forget() { moves.Clear(); last = null; }
}
