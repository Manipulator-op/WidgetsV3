using System;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;

namespace WidgetsV3
{
    /// <summary>
    /// Lightweight zero-NuGet ID3v2 APIC embedded album art extractor for local MP3 files.
    /// </summary>
    public static class Id3ArtReader
    {
        public static BitmapImage? TryReadEmbeddedArt(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            if (!filePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return null;

            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] header = new byte[10];
                if (fs.Read(header, 0, 10) < 10) return null;

                // Must start with "ID3"
                if (header[0] != 'I' || header[1] != 'D' || header[2] != '3') return null;
                byte majorVersion = header[3];
                if (majorVersion != 3 && majorVersion != 4) return null;

                int tagSize = ((header[6] & 0x7F) << 21) |
                              ((header[7] & 0x7F) << 14) |
                              ((header[8] & 0x7F) << 7) |
                              (header[9] & 0x7F);

                long tagEnd = Math.Min(fs.Length, 10L + tagSize);

                while (fs.Position + 10 <= tagEnd)
                {
                    byte[] frameHdr = new byte[10];
                    if (fs.Read(frameHdr, 0, 10) < 10) break;
                    if (frameHdr[0] == 0) break; // padding

                    string frameId = Encoding.ASCII.GetString(frameHdr, 0, 4);
                    int frameSize = majorVersion == 4
                        ? ((frameHdr[4] & 0x7F) << 21) | ((frameHdr[5] & 0x7F) << 14) | ((frameHdr[6] & 0x7F) << 7) | (frameHdr[7] & 0x7F)
                        : (frameHdr[4] << 24) | (frameHdr[5] << 16) | (frameHdr[6] << 8) | frameHdr[7];

                    if (frameSize <= 0 || fs.Position + frameSize > tagEnd) break;

                    if (frameId == "APIC")
                    {
                        byte[] data = new byte[frameSize];
                        if (fs.Read(data, 0, frameSize) < frameSize) return null;
                        return ParseApicFrame(data);
                    }

                    fs.Seek(frameSize, SeekOrigin.Current);
                }
            }
            catch { }

            return null;
        }

        private static BitmapImage? ParseApicFrame(byte[] data)
        {
            if (data.Length < 12) return null;
            byte encoding = data[0];
            int idx = 1;

            // Skip null-terminated MIME type
            while (idx < data.Length && data[idx] != 0) idx++;
            idx++; // skip null
            if (idx >= data.Length) return null;

            // Skip picture type byte
            idx++;
            if (idx >= data.Length) return null;

            // Skip null-terminated description (1-byte null for ISO-8859-1/UTF-8, 2-byte null for UTF-16)
            if (encoding == 1 || encoding == 2)
            {
                while (idx + 1 < data.Length && !(data[idx] == 0 && data[idx + 1] == 0)) idx += 2;
                idx += 2;
            }
            else
            {
                while (idx < data.Length && data[idx] != 0) idx++;
                idx++;
            }

            if (idx >= data.Length - 8) return null;

            try
            {
                using var ms = new MemoryStream(data, idx, data.Length - idx);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 160;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}
