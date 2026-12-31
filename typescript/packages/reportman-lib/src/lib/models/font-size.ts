/**
 * The font size of a text, in points with up to two decimals (FontSizes.cs). The reports and the
 * metafiles store the whole points where they always did, and the hundredths of a point apart and
 * only when there are any: a report without decimals is the same file as before, and an older engine
 * reads the one that has them, printing the whole points.
 */

/** The hundredths of a point read from a file: none if the value is not valid. */
export function fontSizeHundredthsOf(value: number | null | undefined): number {
  return typeof value === "number" && Number.isInteger(value) && value > 0 && value < 100 ? value : 0;
}

/** The size in points from its whole points and its hundredths. */
export function joinFontSize(size: number, hundredths?: number | null): number {
  const h = fontSizeHundredthsOf(hundredths);
  return h === 0 ? size : size + h / 100;
}

/** The whole points and the hundredths of a size, rounded to hundredths of a point. */
export function splitFontSize(value: number): { size: number; hundredths: number } {
  const total = Math.round(Math.max(0, Math.min(32767, value)) * 100);
  return { size: Math.trunc(total / 100), hundredths: total % 100 };
}

/**
 * The hundredths in the XML, an attribute of FONTSIZE: the older engines ignore it and read the whole
 * points, while an element of its own is an error for them.
 */
export const HUNDREDTHS_ATTRIBUTE = 'hundredths="';
