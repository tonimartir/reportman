// The {{expressions}} of an HTML text, with the cases of the C# engine
// (tests/HtmlTextParserTest/interpolation.txt): the value of an expression is a text, printed as it is
// whatever characters it has, and the one of {{{expression}}} is HTML.

import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { Param, ParamType, VariantType } from '@reportman/lib';
import { PdfDevice } from '@reportman/pdf';
import { prepareReport } from '@reportman/engine';
import { LabelItem } from '../src/report/items.js';
import { addLabel, detailOf, newReport } from './build-report.js';

const CASES = new URL('../../../../tests/HtmlTextParserTest/interpolation.txt', import.meta.url);

/** A label with access to the evaluation of its text. */
class TestLabel extends LabelItem {
  evaluate(text: string): string {
    return this.evaluateHtmlExpressions(text);
  }
}

async function interpolate(template: string, value: string): Promise<string> {
  const report = newReport();
  const model = addLabel(detailOf(report), '', { isHtml: true });
  const add = (alias: string, paramType: ParamType, v: NonNullable<Param['value']>): void => {
    const p = new Param();
    p.name = 'TRPPARAM' + String(report.params.length + 1);
    p.alias = alias;
    p.paramType = paramType;
    p.value = v;
    report.params.push(p);
  };
  add('A', ParamType.String, { type: VariantType.String, value });
  add('B', ParamType.String, { type: VariantType.String, value: 'other' });
  add('C', ParamType.String, { type: VariantType.String, value: '#0000ff' });
  add('N', ParamType.Integer, { type: VariantType.Integer, value: 10 });
  add('D', ParamType.String, { type: VariantType.Null, value: null });
  const { runtime } = await prepareReport(report, { device: new PdfDevice() });
  runtime.initializeParams();
  return new TestLabel(runtime, model).evaluate(template);
}

const lines = readFileSync(CASES, 'utf8').split(/\r?\n/);
const cases: [string, string, string][] = [];
lines.forEach((line, i) => {
  if (line.startsWith('> ')) cases.push([line.substring(2), (lines[i + 1] as string).substring(2), (lines[i + 2] as string).substring(2)]);
});

describe('the expressions of an HTML text, the cases of the C# engine', () => {
  it('has cases', () => {
    expect(cases.length).toBeGreaterThan(20);
  });
  it.each(cases)('%s with %s', async (template, value, html) => {
    expect((await interpolate(template, value.replaceAll('\\n', '\n'))).replaceAll('\n', '\\n')).toBe(html);
  });
});
