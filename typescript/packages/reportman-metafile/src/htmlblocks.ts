// The elements that the runs of an HTML text cannot hold (HtmlBlockRewriter of HtmlTextParser.cs):
// lists, headings, links, tables... are rewritten with the ones they can. A run only knows about text
// and its format, not about columns or margins, so an item of a list is a line with its marker and a
// row of a table is a line with its cells one after another.

import type { HtmlElement, HtmlNode, HtmlText } from './htmltext.js';
import { getTextAlign, type HtmlTextAlign, normalizeBackground, removeUnknownFormat, setTextAlign } from './htmlstyle.js';

const CELL_SEPARATOR = ' | ';
const NBSP = '\u00a0';

// Sizes in points of h1 to h6
const HEADING_SIZES = ['18', '16', '14', '12', '11', '10'];

const SUPPORTED_INLINE = new Set(['b', 'strong', 'i', 'em', 'u', 's', 'del', 'strike', 'span', 'font', 'br']);

const BLOCKS = new Set([
  'address', 'article', 'aside', 'blockquote', 'center', 'dd', 'details', 'dl', 'dt', 'fieldset', 'figcaption', 'figure', 'footer', 'form',
  'header', 'legend', 'li', 'main', 'nav', 'pre', 'section', 'summary',
]);

// Their content is not text of the document
const DISCARDED = new Set([
  'audio', 'button', 'canvas', 'hr', 'iframe', 'img', 'input', 'math', 'noscript', 'object', 'script', 'select', 'style', 'svg', 'template',
  'textarea', 'title', 'video',
]);

const isElement = (node: HtmlNode | null | undefined): node is HtmlElement => node !== null && node !== undefined && node.kind === 'element';
const isList = (e: HtmlElement): boolean => e.name === 'ul' || e.name === 'ol';
const isLine = (e: HtmlElement): boolean => e.name === 'p' || e.name === 'div';
const isHeading = (e: HtmlElement): boolean => /^h[1-6]$/.test(e.name);
const elementsOf = (e: HtmlElement): HtmlElement[] => e.children.filter(isElement);

function textContent(node: HtmlNode): string {
  if (node.kind === 'comment') return '';
  if (node.kind === 'text') return node.value;
  let out = '';
  for (const child of node.children) out += textContent(child);
  return out;
}

const hasText = (node: HtmlNode): boolean => textContent(node).trim() !== '';

function containsBreak(e: HtmlElement): boolean {
  return e.children.some((child) => isElement(child) && (child.name === 'br' || containsBreak(child)));
}

function isBlank(node: HtmlNode): boolean {
  if (isElement(node) && (node.name === 'br' || containsBreak(node))) return false;
  return node.kind === 'comment' || !/[^ \t\r\n]/.test(textContent(node));
}

function textsOf(e: HtmlElement, out: HtmlText[] = []): HtmlText[] {
  for (const child of e.children) {
    if (child.kind === 'text') out.push(child);
    else if (child.kind === 'element') textsOf(child, out);
  }
  return out;
}

const attributeOf = (e: HtmlElement, name: string): string => e.attrs.find((a) => a[0] === name)?.[1] ?? '';
const styleOf = (e: HtmlElement): string => attributeOf(e, 'style');

function joinStyles(first: string, second: string): string {
  if (first.length > 0) second = removeUnknownFormat(second);
  return first.length === 0 || second.length === 0 ? first + second : first + ';' + second;
}

function setStyle(e: HtmlElement, style: string): void {
  e.attrs = [...e.attrs.filter((a) => a[0] !== 'style'), ['style', style]];
}

// The style of the container goes first: the last declaration is the one in force
function inheritStyle(e: HtmlElement, containerStyle: string): void {
  if (containerStyle.length > 0) setStyle(e, joinStyles(containerStyle, styleOf(e)));
}

// The formats that the library of CSS of the C# engine does not keep as they are written, before it
// reads them (NormalizeFormat)
function normalizeFormat(parent: HtmlElement): void {
  for (const element of elementsOf(parent)) {
    const style = styleOf(element);
    let normalized = style;
    if (/background/i.test(style)) normalized = normalizeBackground(normalized);
    if (element.name === 'mark' && !normalized.includes('background-color:#')) normalized = joinStyles('background-color:#FFFF00', normalized);
    // Only the blocks have an alignment, and it goes in the style for their lines to inherit it. Not
    // the parts of a table: a row is one line, without columns
    let align: HtmlTextAlign = '';
    if (isLine(element) || isList(element) || isHeading(element) || BLOCKS.has(element.name)) {
      align = getTextAlign(style, attributeOf(element, 'align'));
      if (align === '' && element.name === 'center') align = 'center';
    }
    if (align !== '' || /text-align/i.test(style)) normalized = setTextAlign(normalized, align);
    element.attrs = element.attrs.filter((a) => a[0] !== 'align');
    if (normalized !== style) setStyle(element, normalized);
    normalizeFormat(element);
  }
}

