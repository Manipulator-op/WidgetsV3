using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

namespace WidgetsV3
{
    public static class WallpaperAccentService
    {
        private const int SPI_GETDESKWALLPAPER = 0x0073;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SystemParametersInfo(int uAction, int uParam, char[] lpvParam, int fuWinIni);

        public static (bool Ok, double Hue, double Saturation, double Brightness, string BorderHex, string Message) SampleCurrentWallpaper()
        {
            try
            {
                char[] buffer = new char[260];
                if (!SystemParametersInfo(SPI_GETDESKWALLPAPER, buffer.Length, buffer, 0))
                    return (false, 224, 31, 10, "#FFFFFF", "Could not read Windows wallpaper path.");

                string path = new string(buffer).TrimEnd('\0');
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return (false, 224, 31, 10, "#FFFFFF", "No wallpaper image file found.");

                using var src = new Bitmap(path);
                using var thumb = new Bitmap(src, new Size(48, 48));

                double sumR = 0, sumG = 0, sumB = 0, totalWeight = 0;

                for (int y = 0; y < thumb.Height; y++)
                {
                    for (int x = 0; x < thumb.Width; x++)
                    {
                        Color c = thumb.GetPixel(x, y);
                        RgbToHsl(c.R, c.G, c.B, out _, out double s, out double l);
                        // Favor rich mid-tone colors over pure black/white
                        double weight = 0.15 + s * (1.0 - Math.Abs(l - 0.45) * 1.4);
                        if (weight < 0.05) weight = 0.05;

                        sumR += c.R * weight;
                        sumG += c.G * weight;
                        sumB += c.B * weight;
                        totalWeight += weight;
                    }
                }

                if (totalWeight <= 0)
                    return (false, 224, 31, 10, "#FFFFFF", "Could not analyze wallpaper colors.");

                byte avgR = (byte)Math.Clamp(Math.Round(sumR / totalWeight), 0, 255);
                byte avgG = (byte)Math.Clamp(Math.Round(sumG / totalWeight), 0, 255);
                byte avgB = (byte)Math.Clamp(Math.Round(sumB / totalWeight), 0, 255);

                RgbToHsl(avgR, avgG, avgB, out double hue, out double sat, out _);

                double themeSat = Math.Clamp(sat * 100.0 * 0.72, 18, 52);
                double themeLight = 11; // Deep rich glass tint so white text always stays crisp

                // Compute a bright complementary border highlight from the same wallpaper hue
                var borderColor = ConfigService.HslToColor(hue, Math.Clamp(sat * 100.0 + 18, 35, 85), 76);
                string borderHex = $"#{borderColor.R:X2}{borderColor.G:X2}{borderColor.B:X2}";

                return (true, Math.Round(hue), Math.Round(themeSat), themeLight, borderHex, "Matched your wallpaper!");
            }
            catch
            {
                return (false, 224, 31, 10, "#FFFFFF", "Couldn't read wallpaper image.");
            }
        }

        private static void RgbToHsl(byte rByte, byte gByte, byte bByte, out double h, out double s, out double l)
        {
            double r = rByte / 255.0;
            double g = gByte / 255.0;
            double b = bByte / 255.0;

            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            l = (max + min) / 2.0;

            if (delta < 0.0001)
            {
                h = 0;
                s = 0;
                return;
            }

            s = delta / (1.0 - Math.Abs(2.0 * l - 1.0));

            if (max == r) h = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g) h = 60.0 * (((b - r) / delta) + 2.0);
            else h = 60.0 * (((r - g) / delta) + 4.0);

            if (h < 0) h += 360.0;
        }
    }
}
