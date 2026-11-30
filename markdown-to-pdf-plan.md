# Markdown to PDF with the Reportman engine — implementation plan

> **Owner:** Toni Martir
> **Date written:** 2026-11-30
> **Status:** built and tested (2026-11-30), on branch `feature/markdown-to-pdf`, not merged into `main` yet. See "Status" at the end.

## Goal

A deterministic conversion from a Markdown file to a Reportman report built in code, which the existing
engine paginates into a `MetaFile` and exports to PDF. Same input + same fonts = same output, byte for byte.

```
input.md ──(Reportman.Reporting.Markdown: Markdig + fixed rules)──► Report (in memory, never edited by hand)
   ──(existing engine, TwoPass)──► MetaFile ──► PDF        (PrintOutPDFFreeType, already done)
                                           ├──► .rpmf      (MetaFile.SaveToStream)
                                           └──► .json      (Reportman.Drawing.Json, new)
```

Decisions already taken (Toni, 2026-11-30):

- The look of the document comes **only from the .md** (its front matter). No base .rep template.
- The pagination is the engine's: every Markdown block becomes a section that grows and shrinks with its
  content (`AutoExpand` + `AutoContract`). A subreport without dataset prints its detail sections once, in order.
- Everything lives in this repo, in English, and is independent of Reportman.AI.
- A new console app, `MdToPDF`, writes PDF, metafile or JSON.

## Projects

| Project | Kind | Depends on | Purpose |
|---|---|---|---|
| `Reportman.Reporting.Markdown` | library, net8.0;net9.0;net10.0 | Reportman.Reporting, Reportman.Drawing, Markdig 1.3.1 | Markdown + front matter → `Report` |
| `Reportman.Drawing.Json` | library, net8.0;net9.0;net10.0 | Reportman.Drawing, Newtonsoft.Json 13.0.4 | `MetaFile` → JSON, same schema as `typescript/tools/golden-cs` (`MetaFileJson`) |
| `MdToPDF` | console, net9.0;net10.0 | the two above, Reportman.Drawing.CrossPlatform | the command line |
| `tests/MdToPDFTest` | console test ([PASS]/[FAIL], like the other `tests/*`) | the above, PdfPig 0.1.15 | the checks |

The libraries and the console go into `reportman.sln`; the test project stays out of it, like the other tests.

### Public API (sketch)

```csharp
var result = MarkdownReportBuilder.Build(markdownText, new MarkdownReportOptions
{
    BaseDirectory = "folder of the .md",          // relative images are read from here
});
Report report = result.Report;                    // ready to run: TwoPass, fonts, page setup
IReadOnlyList<MarkdownWarning> w = result.Warnings; // unsupported syntax, missing images… (line numbers)

string json = MetaFileJson.Serialize(report.MetaFile, indented: true);
```

### Command line

```
MdToPDF <input.md> [-o|--output <file>] [-f|--format pdf|metafile|json] [--fonts <dir>]... [--quiet]
```

- The format comes from `--format`, else from the output extension (`.pdf`, `.rpmf`, `.json`); default: PDF
  next to the input.
- `--fonts` adds a folder to `FontInfoFt.ExtraFontDirectories` (and to fontconfig on Linux).
- Warnings go to stderr. Exit codes: 0 done, 1 usage, 2 input error (front matter, unreadable file), 3 render error.

## Front matter (the only source of the look)

Optional YAML-like block at the top (`---` … `---`), parsed by our own strict reader (`key: value`, quoted
strings, numbers with units). Unknown keys → warning; invalid values → error with the line number.

| Key | Default | Meaning |
|---|---|---|
| `title`, `author`, `subject`, `keywords` | — | PDF document info |
| `date` | fixed 2000-01-01 | PDF creation/modification date (fixed by default: determinism) |
| `page` | `A4` | `A4`, `A3`, `A5`, `Letter`, `Legal` or `210mm x 297mm` |
| `orientation` | `portrait` | `portrait` / `landscape` |
| `margin`, `margin-top/right/bottom/left` | `2cm` | `mm`, `cm`, `in`, `pt` |
| `font`, `font-size` | Arial / Liberation Sans, 10.5pt | body font (same family for Windows and Linux when given) |
| `mono-font` | Courier New / Liberation Mono | code |
| `accent-color` | `#1F4E79` | headings, links, table header |
| `header` | none | text at the top of every page; `{page}` and `{pages}` allowed |
| `logo` | none | image at the top left of every page |
| `footer` | `{page} / {pages}` | `none` removes it; `{pages}` only at the end (see below) |

