namespace Murmur.Core;

/// <summary>Whether the keyboard is known to have arrived after a step that can move it. Not knowing never counts as arrived.</summary>
public static class Arrival
{
    /// <param name="clicked">It must arrive at the field that was clicked. Otherwise it must leave the one it was in.</param>
    /// <param name="same">The control that has the keyboard now is that field. Null when Windows cannot tell, for example because one of them is gone.</param>
    public static bool Seen(bool clicked, bool? same) => same == clicked;
}
