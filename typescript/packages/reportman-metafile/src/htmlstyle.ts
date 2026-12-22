// The format of an HTML text: the fonts, sizes and colors of CSS and of the legacy font element
// (the private helpers of HtmlTextParser.cs).

// The named colors of CSS, as RRGGBB
const COLOR_NAMES: Record<string, string> = {
  aliceblue: 'f0f8ff', antiquewhite: 'faebd7', aqua: '00ffff', aquamarine: '7fffd4', azure: 'f0ffff', beige: 'f5f5dc', bisque: 'ffe4c4',
  black: '000000', blanchedalmond: 'ffebcd', blue: '0000ff', blueviolet: '8a2be2', brown: 'a52a2a', burlywood: 'deb887', cadetblue: '5f9ea0',
  chartreuse: '7fff00', chocolate: 'd2691e', coral: 'ff7f50', cornflowerblue: '6495ed', cornsilk: 'fff8dc', crimson: 'dc143c', cyan: '00ffff',
  darkblue: '00008b', darkcyan: '008b8b', darkgoldenrod: 'b8860b', darkgray: 'a9a9a9', darkgreen: '006400', darkkhaki: 'bdb76b',
  darkmagenta: '8b008b', darkolivegreen: '556b2f', darkorange: 'ff8c00', darkorchid: '9932cc', darkred: '8b0000', darksalmon: 'e9967a',
  darkseagreen: '8fbc8f', darkslateblue: '483d8b', darkslategray: '2f4f4f', darkturquoise: '00ced1', darkviolet: '9400d3', deeppink: 'ff1493',
  deepskyblue: '00bfff', dimgray: '696969', dodgerblue: '1e90ff', firebrick: 'b22222', floralwhite: 'fffaf0', forestgreen: '228b22',
  fuchsia: 'ff00ff', gainsboro: 'dcdcdc', ghostwhite: 'f8f8ff', gold: 'ffd700', goldenrod: 'daa520', gray: '808080', green: '008000',
  greenyellow: 'adff2f', honeydew: 'f0fff0', hotpink: 'ff69b4', indianred: 'cd5c5c', indigo: '4b0082', ivory: 'fffff0', khaki: 'f0e68c',
  lavender: 'e6e6fa', lavenderblush: 'fff0f5', lawngreen: '7cfc00', lemonchiffon: 'fffacd', lightblue: 'add8e6', lightcoral: 'f08080',
  lightcyan: 'e0ffff', lightgoldenrodyellow: 'fafad2', lightgray: 'd3d3d3', lightgreen: '90ee90', lightpink: 'ffb6c1', lightsalmon: 'ffa07a',
  lightseagreen: '20b2aa', lightskyblue: '87cefa', lightslategray: '778899', lightsteelblue: 'b0c4de', lightyellow: 'ffffe0', lime: '00ff00',
  limegreen: '32cd32', linen: 'faf0e6', magenta: 'ff00ff', maroon: '800000', mediumaquamarine: '66cdaa', mediumblue: '0000cd',
  mediumorchid: 'ba55d3', mediumpurple: '9370db', mediumseagreen: '3cb371', mediumslateblue: '7b68ee', mediumspringgreen: '00fa9a',
  mediumturquoise: '48d1cc', mediumvioletred: 'c71585', midnightblue: '191970', mintcream: 'f5fffa', mistyrose: 'ffe4e1', moccasin: 'ffe4b5',
  navajowhite: 'ffdead', navy: '000080', oldlace: 'fdf5e6', olive: '808000', olivedrab: '6b8e23', orange: 'ffa500', orangered: 'ff4500',
  orchid: 'da70d6', palegoldenrod: 'eee8aa', palegreen: '98fb98', paleturquoise: 'afeeee', palevioletred: 'db7093', papayawhip: 'ffefd5',
  peachpuff: 'ffdab9', peru: 'cd853f', pink: 'ffc0cb', plum: 'dda0dd', powderblue: 'b0e0e6', purple: '800080', rebeccapurple: '663399',
  red: 'ff0000', rosybrown: 'bc8f8f', royalblue: '4169e1', saddlebrown: '8b4513', salmon: 'fa8072', sandybrown: 'f4a460', seagreen: '2e8b57',
  seashell: 'fff5ee', sienna: 'a0522d', silver: 'c0c0c0', skyblue: '87ceeb', slateblue: '6a5acd', slategray: '708090', snow: 'fffafa',
  springgreen: '00ff7f', steelblue: '4682b4', tan: 'd2b48c', teal: '008080', thistle: 'd8bfd8', tomato: 'ff6347', turquoise: '40e0d0',
  violet: 'ee82ee', wheat: 'f5deb3', white: 'ffffff', whitesmoke: 'f5f5f5', yellow: 'ffff00', yellowgreen: '9acd32',
};

// The sizes of the CSS keywords, in points, for the usual medium size of 16 pixels
const KEYWORD_SIZES: Record<string, number> = {
  'xx-small': 6.75, 'x-small': 7.5, small: 9.75, medium: 12, large: 13.5, 'x-large': 18, 'xx-large': 24,
};

