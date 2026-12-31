// The metafiles of every engine and version: fixtures/engines has the ones Delphi (.del) and C# (.net) write
// today, and as their older versions wrote them (without the mark that says how the records are, and the
// records of Delphi in 2025 and before). expected.txt is what both engines read in each one of them:
// tests/metafile_engines_test in the Delphi repository and tests/MetafileEnginesTest read the same.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { MetaObjectDraw, MetaObjectImage, MetaObjectText, fontSizeText, readRpmf, writeRpmf } from '../src/index.js';

const folder = path.join(path.dirname(fileURLToPath(import.meta.url)), 'fixtures/engines');
const bit = (v: boolean): string => (v ? '1' : '0');

function dump(bytes: Uint8Array): string[] {
  const meta = readRpmf(bytes);
  const pages = [...Array(meta.pages.count).keys()].map((i) => meta.pages.get(i));
  const lines = [`pages ${pages.length} author ${meta.docAuthor ?? ''} files ${meta.embeddedFiles.length}`];
  for (const page of pages) {
    lines.push('page ' + page.objects.length);
    for (const o of page.objects) {
      let s = `${o.metaType} ${o.top} ${o.left} ${o.width} ${o.height}`;
      if (o instanceof MetaObjectText)
        s +=
          ` ${page.getText(o).replaceAll('\r', '').replaceAll('\n', '~')}|${page.getWFontNameText(o)}|${page.getLFontNameText(o)} ${fontSizeText(o.fontSizeDecimal)}` +
          ` r${o.fontRotation} s${o.fontStyle} t${o.type1Font} c${o.fontColor} b${o.backColor} tr${bit(o.transparent)} cut${bit(o.cutText)} al${o.alignment}` +
          ` ww${bit(o.wordWrap)} rtl${bit(o.rightToLeft)} ps${o.printStep} html${bit(o.isHtml)}`;
      else if (o instanceof MetaObjectDraw) s += ` ${o.drawStyle} ${o.brushStyle} ${o.brushColor} ${o.penStyle} ${o.penWidth} ${o.penColor}`;
      else if (o instanceof MetaObjectImage)
        s += ` ${o.copyMode} ${o.drawImageStyle} ${o.dpiRes} ${bit(o.previewOnly)} ${o.streamPos} ${o.streamSize} ${bit(o.sharedImage)}`;
      if (o.annotationS > 0) s += ' note ' + page.getAnnotationText(o);
      lines.push(s);
    }
  }
  return lines;
}

const expected = new Map<string, string[]>();
for (const section of fs.readFileSync(path.join(folder, 'expected.txt'), 'utf8').split(/^# /m).slice(1)) {
  const [name, ...lines] = section.trimEnd().split(/\r?\n/);
  expected.set(name!, lines);
}

describe('the metafiles of every engine and version', () => {
  it('has them all', () => {
    expect([...expected.keys()].sort()).toEqual(fs.readdirSync(folder).filter((f) => f.endsWith('.rpmf')).sort());
  });
  it.each([...expected.keys()])('reads %s', (name) => {
    const bytes = new Uint8Array(fs.readFileSync(path.join(folder, name)));
    expect(dump(bytes)).toEqual(expected.get(name));
    // Written again by this engine, it says the same
    expect(dump(writeRpmf(readRpmf(bytes)))).toEqual(expected.get(name));
  });
});
