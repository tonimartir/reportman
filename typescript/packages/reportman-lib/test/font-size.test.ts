// Font sizes with decimals: the whole points where they always were, and the hundredths of a point apart,
// only when there are any. tests/FontSizeDecimalTest does it with the C# engine.
import { describe, expect, it } from "vitest";
import {
  ChangeObjectOperation, LabelItem, OperationType, PropertyType, Report, UndoCue, hydrateReport, joinFontSize, readReportXml,
  splitFontSize, writeReportXml,
} from "@reportman/lib";

const xml = (itemSize: string, reportSize = "<FONTSIZE type=\"Integer\">10</FONTSIZE>") => `<?xml version="1.0" standalone="no"?>
<!DOCTYPE REPORT_MANAGER_2>
<REPORT>
${reportSize}
<SUBREPORT>
<NAME type="String">SUB</NAME>
<SECTION>
<NAME type="String">SEC</NAME>
<SECTIONTYPE type="Integer">2</SECTIONTYPE>
<COMPONENT>
<NAME type="String">LAB</NAME>
<CLASSNAME type="String">TRPLABEL</CLASSNAME>
${itemSize}
</COMPONENT>
</SECTION>
</SUBREPORT>
</REPORT>
`;
const read = (text: string): Report => readReportXml(new TextEncoder().encode(text));
const labelOf = (report: Report): LabelItem => report.subReports[0]!.sections[0]!.components[0] as LabelItem;

describe("font sizes with decimals", () => {
  it("joins and splits a size", () => {
    expect(joinFontSize(7, 50)).toBe(7.5);
    expect(joinFontSize(7)).toBe(7);
    expect(joinFontSize(7, 100)).toBe(7);
    expect(splitFontSize(9.75)).toEqual({ size: 9, hundredths: 75 });
    expect(splitFontSize(7.996)).toEqual({ size: 8, hundredths: 0 });
    // Not exact in binary
    for (const size of [8.1, 4.35, 1.005 + 0.005, 10.01, 0.07]) expect(joinFontSize(splitFontSize(size).size, splitFontSize(size).hundredths)).toBeCloseTo(size, 9);
  });

  it("reads the hundredths of the item and of the report, and writes them again", () => {
    const text = xml('<FONTSIZE type="Integer" hundredths="5">7</FONTSIZE>', '<FONTSIZE type="Integer" hundredths="50">10</FONTSIZE>');
    const report = read(text);
    expect(labelOf(report).fontSizeDecimal).toBe(7.05);
    expect(labelOf(report).fontSize).toBe(7);
    expect(report.fontSizeDecimal).toBe(10.5);
    const written = writeReportXml(report);
    expect(written).toContain('<FONTSIZE type="Integer" hundredths="5">7</FONTSIZE>');
    expect(written).toContain('<FONTSIZE type="Integer" hundredths="50">10</FONTSIZE>');
    expect(labelOf(read(written)).fontSizeDecimal).toBe(7.05);
  });

  it("writes nothing new without decimals", () => {
    const report = read(xml('<FONTSIZE type="Integer">7</FONTSIZE>'));
    expect(writeReportXml(report)).not.toContain("hundredths");
    expect(JSON.stringify(report.subReports)).not.toMatch(/undredths|fontSizeDecimal/);
    labelOf(report).fontSizeDecimal = 7.5;
    labelOf(report).fontSizeDecimal = 8;
    expect(writeReportXml(report)).not.toContain("hundredths");
  });

  it("ignores a value that is not valid", () => {
    for (const value of ["-5", "100", "0", "x", ""])
      expect(labelOf(read(xml(`<FONTSIZE type="Integer" hundredths="${value}">7</FONTSIZE>`))).fontSizeDecimal).toBe(7);
  });

  it("goes in the JSON of the designer as its two parts", () => {
    const report = read(xml('<FONTSIZE type="Integer" hundredths="50">7</FONTSIZE>'));
    const plain = JSON.parse(JSON.stringify({ subReports: report.subReports }));
    expect(plain.subReports[0].sections[0].components[0]).toMatchObject({ fontSize: 7, fontSizeHundredths: 50 });
    expect(labelOf(hydrateReport(plain)).fontSizeDecimal).toBe(7.5);
  });

  it.each(["fontSize", "FontSize"])("is undone and redone as %s, a single value", (name) => {
    const report = read(xml('<FONTSIZE type="Integer" hundredths="50">7</FONTSIZE>'));
    const cue = (report.undoCue = new UndoCue());
    const label = labelOf(report);
    const operation = new ChangeObjectOperation(OperationType.Modify, cue.getGroupId());
    operation.componentName = label.name;
    operation.componentClass = label.className;
    operation.addProperty(name, PropertyType.Number, 7.5, 9);
    label.fontSizeDecimal = 9;
    cue.addOperation(operation, report);
    cue.undo(report);
    expect(label.fontSizeDecimal).toBe(7.5);
    cue.redo(report);
    expect(label.fontSizeDecimal).toBe(9);
    expect(label.fontSizeHundredths).toBeUndefined();
  });
});