// The library of CSS of the C# engine does not know every alignment: the lines take it as an attribute
function alignLines(parent: HtmlElement): void {
  for (const element of elementsOf(parent)) {
    const align = isLine(element) ? getTextAlign(styleOf(element), '') : '';
    if (align !== '') element.attrs = [...element.attrs, ['align', align]];
    alignLines(element);
  }
}

function collapseBlanks(e: HtmlElement): void {
  for (const text of textsOf(e)) text.value = text.value.replace(/[ \t\r\n]+/g, ' ');
}

function trimLine(line: HtmlElement): void {
  const last = line.children[line.children.length - 1];
  if (isElement(last) && last.name === 'br' && line.children.length > 1) line.children.pop();
  const texts = textsOf(line);
  const first = texts[0];
  if (first === undefined) return;
  first.value = first.value.replace(/^[ \t\r\n]+/, '');
  const end = texts[texts.length - 1] as HtmlText;
  end.value = end.value.replace(/[ \t\r\n]+$/, '');
}

function createElement(name: string, style: string): HtmlElement {
  return { kind: 'element', name, attrs: style.length > 0 ? [['style', style]] : [], children: [] };
}

function moveChildren(source: HtmlElement, name: string, style: string): HtmlElement {
  const target = createElement(name, style);
  target.children = source.children;
  source.children = [];
  return target;
}

function wrapChildren(e: HtmlElement, name: string): void {
  e.children = [moveChildren(e, name, '')];
}

/** An open element of the walk, with the ones around it. */
interface Place {
  parent: HtmlElement;
  outer: Place | null;
}

class BlockRewriter {
  // Lines made here, and which of them come from a list or a table
  private readonly newLines = new Set<HtmlNode>();
  private readonly listOrTableLines = new Set<HtmlNode>();

  rewriteChildren(parent: HtmlElement, listLevel: number, outer: Place | null): void {
    const place: Place = { parent, outer };
    for (const element of elementsOf(parent)) this.rewriteElement(element, listLevel, place);
  }

  private rewriteElement(element: HtmlElement, listLevel: number, place: Place): void {
    const name = element.name;
    if (DISCARDED.has(name)) {
      this.replace(element, [], place);
      return;
    }
    if (isList(element) || name === 'table') {
      collapseBlanks(element);
      this.replaceWithLines(element, isList(element) ? this.listLines(element, listLevel, place) : this.tableLines(element, listLevel, place), place);
      return;
    }

    this.rewriteChildren(element, listLevel, place);
    const heading = /^h([1-6])$/.exec(name);
    if (heading !== null) {
      const size = 'font-size: ' + (HEADING_SIZES[Number(heading[1]) - 1] as string) + 'pt';
      const line = moveChildren(element, 'p', joinStyles(size, styleOf(element)));
      wrapChildren(line, 'b');
      this.replaceWithLines(element, [line], place);
    } else if (isLine(element) || BLOCKS.has(name)) {
      // A div with only supported content is left as it is
      if (!isLine(element) || element.children.some((child) => this.newLines.has(child))) this.replaceWithLines(element, this.splitIntoLines(element), place);
    } else if (!SUPPORTED_INLINE.has(name)) this.replace(element, [moveChildren(element, name === 'ins' ? 'u' : 'span', styleOf(element))], place);
  }

  private listLines(list: HtmlElement, level: number, outer: Place | null): HtmlElement[] {
    const lines: HtmlElement[] = [];
    const ordered = list.name === 'ol';
    const start = /^\s*([+-]?\d+)\s*$/.exec(list.attrs.find((a) => a[0] === 'start')?.[1] ?? '');
    let number = start === null ? 1 : parseInt(start[1] as string, 10);
    const margin = NBSP.repeat(2 + 4 * level);
    const place: Place = { parent: list, outer };
    for (const item of elementsOf(list)) {
      inheritStyle(item, styleOf(list));
      if (isList(item)) {
        lines.push(...this.listLines(item, level + 1, place));
        continue;
      }
      this.rewriteChildren(item, level + 1, place);
      let marker = ordered ? String(number++) + '. ' : '\u2022 ';
      const itemLines = this.splitIntoLines(item);
      if (itemLines.length === 0) itemLines.push(createElement('div', styleOf(item)));
      for (const line of itemLines) {
        // Nested lists and tables have their own margin
        if (!this.listOrTableLines.has(line)) line.children.unshift({ kind: 'text', value: margin + marker });
        marker = NBSP.repeat(marker.length);
      }
      lines.push(...itemLines);
    }
    for (const line of lines) this.listOrTableLines.add(line);
    return lines;
  }

