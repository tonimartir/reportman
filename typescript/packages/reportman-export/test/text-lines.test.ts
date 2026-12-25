// The lines of the text device, with the cases of tests/EscPosReceiptTest/TextLineChecks.cs of the C#
// engine: texts that do not fit, that overlap or that take several lines, long rolls, the line
// spacing of the TM-88, the columns in UTF-8, and the underline and the red alone.

import { describe, expect, it } from 'vitest';
import { MetaFile, MetaPage, PDFFontType, PrintStepType, TextAlignType, TextAlignVerticalType } from '@reportman/metafile';
import { TextDevice } from '../src/text.js';

const COL = 120; // one column at 12 cpi (10 points)
const TM = 'EPSONTM88II';

interface Text {
  value: string;
  col?: number;
  row?: number;
  width?: number;
  rows?: number;
  style?: number;
  color?: number;
  right?: boolean;
  center?: boolean;
  cut?: boolean;
}

function print(driver: string, rows: number, lpi: number, ...texts: Text[]): Buffer {
  const row = 144000 / lpi;
  const meta = new MetaFile();
  meta.linesPerInch = lpi;
  meta.customX = 38 * COL;
  meta.customY = rows * row;
  const page = new MetaPage(meta);
  page.pageDetail.custom = true;
  page.pageDetail.customWidth = meta.customX;
  page.pageDetail.customHeight = meta.customY;
  for (const t of texts)
    page.drawText((t.col ?? 0) * COL, (t.row ?? 0) * row, (t.width ?? 10) * COL, (t.rows ?? 1) * row, t.value, 'Arial', 'Helvetica', 10, 0,
      t.color ?? 0, 0xffffff, true, t.style ?? 0, PDFFontType.Helvetica, t.right ? TextAlignType.Right : t.center ? TextAlignType.Center : TextAlignType.Left,
      TextAlignVerticalType.Top, false, false, t.cut ?? false, PrintStepType.BySize);
  meta.pages.add(page);
  const device = new TextDevice({ driver });
  device.print(meta);
  return Buffer.from(device.printResult);
}

/** The lines without their escape codes. */
function said(bytes: Buffer, encoding: 'latin1' | 'utf8' = 'latin1'): string[] {
  const clean: number[] = [];
  for (let i = 0; i < bytes.length; i++) {
    const b = bytes[i]!;
    if (b === 28) i += 4 + bytes[i + 3]!;
    else if (b === 27) {
      const c = String.fromCharCode(bytes[++i]!);
      if ('!t3-rxUCJ'.includes(c)) i++;
      else if (c === 'p') i += 3;
    } else if (b >= 32 || b === 10) clean.push(b);
  }
  return Buffer.from(clean).toString(encoding).split('\n').map((l) => l.trimEnd());
}

const first = (...texts: Text[]): string => said(print(TM, 4, 600, ...texts))[0]!;

describe('a text that does not fit', () => {
  it.each<[string, Text, string]>([
    ['ends with its box, with the last letter that fits', { value: 'ABCDE', width: 3 }, 'ABC'],
    ['to the right, stays in its box', { value: 'ABCDE', col: 4, width: 3, right: true }, '    ABC'],
    ['centered, stays in its box', { value: 'ABCDE', col: 4, width: 3, center: true }, '    ABC'],
    ['without the spaces beyond the box', { value: 'AB   CD', width: 4 }, 'AB'],
    ['is written whole when it is a figure', { value: '120', width: 2 }, '120'],
    ['or a date', { value: '25/12/2026', width: 7 }, '25/12/2026'],
    ['also when it is clipped', { value: '120', width: 2, cut: true }, '120'],
    ['to the right, starts before its box', { value: '120', col: 4, width: 2, right: true }, '   120'],
    ['to the right, never before the paper', { value: '1234567', col: 1, width: 2, right: true }, '1234567'],
    ['is cut at the edge of the paper', { value: '12345', col: 35, width: 3 }, ' '.repeat(35) + '123'],
  ])('%s', (_name, text, expected) => expect(first(text)).toBe(expected));

  it('leaves alone the amount beside it, line by line', () => {
    expect(first({ value: 'Parmigiano Reggiano 24 Months', width: 23 }, { value: '159.00', col: 24, width: 8, right: true })).toBe('Parmigiano Reggiano 24    159.00');
    expect(said(print(TM, 4, 600, { value: 'ABCD\n1234\nab', width: 3, rows: 3 })).slice(0, 3)).toEqual(['ABC', '1234', 'ab']);
  });
});

describe('texts one over the other', () => {
  const letters = { value: 'ABCDEFGHIJ' };
  const xy = { value: 'xy', col: 3, width: 2 };
  it.each<[string, Text[], string]>([
    ['DUO DE FOIE and -1', [{ value: ' DUO DE FOIE', col: 1, width: 14 }, { value: '-1', width: 2 }], '-1DUO DE FOIE'],
    ['one inside the other', [letters, xy], 'ABCxyFGHIJ'],
    ['the long one last', [xy, letters], 'ABCDEFGHIJ'],
    ['on the same column', [letters, { value: 'xy', width: 2 }], 'xyCDEFGHIJ'],
    ['three', [letters, xy, { value: '12', col: 4, width: 2 }], 'ABCx12GHIJ'],
    ['an empty one inside', [letters, xy, { value: '\n\n', col: 5, width: 2, rows: 3 }], 'ABCxyFGHIJ'],
  ])('%s: each column once', (_name, texts, expected) => expect(first(...texts)).toBe(expected));

  it('keeps the style on both sides', () => {
    const on = '\x1bE';
    const off = '\x1b-\x00\x1bF\x1b5';
    expect(print('EPSON-ESCP', 4, 600, { ...letters, style: 1 }, xy).toString('latin1')).toContain(`${on}ABC${off}xy${on}FGHIJ${off}\r`);
  });
});

