using System;

namespace Reportman.Reporting.Markdown
{
    /// <summary>
    /// The pixel size of an image read from its header (PNG, JPEG, GIF, BMP), without decoding it. The box of an
    /// image is computed from it, so every driver draws the same thing.
    /// </summary>
    public static class ImageInfo
    {
        /// <summary>Reads the format and pixel size of an image.</summary>
        /// <param name="data">The file bytes.</param>
        /// <param name="format">"png", "jpeg", "gif" or "bmp".</param>
        /// <param name="width">Width in pixels.</param>
        /// <param name="height">Height in pixels.</param>
        /// <returns>False when the bytes are not one of those formats or the header is damaged.</returns>
        public static bool TryRead(byte[] data, out string format, out int width, out int height)
        {
            format = "";
            width = height = 0;
            if (data == null || data.Length < 24)
                return false;
            // PNG: signature, then the IHDR chunk with width and height (big endian).
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            {
                width = BigEndian(data, 16);
                height = BigEndian(data, 20);
                format = "png";
                return width > 0 && height > 0;
            }
            // GIF: "GIF8", then logical screen width and height (little endian).
            if (data[0] == 'G' && data[1] == 'I' && data[2] == 'F' && data[3] == '8')
            {
                width = data[6] | (data[7] << 8);
                height = data[8] | (data[9] << 8);
                format = "gif";
                return width > 0 && height > 0;
            }
            // BMP: "BM", then the DIB header with width and height (little endian, height may be negative).
            if (data[0] == 'B' && data[1] == 'M' && data.Length >= 26)
            {
                width = BitConverter.ToInt32(data, 18);
                height = Math.Abs(BitConverter.ToInt32(data, 22));
                format = "bmp";
                return width > 0 && height > 0;
            }
            // JPEG: walk the markers until a start of frame (SOF0-SOF15 except DHT, JPG and DAC).
            if (data[0] == 0xFF && data[1] == 0xD8)
            {
                int i = 2;
                while (i + 9 < data.Length)
                {
                    if (data[i] != 0xFF)
                    {
                        i++;
                        continue;
                    }
                    byte marker = data[i + 1];
                    if (marker == 0xFF)
                    {
                        i++;
                        continue;
                    }
                    if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                    {
                        i += 2;
                        continue;
                    }
                    int length = (data[i + 2] << 8) | data[i + 3];
                    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    {
                        height = (data[i + 5] << 8) | data[i + 6];
                        width = (data[i + 7] << 8) | data[i + 8];
                        format = "jpeg";
                        return width > 0 && height > 0;
                    }
                    if (length < 2)
                        return false;
                    i += 2 + length;
                }
                return false;
            }
            return false;
        }

        static int BigEndian(byte[] d, int i)
        {
            return (d[i] << 24) | (d[i + 1] << 16) | (d[i + 2] << 8) | d[i + 3];
        }
    }
}
