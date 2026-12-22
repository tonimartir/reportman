// The index fields with a direction ("FIELD DESC") and the sums of a grouped union, value by value:
// the checks of the C# engine (tests/UnionTest). The unions of a whole report run against C# in
// report-parity.test.ts (syn-union-desc and the other syn-union-*).

import { describe, expect, it } from 'vitest';
import { combineAddDataset, indexFieldSort, orderedRows, type UnionContext, type UnionTable, UnionView } from '../src/data/union.js';
import type { StoredValue } from '../src/data/columns.js';
import type { DataColumnType } from '../src/data/host.js';
import { CultureInfo } from '../src/util/culture.js';
import { formatDateTime } from '../src/util/dateformat.js';
import { RpDateTime } from '../src/util/datetime.js';
import { CsDecimal } from '../src/util/decimal.js';

const invariant = CultureInfo.invariant;
const ctx: UnionContext = { culture: CultureInfo.get('es-ES'), invariant, now: RpDateTime.create(2026, 12, 22) };

function table(columns: Record<string, DataColumnType>, ...rows: StoredValue[][]): UnionTable {
  return { columns: Object.entries(columns).map(([name, type]) => ({ name, type, maxLength: -1 })), rows };
}

const text = (rows: readonly (readonly StoredValue[])[]): string => rows.map((r) => r.map(String).join(',')).join(' ');

const numbers = (): UnionTable => table({ K: 'Int32', V: 'String' }, [1, 'a'], [3, 'b'], [2, 'c'], [3, 'd'], [2, 'e'], [4, 'f']);

describe('the index fields of a union', () => {
  it.each([
    [['K'], '1,a 2,c 2,e 3,b 3,d 4,f'],
    [['K DESC'], '4,f 3,b 3,d 2,c 2,e 1,a'],
    [[' k  desc '], '4,f 3,b 3,d 2,c 2,e 1,a'],
    [['K ASC'], '1,a 2,c 2,e 3,b 3,d 4,f'],
    [['K', 'V DESC'], '1,a 2,e 2,c 3,d 3,b 4,f'],
    [['K DESC', 'V DESC'], '4,f 3,d 3,b 2,e 2,c 1,a'],
  ])('%j give the order', (fields, expected) => {
    expect(text(orderedRows(numbers(), fields, ctx))).toBe(expected);
  });

  it('are the name of a column first', () => {
    const total = table({ 'TOTAL DESC': 'Int32', TOTAL: 'Int32' }, [2, 5], [1, 9]);
    expect(text(orderedRows(total, ['TOTAL DESC'], ctx))).toBe('1,9 2,5');
    expect(text(orderedRows(total, ['TOTAL DESC DESC'], ctx))).toBe('2,5 1,9');
    expect(indexFieldSort(total, 'TOTAL DESC')).toBe('[TOTAL DESC]');
    expect(text(new UnionView(total, indexFieldSort(total, 'TOTAL DESC DESC'), ctx).rows)).toBe('2,5 1,9');
    expect(text(orderedRows(table({ 'UNIT PRICE': 'Int32' }, [2], [1]), ['UNIT PRICE'], ctx))).toBe('1 2');
  });

  it('fail when they are not in the union', () => {
    expect(() => orderedRows(numbers(), ['NONE DESC'], ctx)).toThrow("Field 'NONE' not found in the union");
  });

  it('find the rows of a master in a descending view', () => {
    const data = numbers();
    const view = new UnionView(data, ['K DESC', 'V'].map((f) => indexFieldSort(data, f)).join(','), ctx);
    expect(text(view.findRows([3, 'd']))).toBe('3,d');
    expect(text(new UnionView(data, indexFieldSort(data, 'K DESC'), ctx).findRows([3]))).toBe('3,b 3,d');
  });

  it('are the key of a grouped union, whatever their direction', () => {
    const first = table({ K: 'Int32', N: 'Int32' }, [1, 10], [2, 20]);
    const second = table({ K: 'Int32', N: 'Int32' }, [2, 5], [3, 7]);
    expect(text(combineAddDataset(first, second, true, ['K DESC'], 'ALL', '', ctx).rows)).toBe('1,10 2,25 3,7');
  });
});

