namespace Murmur.Core.Tests;

public class StripTests
{
    [Fact] public void ItSitsAtTheBottomOfItsOwnMonitor()
    {
        Assert.Equal(new Strip(0, 870, 1920, 170), Strip.For(0, 0, 1920, 1040, 96, 170));
        Assert.Equal(new Strip(-2560, 1145, 2560, 255), Strip.For(-2560, 0, 0, 1400, 144, 170));      // left of the main one, 150%
        Assert.Equal(new Strip(-300, -388, 3840, 340), Strip.For(-300, -2160, 3540, -48, 192, 170));   // above it, 200%
    }

    [Fact] public void ALongTextGetsRoomButNeverTheWholeScreen()
    {
        Assert.Equal(new Strip(0, 640, 1920, 400), Strip.For(0, 0, 1920, 1040, 96, 400));
        var most = Strip.For(0, 0, 1366, 720, 192, 9000); Assert.Equal((576, 720), (most.Height, most.Y + most.Height));
        Assert.Equal(288, Strip.Room(0, 720, 192));
    }
}
