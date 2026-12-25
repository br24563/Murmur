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
        Assert.True(full.Behind(64, 10, 100)); Assert.True(full.Behind(64, 10, 800));
        Assert.False(full.Behind(64, 10, 1000)); Assert.False(full.Behind(900, 10, 1001));
        var gone = new TypingLead(); gone.Restart(0, 0, 0);
        Assert.True(gone.Behind(64, null, 100)); Assert.False(gone.Behind(64, null, 1000));
        var silent = new TypingLead(); silent.Restart(0, null, 0); Assert.False(silent.Behind(500, null, 1));
    }

    [Fact] public void ANewFieldCountsFromItsOwnStart()
    {
        var lead = new TypingLead(); lead.Restart(0, 0, 0); lead.Restart(40, 500, 0);
        Assert.False(lead.Behind(72, 532, 1)); Assert.True(lead.Behind(104, 532, 2));
    }
}
