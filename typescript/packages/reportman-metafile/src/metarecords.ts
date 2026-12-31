import { MetaFileVersion, MetaObjectType } from './enums.js';

// The records of the objects of a page of a metafile (MetaRecords.cs). Every engine writes the ones it
// has in memory, and they are not the same (31-12-2026):
//
//   66 bytes   without annotations: Delphi before 2025, and this engine (versions 2.4 and 3.0)
//   74 bytes   with annotations: Delphi in 2025 (version 3.0), and this engine (4.0 and 4.1)
//   75 bytes   and with the HTML flag at the end: Delphi since 2026 (versions 3.0 and 4.1)
//
// In a text, Delphi writes the alignment in four bytes and this engine in two, so what is after it is two
// bytes further. The mark of the page, that was zero and nobody looked at, says now how they are written;
// without it (a metafile of an older version) it is found out from the version and from the records.

/** Record size and offset of the first field after the type byte, by record version (MetaObject). */
export const RECORD_SIZE_3 = 66;
export const RECORD_SIZE_4 = 74;
export const RECORD_SIZE_DELPHI = 75;
export const RECORD_OFFSET_3 = 17;
export const RECORD_OFFSET_4 = 25;

const MARK_RECORDS = 0x524d0000;
const MARK_WIDE = 0x0100;
const MAX_POOL_SIZE = 0x4000000;
const MAX_TWIPS = 2000000;

/** How the records of a page are written. */
export interface RecordLayout {
  /** The bytes of each record. */
  size: number;
  /** Whether the alignment of a text takes four bytes, as Delphi writes it. */
  wide: boolean;
}

/** The mark of a page this engine writes with records of a size. */
export function recordMark(size: number): number {
  return MARK_RECORDS | size;
}

/** The layout of the records at a position of a metafile; undefined if the mark is not valid. */
export function recordLayout(data: Uint8Array, at: number, mark: number, count: number, version: MetaFileVersion): RecordLayout | undefined {
  if ((mark & 0xffff0000) === MARK_RECORDS) {
    const size = mark & 0xff;
    if (size !== RECORD_SIZE_3 && size !== RECORD_SIZE_4 && size !== RECORD_SIZE_DELPHI) return undefined;
    return { size, wide: (mark & MARK_WIDE) !== 0 };
  }
  const old = version <= MetaFileVersion.MetaVersion2_4;
  if (old || count === 0) return { size: old ? RECORD_SIZE_3 : RECORD_SIZE_4, wide: old && areWideTexts(data, at, count) };
  if (version === MetaFileVersion.MetaVersion3_0 && areRecords(data, at, count, RECORD_SIZE_3)) return { size: RECORD_SIZE_3, wide: false };
  let size = RECORD_SIZE_DELPHI;
  if (version === MetaFileVersion.MetaVersion4_0) size = RECORD_SIZE_4;
  else if (count > 1) {
    if (!areRecords(data, at, count, RECORD_SIZE_DELPHI) && areRecords(data, at, count, RECORD_SIZE_4)) size = RECORD_SIZE_4;
  } else if (!isPoolSize(data, at)) size = RECORD_SIZE_4;
  // Delphi writes the version 3.0, and this engine the 4.0 and the 4.1
  return { size, wide: size === RECORD_SIZE_DELPHI || version === MetaFileVersion.MetaVersion3_0 };
}

function int(data: Uint8Array, at: number): number {
  return (data[at] as number) | ((data[at + 1] as number) << 8) | ((data[at + 2] as number) << 16) | ((data[at + 3] as number) << 24);
}

function isKind(data: Uint8Array, at: number): boolean {
  return int(data, at) >>> 0 <= 255;
}

