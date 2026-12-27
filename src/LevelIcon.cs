using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

/// <summary>
/// The tray icon as a level meter: green runs along its line, from the left end to the right one.
/// The pictures are kept, so that following the sound only means swapping them.
/// </summary>
sealed class LevelIcon : IDisposable
{
    /// <summary>The number of the picture that is green all the way. Number 0 has no green.</summary>
    public const int Full = 32;

    static readonly Color Green = Color.FromArgb(0x37, 0xFF, 0x3A);

    // The middle of the line in tray-dark.png, which is 256 wide, and the bar of the A that joins its two legs.
    static readonly PointF[] Line = Points(
        16, 190, 27, 160, 40, 126, 54, 98, 75, 76, 91, 95, 97, 128, 100, 160, 104, 186, 111, 196, 119, 186, 128, 162,
        136, 134, 143, 104, 150, 76, 159, 48, 171, 33, 183, 48, 194, 76, 203, 110, 211, 146, 218, 180, 224, 212);
    static readonly PointF[] Bar = Points(143, 104, 170, 100, 203, 110);

    readonly Icon[] icons = new Icon[Full + 1];
    readonly int size, width, height;
    readonly Color background;
    readonly byte[] opacity; // of each pixel of the full-size drawing
    readonly float[] position; // of each pixel along the line, from 0 to 1

    /// <param name="mark">The drawing; only its shape is used.</param>
    /// <param name="size">The width and height that the taskbar asks for.</param>
    /// <param name="background">The colour of the part that isn't green.</param>
    public LevelIcon(Bitmap mark, int size, Color background)
    {
        this.size = size;
        this.background = background;
        width = mark.Width;
        height = mark.Height;
        opacity = new byte[width * height];
        position = new float[width * height];
        var pixels = ReadPixels(mark);

        var along = Distances(Line, 0, 1);
        var alongBar = Distances(Bar, along[Array.IndexOf(Line, Bar[0])], along[Array.IndexOf(Line, Bar[Bar.Length - 1])]);
        for (int i = 0; i < pixels.Length; i++)
        {
            opacity[i] = (byte)(pixels[i] >> 24);
            if (opacity[i] == 0) continue;
            var pixel = new PointF(i % width + 0.5f, i / width + 0.5f);
            float nearest = float.MaxValue;
            FindNearest(pixel, Line, along, ref nearest, ref position[i]);
            FindNearest(pixel, Bar, alongBar, ref nearest, ref position[i]);
        }
    }

    /// <summary>The picture for a loudness from 0 to 1. Any sound that can be heard shows some green.</summary>
    public static int PictureFor(double loudness) =>
        loudness < 0.01 ? 0 : Math.Max(1, Math.Min(Full, (int)Math.Round(loudness * Full)));

    public Icon this[int picture] => icons[picture] ?? (icons[picture] = Draw((float)picture / Full));

    Icon Draw(float filled)
    {
        var pixels = new int[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            var colour = filled > 0 && position[i] <= filled ? Green : background;
            pixels[i] = opacity[i] << 24 | colour.ToArgb() & 0xFFFFFF;
        }
        return ToIcon(Shrink(pixels, width, height, size), size);
    }

    /// <summary>Makes an icon of the size the taskbar asks for.</summary>
    public static Icon Scale(Bitmap drawing, int size) => ToIcon(Shrink(ReadPixels(drawing), drawing.Width, drawing.Height, size), size);

