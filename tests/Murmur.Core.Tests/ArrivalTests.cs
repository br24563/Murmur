namespace Murmur.Core.Tests;

public class ArrivalTests
{
    [Fact] public void AControlThatIsGoneSaysNothingAboutTheCursor()
    {
        Assert.True(Arrival.Seen(clicked: true, same: true)); Assert.False(Arrival.Seen(clicked: true, same: false));
        Assert.True(Arrival.Seen(clicked: false, same: false)); Assert.False(Arrival.Seen(clicked: false, same: true));
        Assert.False(Arrival.Seen(clicked: true, same: null)); Assert.False(Arrival.Seen(clicked: false, same: null));
    }
}