  private tableLines(table: HtmlElement, listLevel: number, outer: Place | null): HtmlElement[] {
    const lines: HtmlElement[] = [];
    // The rows of the table and not the ones of the tables inside it, with the style of their section
    const rows: { row: HtmlElement; section: string }[] = [];
    const findRows = (parent: HtmlElement): void => {
      for (const child of elementsOf(parent)) {
        if (child.name === 'caption' || child.name === 'tr') rows.push({ row: child, section: parent === table ? '' : styleOf(parent) });
        if (child.name !== 'table' && child.name !== 'tr') findRows(child);
      }
    };
    findRows(table);
    // A table without two texts in the same row arranges the page: it is not data to read in one line
    const isData = rows.some(({ row }) => row.name === 'tr' && elementsOf(row).filter(hasText).length > 1);
    for (const { row, section } of rows) {
      inheritStyle(row, joinStyles(styleOf(table), section));
      const cells = row.name === 'caption' ? [row] : elementsOf(row);
      for (const cell of cells) this.rewriteChildren(cell, listLevel, { parent: row, outer });

      let count = cells.length;
      while (count > 0 && !hasText(cells[count - 1] as HtmlElement)) count--;
      if (count === 0) continue;

      if (!isData || row.name === 'caption' || cells.some((cell) => cell.children.some((child) => this.listOrTableLines.has(child)))) {
        for (const cell of cells.filter(hasText)) {
          if (cell !== row) inheritStyle(cell, styleOf(row));
          const cellLines = this.splitIntoLines(cell);
          if (cell.name === 'th') for (const line of cellLines) wrapChildren(line, 'b');
          lines.push(...cellLines);
        }
        continue;
      }

      const rowLine = createElement('div', styleOf(row));
      cells.slice(0, count).forEach((cell, index) => {
        if (index > 0) rowLine.children.push({ kind: 'text', value: CELL_SEPARATOR });
        rowLine.children.push(this.cellText(cell));
      });
      lines.push(rowLine);
    }
    for (const line of lines) this.listOrTableLines.add(line);
    return lines;
  }

  // The content of a cell in one line
  private cellText(cell: HtmlElement): HtmlElement {
    const text = createElement('span', styleOf(cell));
    const breaksToBlanks = (e: HtmlElement): void => {
      e.children = e.children.map((child): HtmlNode => {
        if (!isElement(child)) return child;
        if (child.name === 'br') return { kind: 'text', value: ' ' };
        breaksToBlanks(child);
        return child;
      });
    };
    breaksToBlanks(cell);
    for (const line of this.splitIntoLines(cell)) {
      if (text.children.length > 0) text.children.push({ kind: 'text', value: ' ' });
      text.children.push(moveChildren(line, 'span', styleOf(line)));
    }
    if (cell.name === 'th') wrapChildren(text, 'b');
    return text;
  }

  // The content of a block as lines: its paragraphs, and one more for each text outside them
  private splitIntoLines(block: HtmlElement): HtmlElement[] {
    const style = styleOf(block);
    const lines: HtmlElement[] = [];
    let textLine: HtmlElement | null = null;
    for (const node of block.children) {
      if (isElement(node) && isLine(node)) {
        inheritStyle(node, style);
        lines.push(node);
        textLine = null;
      } else if (textLine !== null || !isBlank(node)) {
        if (textLine === null) {
          textLine = createElement('div', style);
          lines.push(textLine);
        }
        textLine.children.push(node);
      }
    }
    block.children = [];
    for (const line of lines) if (!this.listOrTableLines.has(line)) trimLine(line);
    return lines;
  }

  private replace(element: HtmlElement, nodes: HtmlNode[], place: Place): void {
    const index = place.parent.children.indexOf(element);
    if (index >= 0) place.parent.children.splice(index, 1, ...nodes);
  }

  private replaceWithLines(element: HtmlElement, lines: HtmlElement[], place: Place): void {
    for (const line of lines) this.newLines.add(line);
    const nodes: HtmlNode[] = [...lines];
    if (nodes.length > 0 && this.followsText(element, place)) nodes.unshift(createElement('br', ''));
    this.replace(element, nodes, place);
  }

  // Whether there is text before the node in its line
  private followsText(node: HtmlElement, place: Place): boolean {
    const siblings = place.parent.children;
    let index = siblings.indexOf(node) - 1;
    while (index >= 0 && isBlank(siblings[index] as HtmlNode)) index--;
    if (index < 0) return SUPPORTED_INLINE.has(place.parent.name) && place.outer !== null && this.followsText(place.parent, place.outer);

    let previous: HtmlNode | undefined = siblings[index];
    while (isElement(previous)) {
      if (isLine(previous) || previous.name === 'br') return false;
      previous = previous.children.findLast((child) => !isBlank(child));
    }
    return true;
  }
}

/** Rewrites the unsupported elements of the body of a document, in place. */
export function rewriteBlocks(body: HtmlElement): void {
  normalizeFormat(body);
  new BlockRewriter().rewriteChildren(body, 0, null);
  alignLines(body);
}
