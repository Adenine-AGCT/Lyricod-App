namespace Lyricod.Core;

/// <summary>
/// A cover that isn't square shows as its middle square: a browser hands over a video's wide picture, with the
/// album's cover in the middle of it.
/// </summary>
public static class CoverSquare
{
    /// <summary>The picture's size once its short side is <paramref name="side"/>, and where the middle square starts in it.</summary>
    public static (int Width, int Height, int X, int Y) Scaled(int width, int height, int side)
    {
        int w = side, h = side;
        if (width > height) w = Math.Max(side, (int)Math.Round((double)width * side / height));
        else h = Math.Max(side, (int)Math.Round((double)height * side / width));
        return (w, h, (w - side) / 2, (h - side) / 2);
    }
}
