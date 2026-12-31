import { TestBed } from "@angular/core/testing";
import { MATERIAL_ANIMATIONS } from "@angular/material/core";
import { LabelItem, PropertyType, Report, UndoCue } from "@reportman/lib";
import { DesignUtils } from "../models/design-utils";
import { TranslationService } from "../services/translator.service";
import { PresentacionService } from "../shell/presentacion.service";
import { ObjectInspectorComponent, PropertyTypeDesign, PropertyValue } from "./object-inspector.component";

/** The size of a font can have decimals: its whole points and its hundredths are one cell and one undo value. */
describe("The font size in the object inspector", () => {
  let report: Report;
  let labels: LabelItem[];
  let inspector: ObjectInspectorComponent;

  const cell = () => ((inspector as any).properties as PropertyValue[]).find((p) => p.name === "fontSize")!;
  const type = (size: number) => {
    cell().valueDoubleTmp = size;
    cell().commitValue();
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [{ provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } }],
    });
    await TestBed.inject(TranslationService).setLang("es");
    report = new Report();
    report.undoCue = new UndoCue();
    labels = ["LABEL1", "LABEL2"].map((name) => {
      const label = new LabelItem();
      label.name = name;
      label.className = "TRPLABEL";
      report.components.set(name, label);
      return label;
    });
    inspector = new ObjectInspectorComponent(
      { getSelectedReportItems: () => labels.map((item) => ({ item })), canvas: { requestRenderAll: () => undefined } } as any,
      TestBed.inject(TranslationService),
      {} as any,
      {} as any,
      TestBed.inject(PresentacionService),
      {} as any
    );
    inspector.reportEditor = { report, designPreferences: { MeaureUnit: 0 }, refreshSubReport: () => undefined } as any;
  });
  afterEach(() => TestBed.resetTestingModule());

  it("takes decimals, as one undo step for each item", () => {
    inspector.loadObject();
    expect(cell().type).toBe(PropertyTypeDesign.Number);
    expect(cell().value).toBe(10);
    type(7.5);
    for (const label of labels) expect([label.fontSize, label.fontSizeHundredths]).toEqual([7, 50]);
    const operation = report.undoCue!.undoOperations.at(-1)!;
    expect(operation.properties).toEqual([{ propertyName: "fontSize", propertyType: PropertyType.Number, oldValue: 10, newValue: 7.5 }]);
    report.undoCue!.undo(report);
    for (const label of labels) expect(label.fontSizeDecimal).toBe(10);
    report.undoCue!.redo(report);
    for (const label of labels) expect(label.fontSizeDecimal).toBe(7.5);
  });

  it("records a size without decimals as an integer, as always", () => {
    inspector.loadObject();
    type(12);
    const operation = report.undoCue!.undoOperations.at(-1)!;
    expect(operation.properties[0].propertyType).toBe(PropertyType.Integer);
    expect(labels[0].fontSizeHundredths).toBeUndefined();
  });

  it("keeps two decimals, and draws the text with them", () => {
    inspector.loadObject();
    type(9.754);
    expect(labels[0].fontSizeDecimal).toBe(9.75);
    expect(DesignUtils.getTextDataFromComponent(labels[0], report).fontSize).toBe((9.75 * 96) / 72);
  });

  it("shows nothing for items of different sizes", () => {
    labels[1].fontSizeDecimal = 10.5;
    inspector.loadObject();
    expect(cell().value).toBeUndefined();
  });
});
