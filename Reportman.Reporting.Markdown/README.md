# Reportman.Reporting.Markdown

Deterministic conversion of Markdown documents into Reportman reports, and from there to PDF, a Reportman
metafile (`.rpmf`) or JSON. The engine does the pagination: every Markdown block becomes a detail section that
grows and shrinks with its content.

```
input.md ──(Reportman.Reporting.Markdown)──► Report built in code ──(engine)──► MetaFile ──► PDF / .rpmf / .json
```

The same Markdown, images and fonts always give the same PDF bytes.

## Command line: MdToPDF

```
MdToPDF <input.md> [-o|--output <file>] [-f|--format pdf|metafile|json] [--fonts <dir>]... [--quiet]
```

- The format comes from `--format`, else from the output extension (`.pdf`, `.rpmf`, `.json`); by default a PDF
  next to the input.
- `--fonts` adds a folder of TrueType/OpenType fonts.
- Warnings (unsupported syntax, missing images…) go to stderr with their line.
- Exit codes: 0 done, 1 usage, 2 input error (bad front matter, unreadable file), 3 render error.

## Library

```csharp
using Reportman.Reporting.Markdown;

using var conversion = MarkdownConverter.ConvertFile("report.md");   // images relative to the .md folder
File.WriteAllBytes("report.pdf", conversion.RenderPdf());
foreach (var w in conversion.Warnings) Console.Error.WriteLine(w);   // "line 12: image "x.png" was not found…"

// Markdown text, with images supplied by the host (a database, a chat conversation…):
byte[] pdf = MarkdownConverter.ToPdf(markdown, new MarkdownConversionOptions
{
    ResourceResolver = name => store.TryRead(name),                   // null falls back to BaseDirectory
}, out var warnings);

// The metafile and its JSON (Reportman.Drawing.Json):
conversion.SaveMetaFile(stream);
string json = Reportman.Drawing.Json.MetaFileJson.Serialize(conversion.LayOut());
```

`MarkdownConversion.Report` is an ordinary report: it can be saved as `.rep` and opened in the designer.

## Front matter: the look of the document

An optional block at the very top, between two `---` lines, one `key: value` per line (values may be quoted;
`#` starts a comment). Unknown keys are warnings; invalid values are errors with their line.

```markdown
---
title: Quarterly report
author: Sales
page: A4
margin: 2cm
font: Arial
font-size: 10
accent-color: "#1F4E79"
header: "Quarterly report"
footer: "Page {page} of {pages}"
logo: logo.png
---
```

| Key | Default | Meaning |
|---|---|---|
| `title`, `author`, `subject`, `keywords` | — | PDF document information |
| `date` | 2000-01-01 | PDF creation/modification date (fixed by default, for determinism) |
| `page` | `A4` | `A3`, `A4`, `A5`, `Letter`, `Legal` or a size such as `210mm x 297mm` |
| `orientation` | `portrait` | `portrait` or `landscape` |
| `margin`, `margin-top`, `margin-right`, `margin-bottom`, `margin-left` | `2cm` | lengths in `mm`, `cm`, `in` or `pt` |
| `font` | Arial (Windows), Liberation Sans (Linux) | body font family |
| `font-size` | `10` | body size in whole points |
| `mono-font` | Courier New (Windows), Liberation Mono (Linux) | code font family |
| `accent-color` | `#1F4E79` | headings 1-2, links, table header background |
| `text-color` | `#222222` | body text |
| `align` | `left` | `left` or `justify` |
| `header` | none | text at the top right of every page; `{page}` and `{pages}` allowed |
| `logo` | none | image at the top left of every page |
| `footer` | `{page} / {pages}` | text at the bottom of every page; `none` removes it; `{pages}` must be at the end |

## Supported Markdown

| Markdown | Result |
|---|---|
| paragraphs, `**bold**`, `*italic*`, `~~strike~~`, `` `code` `` | text that wraps, and continues on the next page when it does not fit |
| hard line breaks (two spaces or `\` at the end of a line), `<br>` | line break |
| `#` … `######` | headings; a heading always stays on the page of what follows it |
| `-`, `*`, `+`, `1.` lists, nested lists, `- [ ]` / `- [x]` task lists | bullets •, ◦, ▪ by depth; numbers; ☐ ☑ |
| `>` quotes (nested too) | indented, muted text with a bar on the left |
| fenced and indented code | monospaced, on a grey box, line breaks and spaces kept |
| `---` | a horizontal rule |
| pipe tables with `:--`, `:-:`, `--:` | a table with borders; the header row repeats on every page; column widths follow the content |
| `![alt](image.png "Caption")`, `{width=50%}` / `{width=300px}` / `{width=5cm}` | the image, centred, keeping its aspect, never wider than the column nor taller than the page; the title is the caption |
| `[text](https://…)`, `<https://…>` | coloured, underlined text; a block with exactly one link is clickable |
| `<!-- pagebreak -->`, `\pagebreak`, `\newpage` (alone on a line) | a page break |

Images: PNG, JPEG, GIF and BMP, from the folder of the Markdown, from `data:image/...;base64,` URIs, or from the
host's resolver. Images on the internet are not downloaded.

## Limitations

- Raw HTML is shown as text (a warning), except `<br>` and the page-break comment.
- Footnotes, math, definition lists and other extensions are rendered as plain text.
- Links are clickable per block, not per word (the engine has no inline links).
- Only the first header row of a table repeats on each page.
- Background boxes (code) are not repeated on the continuation page of a code block that does not fit on one page.