    static int[] ReadPixels(Bitmap drawing)
    {
        var pixels = new int[drawing.Width * drawing.Height];
        var data = drawing.LockBits(new Rectangle(0, 0, drawing.Width, drawing.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        drawing.UnlockBits(data);
        return pixels;
    }

    /// <summary>
    /// Makes a picture smaller: each new pixel is the average of the area it covers. Clear pixels count for the
    /// opacity only, not for the colour. They are black, so the edges would otherwise turn dark.
    /// </summary>
    static int[] Shrink(int[] pixels, int width, int height, int size)
    {
        var small = new int[size * size];
        double stepX = (double)width / size, stepY = (double)height / size;
        for (int i = 0; i < small.Length; i++)
        {
            double left = i % size * stepX, top = i / size * stepY, right = left + stepX, bottom = top + stepY;
            double opacity = 0, red = 0, green = 0, blue = 0;
            for (int y = (int)top; y < Math.Min(height, bottom); y++)
            {
                double covered = Math.Min(y + 1, bottom) - Math.Max(y, top);
                for (int x = (int)left; x < Math.Min(width, right); x++)
                {
                    int pixel = pixels[y * width + x];
                    double weight = covered * (Math.Min(x + 1, right) - Math.Max(x, left)) * (pixel >> 24 & 255);
                    opacity += weight;
                    red += weight * (pixel >> 16 & 255);
                    green += weight * (pixel >> 8 & 255);
                    blue += weight * (pixel & 255);
                }
            }
            if (opacity == 0) continue;
            small[i] = (int)Math.Round(opacity / (stepX * stepY)) << 24
                | (int)Math.Round(red / opacity) << 16 | (int)Math.Round(green / opacity) << 8 | (int)Math.Round(blue / opacity);
        }
        return small;
    }

    /// <summary>
    /// Puts a picture into an icon with its colours untouched. Bitmap.GetHicon mixes the half transparent
    /// pixels at the edges with black, which shows as a dark outline on a light taskbar.
    /// </summary>
    internal static Icon ToIcon(int[] pixels, int size)
    {
        int maskRow = (size + 31) / 32 * 4;

        // An .ico file with one picture: the file's header, the picture's, then its rows from the bottom up,
        // and a mask with a bit for each pixel that is fully transparent.
        const int Headers = 6 + 16, PictureHeader = 40;
        using (var file = new MemoryStream())
        using (var writer = new BinaryWriter(file))
        {
            writer.Write((short)0);
            writer.Write((short)1); // an icon
            writer.Write((short)1); // one picture
            writer.Write((byte)size); // 0 stands for 256
            writer.Write((byte)size);
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(PictureHeader + size * size * 4 + size * maskRow);
            writer.Write(Headers);

            writer.Write(PictureHeader);
            writer.Write(size);
            writer.Write(size * 2); // with the mask
            writer.Write((short)1);
            writer.Write((short)32);
            for (int i = 0; i < 6; i++) writer.Write(0);
            for (int y = size - 1; y >= 0; y--)
                for (int x = 0; x < size; x++) writer.Write(pixels[y * size + x]);
            for (int y = size - 1; y >= 0; y--)
            {
                var row = new byte[maskRow];
                for (int x = 0; x < size; x++)
                    if ((uint)pixels[y * size + x] >> 24 == 0) row[x / 8] |= (byte)(0x80 >> x % 8);
                writer.Write(row);
            }
            file.Position = 0;
            return new Icon(file, size, size);
        }
    }

    static PointF[] Points(params float[] numbers)
    {
        var points = new PointF[numbers.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = new PointF(numbers[2 * i], numbers[2 * i + 1]);
        return points;
    }

    /// <summary>How far along each point of a line lies, when its ends are at the given positions.</summary>
    static float[] Distances(PointF[] line, float start, float end)
    {
        var distances = new float[line.Length];
        for (int i = 1; i < line.Length; i++)
        {
            float x = line[i].X - line[i - 1].X, y = line[i].Y - line[i - 1].Y;
            distances[i] = distances[i - 1] + (float)Math.Sqrt(x * x + y * y);
        }
        float length = distances[line.Length - 1];
        for (int i = 0; i < line.Length; i++) distances[i] = start + (end - start) * distances[i] / length;
        return distances;
    }

    static void FindNearest(PointF pixel, PointF[] line, float[] along, ref float nearest, ref float position)
    {
        for (int i = 1; i < line.Length; i++)
        {
            var from = line[i - 1];
            float x = line[i].X - from.X, y = line[i].Y - from.Y;
            float part = ((pixel.X - from.X) * x + (pixel.Y - from.Y) * y) / (x * x + y * y);
            part = Math.Max(0, Math.Min(1, part));
            float dx = pixel.X - from.X - part * x, dy = pixel.Y - from.Y - part * y, distance = dx * dx + dy * dy;
            if (distance >= nearest) continue;
            nearest = distance;
            position = along[i - 1] + part * (along[i] - along[i - 1]);
        }
    }

    public void Dispose()
    {
        foreach (var icon in icons) icon?.Dispose();
    }
}