/** Whether what is at a position can be a record of a size. Only the bytes of `end` before are looked at. */
function isRecord(data: Uint8Array, at: number, size: number, end: number): boolean {
  const fields = at + (size === RECORD_SIZE_3 ? RECORD_OFFSET_3 : RECORD_OFFSET_4);
  if (fields + 26 > end) return true;
  for (let i = 0; i < 4; i++) if (Math.abs(int(data, at + i * 4)) > MAX_TWIPS) return false;
  switch (data[fields - 1] as MetaObjectType) {
    case MetaObjectType.Text:
      // The text and the names of its two fonts: a name is never empty
      for (let i = 0; i < 3; i++) {
        const position = int(data, fields + i * 8);
        const length = int(data, fields + i * 8 + 4);
        if (position < 1 || length < 0 || position > MAX_POOL_SIZE || length > MAX_POOL_SIZE) return false;
        if (i === 2 && (length === 0 || length > 1000)) return false;
      }
      return (data[fields + 24] as number) + (data[fields + 25] as number) * 256 <= 1638;
    case MetaObjectType.Draw:
      return isKind(data, fields) && isKind(data, fields + 4) && isKind(data, fields + 12);
    case MetaObjectType.Image:
      return isKind(data, fields + 4);
    case MetaObjectType.Polygon:
      return isKind(data, fields) && isKind(data, fields + 8);
    case MetaObjectType.Export:
    case MetaObjectType.Barcode:
      return int(data, fields) >= 0 && int(data, fields + 4) >= 0;
    default:
      return false;
  }
}

function areRecords(data: Uint8Array, at: number, count: number, size: number): boolean {
  // As the other engines, that read them from a stream: only what records of 66 bytes take
  const end = Math.min(data.length, at + count * RECORD_SIZE_3);
  for (let i = 0; i < count; i++) if (!isRecord(data, at + i * size, size, end)) return false;
  return true;
}

/** Whether the pool of the strings can have the size there is after a single record of 75 bytes. */
function isPoolSize(data: Uint8Array, at: number): boolean {
  if (at + RECORD_SIZE_DELPHI + 4 > data.length) return false;
  const size = int(data, at + RECORD_SIZE_DELPHI);
  if (size < 0 || size > MAX_POOL_SIZE || (size & 1) !== 0) return false;
  const fields = at + RECORD_OFFSET_4;
  if ((data[fields - 1] as MetaObjectType) === MetaObjectType.Text)
    for (let i = 0; i < 3; i++) if ((int(data, fields + i * 8) + int(data, fields + i * 8 + 4) - 1) * 2 > size) return false;
  return true;
}

/** Whether the texts of records of 66 bytes have the alignment in four bytes. */
function areWideTexts(data: Uint8Array, at: number, count: number): boolean {
  // This engine keeps the name of the Linux font after the text, and Delphi the one of the Windows font
  for (let i = 0; i < count; i++) {
    const fields = at + i * RECORD_SIZE_3 + RECORD_OFFSET_3;
    if (fields + 49 > data.length) break;
    if ((data[fields - 1] as MetaObjectType) !== MetaObjectType.Text) continue;
    const last = int(data, fields) + int(data, fields + 4);
    const linuxFirst = int(data, fields + 8) === last;
    const windowsFirst = int(data, fields + 16) === last;
    if (linuxFirst !== windowsFirst) return windowsFirst;
  }
  let wide = false;
  for (let i = 0; i < count; i++) {
    const fields = at + i * RECORD_SIZE_3 + RECORD_OFFSET_3;
    if (fields + 49 > data.length) break;
    if ((data[fields - 1] as MetaObjectType) !== MetaObjectType.Text) continue;
    // The high part of the alignment is always zero: here this engine has the word wrap and right to
    // left. Then the word wrap, or the print step of this engine
    if (data[fields + 44] !== 0 || data[fields + 45] !== 0 || (data[fields + 46] as number) > 1) return false;
    // The print step of Delphi, a byte this engine did not use
    if (data[fields + 48] !== 0) wide = true;
  }
  // Only the word wrap of Delphi, or a print step of 20 characters per inch: what this engine wrote, if
  // nothing says another thing
  return wide;
}