it('measures every line of a clipped text with word wrap', () => {
  const device = new TextDevice({ driver: TM });
  const meta = new MetaFile();
  meta.linesPerInch = 600;
  meta.customX = 38 * COL;
  meta.customY = 4800;
  device.newDocument(meta);
  const text = { text: 'aaaa bbbb cccc dddd', lFontName: '', wFontName: '', fontSize: 10, fontRotation: 0, fontStyle: 0, fontColor: 0,
    type1Font: PDFFontType.Helvetica, cutText: true, alignment: 0, wordWrap: true, rightToLeft: false, printStep: PrintStepType.BySize, isHtml: false };
  const measure = (rows: number, cutText = true): number => device.textExtent({ ...text, cutText }, { x: 5 * COL, y: rows * 240 }).y;
  expect([measure(4), measure(9), measure(2), measure(2, false)]).toEqual([960, 960, 480, 960]);
});

describe('a page of 700 lines', () => {
  const texts = [{ value: 'PRIMERA' }, { value: 'ULTIMA', row: 699 }];
  it.each([TM, 'EPSONTM88UTF8CUT', 'EPSONTMU210', 'PLAIN'])('is printed whole with %s', (driver) => {
    const lines = said(print(driver, 700, 600, ...texts));
    expect([lines[0], lines[699]]).toEqual(['PRIMERA', 'ULTIMA']);
  });
  it.each(['EPSON', 'EPSON-ESCP', 'EPSON-ESCPQ', 'EPSON-MASTER', 'IBMPROPRINTER', 'HP-PCL'])('raises the error with %s', (driver) => {
    expect(() => print(driver, 700, 600, ...texts)).toThrow('255');
  });
});

it.each([TM, 'EPSONTM88IICUT', 'EPSONTM88CP850', 'EPSONTM88CP858CUT', 'EPSONTM88UTF8'])('sets the line spacing of %s in 1/360 of an inch', (driver) => {
  expect(print(driver, 4, 900, { value: 'x' }).includes(Buffer.from([27, 0x33, 40]))).toBe(true);
  expect(print(driver, 4, 600, { value: 'x' }).includes(Buffer.from([27, 0x32]))).toBe(true);
});

it.each([
  [TM, 800, [27, 0x33, 45]],
  ['EPSONTMU210', 800, [27, 0x33, 18]],
  ['EPSONTMU210CUT', 900, [27, 0x33, 16]],
  ['EPSON', 800, [27, 0x30]],
])('sets the line spacing of %s at %i', (driver, lpi, code) => {
  expect(print(driver, 4, lpi, { value: 'x' }).includes(Buffer.from(code))).toBe(true);
});

it('counts the columns in characters', () => {
  const texts = [{ value: 'CAFÉ PIÑA', width: 12 }, { value: '1,50 €', col: 30, width: 8 }];
  expect(said(print('EPSONTM88UTF8', 4, 600, ...texts), 'utf8')[0]).toBe('CAFÉ PIÑA'.padEnd(30) + '1,50 €');
  expect(said(print('EPSONTM88CP858', 4, 600, ...texts))[0]!.indexOf('1,50')).toBe(30);
});

describe('the styles alone', () => {
  it('underlines', () => {
    expect(print('EPSON-ESCP', 4, 600, { value: 'solo', style: 4 }).toString('latin1')).toContain('\x1b-\x01solo\x1b-\x00');
  });
  it.each([[TM, 0], ['EPSONTM88UTF8', 0], ['EPSONTMU210', 1], ['EPSON-MASTER', 0]])('go in ESC ! with %s', (driver, step) => {
    const out = print(driver, 4, 600, { value: 'neg', style: 1, width: 4 }, { value: 'sub', col: 5, style: 4, width: 4 }, { value: 'dos', col: 10, style: 5, width: 4 }).toString('latin1');
    const esc = (n: number): string => '\x1b!' + String.fromCharCode(n);
    for (const [bits, text] of [[8, 'neg'], [128, 'sub'], [136, 'dos']] as const) expect(out).toContain(esc(step | bits) + text + esc(step));
  });
  it('prints in red, and then in black', () => {
    const texts = [{ value: 'rojo', color: 0x0000ff }, { value: 'azul', row: 1, color: 0xff0000 }, { value: 'blanco', row: 2, color: 0xffffff }];
    const out = print('EPSONTMU210', 4, 600, ...texts).toString('latin1');
    expect(out).toContain('\x1br\x01rojo\x1br\x00');
    expect(out.split('\x1br\x01').length).toBe(2);
  });
  it('changes nothing in a printer without red', () => {
    expect(print(TM, 4, 600, { value: 'rojo', color: 0x0000ff })).toEqual(print(TM, 4, 600, { value: 'rojo' }));
  });
});
