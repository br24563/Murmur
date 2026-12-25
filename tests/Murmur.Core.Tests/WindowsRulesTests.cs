using Murmur.Core;

namespace Murmur.Core.Tests;

public class WindowsRulesTests
{
    [Fact] public void TypingWaitsForASlowApp()
    {
        var lead = new TypingLead(); lead.Restart(0, 100, 0);
        Assert.False(lead.Behind(32, 132, 100));
        Assert.True(lead.Behind(64, 140, 200));                                   // 24 letters on their way
        Assert.True(lead.Behind(64, 147, 900)); Assert.False(lead.Behind(64, 148, 1600));   // slow, but it moves
        Assert.True(TypingLead.Every + TypingLead.Most + 8 <= 60);                  // what can still arrive after Stop
    }

    [Fact] public void AFullOrSilentFieldDoesNotHoldTypingUpForever()
    {
        var full = new TypingLead(); full.Restart(0, 0, 0);
        Assert.True(full.Behind(64, 10, 100)); Assert.True(full.Behind(64, 10, 2000));
        Assert.False(full.Behind(64, 10, 2200)); Assert.False(full.Behind(900, 10, 2201));
        var gone = new TypingLead(); gone.Restart(0, 0, 0);
        Assert.True(gone.Behind(64, null, 100)); Assert.False(gone.Behind(64, null, 2200));
        var silent = new TypingLead(); silent.Restart(0, null, 0); Assert.False(silent.Behind(500, null, 1));
    }

    [Fact] public void ReplacingASelectionIsNoBacklog()
    {
        var lead = new TypingLead(); lead.Restart(0, 1000, 0);
        Assert.True(lead.Behind(32, 20, 10)); Assert.True(lead.Behind(32, 32, 20));   // still arriving
        Assert.False(lead.Behind(32, 32, 130)); Assert.False(lead.Behind(64, 64, 140)); Assert.True(lead.Behind(96, 70, 150));
    }

    [Fact] public void ANewFieldCountsFromItsOwnStart()
    {
        var lead = new TypingLead(); lead.Restart(0, 0, 0); lead.Restart(40, 500, 0);
        Assert.False(lead.Behind(72, 532, 1)); Assert.True(lead.Behind(104, 532, 2));
    }

    [Fact] public void NextToAPasswordFieldEveryGroupMustArrive()
    {
        var lead = new TypingLead { Strict = true }; lead.Restart(0, 0, 0); Assert.False(lead.Lost);
        Assert.False(lead.Behind(4, 4, 10)); Assert.True(lead.Behind(8, 7, 20)); Assert.False(lead.Lost);
        Assert.False(lead.Behind(8, 7, 2100)); Assert.True(lead.Lost);           // the letters went somewhere else
        lead.Restart(0, null, 0); Assert.True(lead.Lost);
    }

    [Theory]
    [InlineData("tab", true)] [InlineData("shift+tab", true)] [InlineData("return", true)] [InlineData("escape", true)] [InlineData("space", true)] [InlineData("f6", true)]
    [InlineData("ctrl+tab", true)] [InlineData("ctrl+l", true)] [InlineData("alt+d", true)] [InlineData("ctrl+f", true)] [InlineData("alt+left", true)]
    [InlineData("ctrl+a", false)] [InlineData("end", false)] [InlineData("ctrl+shift+left", false)] [InlineData("x", false)] [InlineData("delete", false)]
    public void KeysThatCanMoveTheCursor(string keys, bool moves) => Assert.Equal(moves, Cursor.Moves(keys.Split('+')));
}