// Names that are not a font: the text keeps the one it had
const GENERIC_FONT_FAMILIES = new Set(['serif', 'sans-serif', 'monospace', 'cursive', 'fantasy', 'system-ui', 'inherit', 'initial', 'unset']);

const attributeRegex = (name: string): RegExp => new RegExp(`(?<![-\\w])${name}\\s*=\\s*(?:"([^"]*)"|'([^']*)'|([^\\s>]+))`, 'gi');
const stylePropertyRegex = (name: string): RegExp => new RegExp(`(?:^|;)\\s*${name}\\s*:\\s*([^;!]+)`, 'gi');

export const STYLE_ATTRIBUTE = attributeRegex('style');
export const FACE_ATTRIBUTE = attributeRegex('face');
export const COLOR_ATTRIBUTE = attributeRegex('color');
export const FONT_FAMILY_PROPERTY = stylePropertyRegex('font-family');
export const FONT_SIZE_PROPERTY = stylePropertyRegex('font-size');
export const COLOR_PROPERTY = stylePropertyRegex('color');
export const ALIGN_ATTRIBUTE = attributeRegex('align');
const TEXT_ALIGN_PROPERTY = stylePropertyRegex('text-align');
export const BACKGROUND_PROPERTY = stylePropertyRegex('background(?:-color)?');

export function decodeHtmlEntities(text: string): string {
  if (text === '') return text;
  // The ampersand is the last one: the text of "&amp;quot;" is "&quot;", not a quote
  return text.replaceAll('&nbsp;', ' ').replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&quot;', '"').replaceAll('&#39;', "'").replaceAll('&amp;', '&');
}

/** The value of an attribute or of a property (GetValue): the last declaration is the one in force, as in CSS. */
export function getValue(regex: RegExp, text: string): string {
  let value = '';
  for (const m of text.matchAll(regex)) value = m[1] ?? m[2] ?? m[3] ?? '';
  return decodeHtmlEntities(value).trim();
}

