---
title: Reportman Markdown sample
author: Reportman
header: "Reportman Markdown sample"
footer: "Page {page} of {pages}"
accent-color: "#1F4E79"
---

# Reportman Markdown sample

This document is converted to PDF by **MdToPDF** with the Reportman engine:
`MdToPDF sample.md -o sample.pdf`. Every block below becomes a section that grows with its content, and the
engine paginates. See [Reportman](https://reportman.es).

## Text

Paragraphs wrap and continue on the next page when they do not fit. Inline formatting: **bold**, *italic*,
***both***, ~~strike-out~~ and `inline code`. Accents and symbols: ñ, á, ü, ç, €, «quotes», “quotes”, → ±.

## Lists

- A bullet
- Another bullet with **bold** text
  - A nested bullet
  - Another nested bullet
- The last bullet

1. First step
2. Second step
3. Third step

- [x] A task that is done
- [ ] A task that is pending

## Quote and code

> A quote is indented, muted, and has a bar on its left side. It can span several lines, and the bar follows
> the whole block.

```csharp
using var conversion = MarkdownConverter.ConvertFile("report.md");
File.WriteAllBytes("report.pdf", conversion.RenderPdf());
```

---

## Table

| Product | Units | Price |
|:--------|------:|:-----:|
| Apples | 120 | 1.20 € |
| Pears with a very long name that wraps over several lines inside its cell | 80 | 0.95 € |
| Grapes | 45 | 2.10 € |

## Image

![A Reportman sample report](../thumbnails/fishes.png "Figure 1. A Reportman report"){width=60%}

<!-- pagebreak -->

## After a page break

This text starts a new page. The footer shows the page number and the page count.
