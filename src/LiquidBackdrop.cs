using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class LiquidBackdrop {
    internal static BitmapSource Make(string theme) {
        var stops = theme == "White" ? new[]{ "#E5EDF6", "#C1D4E9", "#EAF2F6" }
            : theme == "Blue" ? new[]{ "#0A172B", "#1A3454", "#142842" }
            : new[]{ "#0C0F17", "#1D2233", "#161E29" };
        var start = (Color)ColorConverter.ConvertFromString(stops[0]);
        var middle = (Color)ColorConverter.ConvertFromString(stops[1]);
        var end = (Color)ColorConverter.ConvertFromString(stops[2]);
        const int width = 360, height = 256;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++) {
            double py = y / (double)height;
            for (int x = 0; x < width; x++) {
                double px = x / (double)width;
                double band = Math.Exp(-Math.Pow((py - .26 - .47 * px - .10 * Math.Sin(px * 6)) * 4, 2));
                double light = .36 * Math.Exp(-Math.Pow((py - .12) * 4, 2) - Math.Pow((px - .79) * 3, 2));
                int offset = (y * width + x) * 4;
                pixels[offset] = Channel(start.B, middle.B, end.B, band, light);
                pixels[offset+1] = Channel(start.G, middle.G, end.G, band, light);
                pixels[offset+2] = Channel(start.R, middle.R, end.R, band, light);
                pixels[offset+3] = 255;
            }
        }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width*4);
        source.Freeze();
        return source;
    }

    static byte Channel(byte start, byte middle, byte end, double band, double light) {
        return (byte)Math.Round((start + (middle - start) * band) * (1 - light) + end * light);
    }
}
