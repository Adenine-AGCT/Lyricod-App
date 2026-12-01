using Lyricod.Core;

namespace Lyricod.Core.Tests;

public class CoverSquareTests
{
    [Theory]
    [InlineData(640, 640, 32, 32, 32, 0, 0)]
    [InlineData(150, 83, 32, 58, 32, 13, 0)]   // what Edge hands over for a video
    [InlineData(1280, 720, 128, 228, 128, 50, 0)]
    [InlineData(720, 1280, 128, 128, 228, 0, 50)]
    [InlineData(33, 32, 32, 33, 32, 0, 0)]
    public void TheMiddleSquareOfAPictureScaledByItsShortSide(int width, int height, int side, int w, int h, int x, int y) =>
        Assert.Equal((w, h, x, y), CoverSquare.Scaled(width, height, side));
}