## Mapping rules

Units are twips (1440 per inch). Every section: `AutoExpand = AutoContract = true` (both, or AutoContract caps
the height at the section width), width = page width − left − right margin (the layout ignores `RightMargin`).
New detail sections are inserted after `LastDetail` (`AddDetail` inserts *before* the first one).

| Markdown | Report |
|---|---|
| paragraph | detail section with one `ExpressionItem`: `IsHtml`, `MultiPage`, `WordWrap`, embedded font; space after |
| emphasis, strong, strike, inline code | `<i>`, `<b>`, `<s>`, `<span style="font-family:mono">` — only tags the engine keeps (it deletes unknown tags *with* their text) |
| line break | `<br>`; soft breaks become spaces (the engine does not collapse whitespace) |
| `#`…`######` | section with a bold, larger text; keep-with-next: `BeginPageExpression = "FREE_SPACE_TWIPS<n"` (heading + three lines) |
| bullet / ordered / task list | one section per item: marker `LabelItem` (•, ◦, ▪ by depth; `n.`; ☐ ☑) + text at the indent of its depth |
| block quote | indented text and a left bar (`ShapeItem` VertLine, `Align = TopBottom`, so it does not make the section grow) |
| fenced / indented code | plain text (`IsHtml = false`), mono font, `MultiPage`, grey rectangle behind (`Align = AllClient`) |
| `---` (thematic break) | `ShapeItem` HorzLine |
| `<!-- pagebreak -->` or `\pagebreak` | `SkipPage` on the previous section |
| table (pipe) | its **own top-level subreport**: group header with `PageRepeat` (header row repeats on each page), one detail section per row, empty group footer. Cells: `ExpressionItem` with wrap + a rectangle per cell stretched to the row height. Column widths: proportional to the content length, clamped; alignment from `:--`, `:-:`, `--:` |
| image | `ImageItem`, embedded bytes, box computed from the pixel size (own PNG/JPEG/GIF/BMP header reader) and drawn `Stretch` (identical in every driver); `{width=50%}` attribute; clamped to the page; title → caption |
| link | coloured, underlined text; when it is the block's only link, `AnnotationExpression = "'URL:…'"` makes the block clickable (the engine has no per-word links) |
| raw HTML | shown as text (warning), except `<br>` and the page-break comment |
| anything else (footnotes, math…) | text as written + warning |

Page header and footer sections are `Global = true` (the document is several subreports once there are tables;
non-global footers would end the page at each switch) and the footer is `ForcePrint = true` (else it is skipped
on the last page). "Page X of N": `PAGECOUNT` only works as the whole expression of its own item, so the
footer is split in two items (`'…'+STR(PAGE)+'…'` right-aligned, then `PAGECOUNT` left-aligned) and the report
runs with `TwoPass = true`.

Escaping: `'` → `''` in expression literals; `<`, `>`, `&` → entities, inside a tag so the HTML parser decodes
them; `{{` is evaluated in HTML items, so it is broken up; code blocks build their newlines with character codes.

## Phases (one commit each)

0. **Set-up.** Branch `feature/markdown-to-pdf` from an up-to-date `main`. Empty projects, solution, build green.
1. **JSON and the console skeleton.** `Reportman.Drawing.Json`; `MdToPDF` with the three outputs on a trivial
   report; first test.
2. **Text.** Front matter, page set-up, paragraphs, inline formatting, headings with keep-with-next, header and
   footer with page X of N.
3. **Blocks.** Lists, quotes, code, rules, page breaks, links.
4. **Tables and images.**
5. **Hardening.** A paragraph and a table longer than a page (nothing lost, header repeated), Unicode (ñ, €,
   CJK, emoji fallback), escaping (`'`, `{{`, `<`), empty document, bad front matter, missing image, and
   determinism (two runs → identical PDF and JSON bytes).