describe('the sums of a grouped union', () => {
  function sum(type: DataColumnType, a: StoredValue, b: StoredValue, type2 = type): StoredValue {
    const second = table({ K: 'Int32', V: type2 }, [1, b]);
    const { rows } = combineAddDataset(table({ K: 'Int32', V: type }, [1, a]), second, true, ['K'], 'ALL', '', ctx);
    expect(rows.length).toBe(1);
    return rows[0]![1]!;
  }
  const date = (value: StoredValue): string => formatDateTime(value as RpDateTime, 'yyyy-MM-dd HH:mm:ss', invariant);
  const day = RpDateTime.create(2026, 1, 10);
  /** A time of a MyBase file: of 30/12/1899. */
  const time = (hour: number, minute = 0): RpDateTime => RpDateTime.create(1899, 12, 30, hour, minute);

  it('adds numbers and joins texts', () => {
    expect(sum('Int32', 2, 3)).toBe(5);
    expect(sum('Double', 2.5, 3.25)).toBe(5.75);
    expect((sum('Decimal', CsDecimal.fromDouble(2.5), CsDecimal.fromDouble(3.25)) as CsDecimal).toDouble()).toBe(5.75);
    expect(sum('String', 'a', 'b')).toBe('ab');
    expect(sum('Boolean', true, true)).toBe(true);
    expect(sum('Int32', null, 3)).toBe(3);
    expect(sum('Int32', 2, null)).toBe(2);
  });

  it('keeps the first one of two dates', () => {
    expect(date(sum('DateTime', day, RpDateTime.create(2026, 2, 20)))).toBe('2026-01-10 00:00:00');
    expect(date(sum('DateTime', RpDateTime.create(2026, 1, 10, 8, 30), RpDateTime.create(2026, 1, 10, 2)))).toBe('2026-01-10 08:30:00');
  });

  it('moves a date by days or by a time', () => {
    expect(date(sum('DateTime', day, 3, 'Int32'))).toBe('2026-01-13 00:00:00');
    expect(date(sum('DateTime', day, time(2)))).toBe('2026-01-10 02:00:00');
    expect(date(sum('DateTime', time(2), day))).toBe('2026-01-10 02:00:00');
    expect(date(sum('DateTime', time(0), day))).toBe('2026-01-10 00:00:00');
  });

  it('adds times', () => {
    expect(date(sum('DateTime', time(8), time(2, 15)))).toBe('1899-12-30 10:15:00');
    expect(date(sum('DateTime', time(20), time(6)))).toBe('1899-12-30 02:00:00');
    // The TimeOnly of Npgsql
    expect(date(sum('DateTime', RpDateTime.create(1, 1, 1, 8), RpDateTime.create(1, 1, 1, 2, 15)))).toBe('0001-01-01 10:15:00');
    // The text of a TimeSpan
    expect(sum('Object', '08:00:00', '02:15:00')).toBe('10:15:00');
    expect(sum('Object', '20:00:00', '06:00:00.5000000')).toBe('1.02:00:00.5000000');
    expect(sum('Object', '1.02:00:00', '-02:00:01')).toBe('23:59:59');
    expect(sum('Object', '01:00:00', '-1.00:00:00')).toBe('-23:00:00');
  });

  it('keeps the first one of two images or identifiers', () => {
    expect(sum('Binary', new Uint8Array([1, 2]), new Uint8Array([3]))).toEqual(new Uint8Array([1, 2]));
    const id = '11111111-1111-1111-1111-111111111111';
    expect(sum('Object', id, '22222222-2222-2222-2222-222222222222')).toBe(id);
  });
});
