using System;
using System.Globalization;

namespace Reportman.Drawing
{
    /// <summary>
    /// The font size of a text, in points with up to two decimals. The reports and the metafiles store the
    /// whole points where they always did, and the hundredths of a point apart and only when there are any:
    /// a report without decimals is the same file as before, and an older engine reads the one that has
    /// them, printing the whole points.
    /// </summary>
    public static class FontSizes
    {
        /// <summary>The size in points.</summary>
        /// <param name="size">The whole points.</param>
        /// <param name="hundredths">The hundredths of a point, from 0 to 99.</param>
        /// <returns>The size with its decimals.</returns>
        public static double Join(short size, short hundredths)
        {
            return hundredths == 0 ? size : size + hundredths / 100.0;
        }
        /// <summary>The parts of a size, rounded to hundredths of a point.</summary>
        /// <param name="value">The size in points.</param>
        /// <param name="size">The whole points.</param>
        /// <param name="hundredths">The hundredths of a point, from 0 to 99.</param>
        public static void Split(double value, out short size, out short hundredths)
        {
            int total = (int)Math.Round(Math.Max(0, Math.Min(short.MaxValue, value)) * 100, MidpointRounding.AwayFromZero);
            size = (short)(total / 100);
            hundredths = (short)(total % 100);
        }
        /// <summary>The hundredths of a point read from a file: none if the value is not valid.</summary>
        /// <param name="hundredths">The value read.</param>
        /// <returns>The value, from 0 to 99.</returns>
        public static short Hundredths(int hundredths)
        {
            return hundredths > 0 && hundredths < 100 ? (short)hundredths : (short)0;
        }
        /// <summary>A size as text, with the decimals it has and a point in any country.</summary>
        /// <param name="value">The size in points.</param>
        /// <returns>The text: 8, 7.5 or 9.75.</returns>
        public static string ToText(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
