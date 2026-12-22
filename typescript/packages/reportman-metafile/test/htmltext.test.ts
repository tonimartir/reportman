// The HTML of a text as runs, with the cases of the C# engine (tests/HtmlTextParserTest/cases.txt)
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { HtmlTextParser } from '../src/index.js';

const CASES = new URL('../../../../tests/HtmlTextParserTest/cases.txt', import.meta.url);

function describeRuns(html: string): string {
  return HtmlTextParser.parse(html, 'Def')
    .map((run) => {
      const format: string[] = [];
      const style = (run.bold ? 'B' : '') + (run.italic ? 'I' : '') + (run.underline ? 'U' : '') + (run.strikeOut ? 'S' : '');
      if (style !== '') format.push(style);
      if (run.fontFamily !== 'Def') format.push('f=' + String(run.fontFamily));
      if (run.hasFontSize) format.push('z=' + String(Math.round(run.fontSize * 100) / 100));
      if (run.hasColor) format.push('c=' + run.color.toString(16).toUpperCase().padStart(6, '0'));
      if (run.hasBackColor) format.push('b=' + run.backColor.toString(16).toUpperCase().padStart(6, '0'));
      if (run.align !== '') format.push('a=' + run.align);
      return '[' + run.text.replaceAll('\n', '\\n') + (format.length > 0 ? '{' + format.join(' ') + '}' : '') + ']';
    })
    .join('');
}

const cases: [string, string][] = [];
const addCases = (file: URL, mark: string): void => {
  const lines = readFileSync(file, 'utf8').split(/\r?\n/);
  lines.forEach((line, i) => {
    if (line.startsWith(mark)) cases.push([line.substring(2), (lines[i + 1] as string).substring(2)]);
  });
};
addCases(CASES, '> ');
// The HTML that the expressions of a text give (reportman-engine/test/html-interpolation.test.ts)
addCases(new URL('interpolation.txt', CASES), '= ');

describe('HtmlTextParser, the cases of the C# engine', () => {
  it('has cases', () => {
    expect(cases.length).toBeGreaterThan(100);
  });
  it.each(cases)('%s', (html, runs) => {
    expect(describeRuns(html.replaceAll('\\n', '\n'))).toBe(runs);
  });
});
