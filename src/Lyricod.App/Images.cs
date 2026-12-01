using System.Runtime.InteropServices.WindowsRuntime;
using Lyricod.Core;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Lyricod;

static class Images
{
    /// <summary>Cover art decoded no bigger than a square of <paramref name="side"/> pixels needs (players hand
    /// over covers far larger than they're shown). <paramref name="size"/> is the cover's own: a wide one is
    /// decoded by its height, since it fills the square by that.</summary>
    public static async Task<BitmapImage?> FromBytes(byte[]? bytes, int side, (int Width, int Height)? size)
    {
        if (bytes == null) return null;
        try
        {
            var image = new BitmapImage { DecodePixelType = DecodePixelType.Logical };
            if (size is var (width, height) && width > height) image.DecodePixelHeight = side; else image.DecodePixelWidth = side;
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception) { return null; } // not an image Windows can read
    }

    /// <summary>The picture's middle square (see <see cref="CoverSquare"/>), <paramref name="side"/> pixels a side.</summary>
    /// <param name="oriented">The picture is read turned the way its file says to show it.</param>
    public static BitmapTransform Square(BitmapDecoder decoder, int side, bool oriented)
    {
        var (width, height, x, y) = CoverSquare.Scaled((int)decoder.PixelWidth, (int)decoder.PixelHeight, side);
        // Scaled as the file has it, cut out after the turn: a quarter turn swaps across and down.
        if (oriented && decoder.OrientedPixelWidth != decoder.PixelWidth) (x, y) = (y, x);
        return new BitmapTransform
        {
            ScaledWidth = (uint)width, ScaledHeight = (uint)height,
            Bounds = new BitmapBounds { X = (uint)x, Y = (uint)y, Width = (uint)side, Height = (uint)side },
        };
    }
}