/** The first family of a list that is a font (ParseFontFamily), empty when there is none. */
export function parseFontFamily(families: string): string {
  for (const family of families.split(',')) {
    const name = family.replace(/^[ "']+|[ "']+$/g, '');
    if (name.length > 0 && !GENERIC_FONT_FAMILIES.has(name.toLowerCase())) return name;
  }
  return '';
}

/**
 * A font size in points (ParseFontSize). A pixel is a point, as it has always been in the reports. 0 for
 * a size relative to the one of the item (em, %), which is not known here: the text keeps its size.
 */
export function parseFontSize(value: string): number {
  const keyword = KEYWORD_SIZES[value.toLowerCase()];
  if (keyword !== undefined) return keyword;
  const m = /^(\d*\.?\d+)\s*(pt|px)?$/i.exec(value.replace(/^'+|'+$/g, ''));
  return m === null ? 0 : Number(m[1]);
}

// Math.Round of .NET: a half goes to the even number
function roundHalfEven(value: number): number {
  const floor = Math.floor(value);
  if (value - floor === 0.5) return floor % 2 === 0 ? floor : floor + 1;
  return Math.round(value);
}

/** BGR integer (matches TColor/Win32). */
function toBgr(red: number, green: number, blue: number): number {
  const channel = (value: number): number => Math.max(0, Math.min(255, roundHalfEven(value)));
  return channel(red) | (channel(green) << 8) | (channel(blue) << 16);
}

function parseColorFunction(name: string, args: string): number | null {
  const hsl = name.toLowerCase() === 'hsl';
  const values: number[] = [];
  for (const argument of args.split(/[,/ ]+/)) {
    if (argument === '') continue;
    const percent = argument.endsWith('%');
    const text = percent ? argument.replace(/%+$/, '') : argument.replaceAll('deg', '');
    if (!/^[+-]?(\d+\.?\d*|\.\d+)(e[+-]?\d+)?$/i.test(text)) return null;
    const value = Number(text);
    // Only the red, green and blue of rgb go from 0 to 255: not the opacity, nor hsl
    values.push(!percent ? value : hsl || values.length >= 3 ? value / 100 : (value * 255) / 100);
  }
  // The fourth value is the opacity: a transparent color is no color
  if (values.length < 3 || (values.length > 3 && (values[3] as number) <= 0)) return null;
  const [a, b, c] = values as [number, number, number];
  if (!hsl) return toBgr(a, b, c);
  const amplitude = b * Math.min(c, 1 - c);
  const channel = (offset: number): number => {
    const k = (((offset + a / 30) % 12) + 12) % 12;
    return 255 * (c - amplitude * Math.max(-1, Math.min(k - 3, 9 - k, 1)));
  };
  return toBgr(channel(0), channel(8), channel(4));
}

/** A color as BGR (TryParseColor), null when it is not one. */
export function parseColor(value: string): number | null {
  if (value === '') return null;
  let digits: string | undefined;
  if (value.startsWith('#')) {
    digits = value.substring(1);
    if (digits.length === 3 || digits.length === 4) digits = [...digits].map((d) => d + d).join('');
    if ((digits.length !== 6 && digits.length !== 8) || !/^[0-9a-f]{6}/i.test(digits)) return null;
  } else {
    const fn = /^(rgb|hsl)a?\(([^)]*)\)$/i.exec(value);
    if (fn !== null) return parseColorFunction(fn[1] as string, fn[2] as string);
    const name = value.toLowerCase().replaceAll('grey', 'gray');
    digits = Object.hasOwn(COLOR_NAMES, name) ? COLOR_NAMES[name] : undefined;
    if (digits === undefined) return null;
  }
  const rgb = parseInt(digits.substring(0, 6), 16);
  return toBgr(rgb >> 16, (rgb >> 8) & 0xff, rgb & 0xff);
}

function parseOpaqueColor(value: string): number | null {
  // #RGBA and #RRGGBBAA with no opacity
  if (value.startsWith('#') && ((value.length === 5 && value.endsWith('0')) || (value.length === 9 && value.endsWith('00')))) return null;
  return parseColor(value);
}

/** The color of the value of background or background-color as BGR (TryParseBackground), null when it has none. */
export function parseBackground(value: string): number | null {
  const color = parseOpaqueColor(value);
  if (color !== null) return color;
  // The parts of the value of background: colors, images, positions...
  for (const part of value.matchAll(/[^\s(]+(?:\([^)]*\))?/g)) {
    const partColor = parseOpaqueColor(part[0]);
    if (partColor !== null) return partColor;
  }
  return null;
}

/** A BGR color as #RRGGBB (ToHtmlColor). */
export function toHtmlColor(bgr: number): string {
  return '#' + (((bgr & 0xff) << 16) | (bgr & 0xff00) | ((bgr >> 16) & 0xff)).toString(16).toUpperCase().padStart(6, '0');
}

/**
 * The color behind a text as a single background-color declaration, or none (NormalizeBackground): the
 * last one that says a color is the one in force. A transparent one, an image or a value that is not
 * known say nothing here: the text keeps the background of its container.
 */
export function normalizeBackground(style: string): string {
  let color = '';
  for (const m of style.matchAll(BACKGROUND_PROPERTY)) {
    const bgr = parseBackground(decodeHtmlEntities(m[1] as string).trim());
    if (bgr !== null) color = toHtmlColor(bgr);
  }
  style = style.replace(BACKGROUND_PROPERTY, '');
  return color === '' ? style : style === '' ? 'background-color:' + color : style + ';background-color:' + color;
}

/**
 * The horizontal alignment that a paragraph of an HTML text says it has (HtmlTextAlign), as text-align
 * writes it. Empty when it says none: the one of the item. start and end depend on whether the item is
 * written from right to left.
 */
export type HtmlTextAlign = '' | 'left' | 'center' | 'right' | 'start' | 'end';

/** A value of text-align (ParseTextAlign). The HTML texts are not justified: justify is left. */
export function parseTextAlign(value: string): HtmlTextAlign {
  const v = value.trim().toLowerCase();
  if (v === 'justify') return 'left';
  return v === 'left' || v === 'center' || v === 'right' || v === 'start' || v === 'end' ? v : '';
}

/**
 * The alignment that a style says, or the align attribute when it says none (GetTextAlign). Of several
 * declarations, the last one with a known value is the one in force.
 */
export function getTextAlign(style: string, attribute: string): HtmlTextAlign {
  let align: HtmlTextAlign = '';
  for (const m of style.matchAll(TEXT_ALIGN_PROPERTY)) align = parseTextAlign(m[1] as string) || align;
  return align || parseTextAlign(attribute);
}

/** A style with an alignment and no other, or without any (SetTextAlign). */
export function setTextAlign(style: string, align: HtmlTextAlign): string {
  style = style.replace(TEXT_ALIGN_PROPERTY, '');
  if (align === '') return style;
  return (style === '' ? '' : style + ';') + 'text-align:' + align;
}

/**
 * Takes out of a style the declarations that say nothing here (a relative size, a generic font, an
 * inherited color), for them not to hide the ones of its container when both are joined.
 */
export function removeUnknownFormat(style: string): string {
  if (parseFontFamily(getValue(FONT_FAMILY_PROPERTY, style)) === '') style = style.replace(FONT_FAMILY_PROPERTY, '');
  if (parseFontSize(getValue(FONT_SIZE_PROPERTY, style)) <= 0) style = style.replace(FONT_SIZE_PROPERTY, '');
  if (parseColor(getValue(COLOR_PROPERTY, style)) === null) style = style.replace(COLOR_PROPERTY, '');
  return style;
}

/** The size attribute of the legacy font element (ExtractLegacyFontSize): 1 to 7, or points. */
export function extractLegacyFontSize(attributes: string): number {
  const m = /size\s*=\s*"?(\d+)"?/i.exec(attributes);
  if (m === null) return 0;
  const size = parseInt(m[1] as string, 10);
  const after = m.index + m[0].length;
  const hasPtSuffix = after + 1 < attributes.length && attributes.substring(after, after + 2).toLowerCase() === 'pt';
  if (hasPtSuffix) return size;
  return [0, 8, 10, 12, 14, 18, 24, 36][size] ?? size;
}
