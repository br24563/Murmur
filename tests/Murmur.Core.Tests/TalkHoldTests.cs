using static Murmur.Core.TalkHold;

namespace Murmur.Core.Tests;

public class TalkHoldTests
{
    /// <summary>Held from time 0, repeating from half a second on, until <paramref name="until"/>.</summary>
    private static TalkHold Held(long until) { var h = new TalkHold(); h.Press(0); for (var t = 500L; t <= until; t += 33) Assert.Equal(News.None, h.Press(t)); return h; }

    [Fact] public void AnOrdinaryTalk()
    {
        var h = new TalkHold();
        Assert.Equal(News.Down, h.Press(0)); Assert.Equal(News.None, h.Check(400, false, true, true));
        Assert.Equal(News.Up, h.Release()); Assert.True(h.Alone); Assert.Equal(News.None, h.Release());
    }

    [Fact] public void ALostReleaseOfAnOrdinaryKeyShowsInWindows()
    {
        var h = new TalkHold(); h.Press(0);
        Assert.Equal(News.None, h.Check(100, false, false, true));   // Windows has not counted it yet
        Assert.Equal(News.Up, h.Check(200, false, false, true)); Assert.False(h.Holding);
    }

    [Fact] public void ALostReleaseOfAHiddenKeyShowsInItsRepeats()
    {
        var h = Held(3000);
        Assert.Equal(News.None, h.Check(3100, true, false, true));
        Assert.Equal(News.Up, h.Check(3000 + SilentMs + 100, true, false, true));
        // A key that never repeats (a macro pad, another program) may be held for real.
        var still = new TalkHold(); still.Press(0); Assert.Equal(News.None, still.Check(20_000, true, false, true));
        // Another key repeats now, so the talk key is silent while held.
        var joined = Held(3000); joined.Join(); Assert.Equal(News.None, joined.Check(9000, true, false, true));
    }

    [Fact] public void NothingIsHeldBehindTheLockScreen()
    {
        foreach (var hidden in new[] { true, false }) { var h = Held(600); Assert.Equal(News.Dropped, h.Check(700, hidden, true, false)); Assert.False(h.Holding); }
        var after = Held(600); Assert.Equal(News.Dropped, after.Drop()); Assert.Equal(News.Down, after.Press(9000)); Assert.Equal(News.None, new TalkHold().Drop());
    }

    [Fact] public void TheSlowestFirstRepeatIsNotANewPress()
    {
        var h = new TalkHold(); h.Press(0);
        Assert.Equal(News.None, h.Press(1030));   // the longest repeat delay in Windows, a little late
        Assert.Equal(News.Again, h.Press(1030 + SilentMs + 1)); Assert.True(h.Holding);
    }

    [Fact] public void ASecondKeyMakesItAShortcut()
    {
        var h = new TalkHold(); Assert.False(h.Join()); h.Press(0);
        Assert.True(h.Join()); Assert.False(h.Join()); Assert.Equal(News.Up, h.Release()); Assert.False(h.Alone);
    }

    [Fact] public void OnlyAltGrsOwnCtrlIsMadeUp() { Assert.True(MadeUpCtrl(0xA2, 0x21D)); Assert.False(MadeUpCtrl(0xA2, 0x1D)); Assert.False(MadeUpCtrl(0xA3, 0x21D)); }
}