6. **Docs and sample.** `README.md` in `Reportman.Reporting.Markdown` (syntax, front matter, API, CLI), a sample in
   `samples/markdown/`, this plan's status updated.

Each phase: build, run `tests/MdToPDFTest`, look at the produced PDF pages, then commit.

## Rules for the autonomous run

- English everywhere: code, comments, docs, commit messages. No AI attribution in commits.
- Commits on the branch only; no push, no publishing.
- New files plus `reportman.sln`. If an engine bug blocks a rule, fix the cause in the engine in its own commit
  with its own test, and list it in the status below for review.
- No windows: no designer, no preview app; checks are console runs and the PDF itself.

## Out of scope for now

Reportman.AI (the chat tool that would use this), JSON → MetaFile (JSON as input), tables fed from
`.jsonl`/`.csv` data (in-memory `DataViewOverride`), table of contents, footnotes, PNG output, the Delphi
engine, NuGet packages.

## Engine facts this plan relies on (read, not yet run)

- Building a report in code: `tests/HtmlMultiPageExtentTest/Program.cs`; set `Report` before `Name`.
- A section that does not fit moves to the next page; a single section taller than a page needs `MultiPage`
  text (a non-MultiPage text is measured as split but printed whole: `ExpressionItem.FForcedPartial` is never set).
- The Skia bitmap driver is approximate (no HTML, no wrap in `TextExtent`): it is not used.
- `PrintOutPDFFreeType` embeds every text as a subset TrueType with ToUnicode, with glyph fallback to other
  installed fonts; Windows uses `WFontName`, Linux `LFontName`.

## Status

Built on 2026-11-30, phases 0-6, on branch `feature/markdown-to-pdf` (not merged into `main` yet):

- `Reportman.Reporting.Markdown`, `Reportman.Drawing.Json` and `MdToPDF`, in `reportman.sln`; usage in
  `Reportman.Reporting.Markdown/README.md`; sample in `samples/markdown/sample.md`.
- `tests/MdToPDFTest`: 83 checks, all passing (`dotnet run --project tests/MdToPDFTest`).
- Markdig is 0.37.0, the version the Reportman AI suite uses, so a host referencing both gets no downgrade.

Changes from the plan, found while building:

- **Keep-with-next reserves the first part of the next block**, not three lines: a paragraph splits (two lines are
  enough), but a table header with its first row or a whole image does not. The test proves it with a control that
  removes the rule: with a table or an image after the heading, some layouts leave the heading alone.
- **Bottom padding of boxes** (code, table cells) is a last line of 3 points: the engine has no padding and an item
  aligned to the bottom does not make its section grow.
- **The space before the page count** in "Page X of N" is a gap: a right-aligned text loses its trailing space.
- **Table cells and headings are not MultiPage**: a row never splits (its borders would not repeat on the next page).
- **The library is `Reportman.Reporting.Markdown`**, not `Reportman.Markdown`: that namespace hid Markdig's `Markdown`
  class from every caller whose namespace starts with `Reportman`.
- **`ReadFiles = false`**: a server reads images only through its resolver (no file of the machine outside its rules).
- **Image file names with spaces** (`![Chart](Sales of May.png)`, as a language model wrote it in an end-to-end test)
  are read as images: the destination is wrapped in `<…>` before parsing, outside fenced code; image syntax that is still
  not recognized is a warning.
- **Windows needs the ICU native library** (`Icu4c.Win.Min`) for icu.net, which the engine uses for bidirectional text:
  hosts must reference it (MdToPDF does; the Reportman AI chat does through its tools library).

Engine change, in its own commit, for review:

- `EvalParser`: string literals are built with a `StringBuilder`. Appending char by char was quadratic; a code block
  of 1500 lines took 12 s, now 3 s. EvalSumTest, ParamsTest, HtmlMultiPageExtentTest and HtmlBlankLineTest pass.

Used by the Reportman AI chat (desktop and web) as the `markdown_a_pdf` tool, built and tested end to end on
2026-11-30 (ReportmanAI repo, `docs/markdown-a-pdf-en-el-chat.md`). The ReportmanAI tools library references this project:
merge this branch into `main` before anything that builds ReportmanAI with this repo's `main` (the macOS desktop build).
