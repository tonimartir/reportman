using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Reportman.Drawing.Json
{
    /// <summary>
    /// Deterministic JSON dump of a <see cref="MetaFile"/>: the document properties, and every page with its
    /// objects (texts with their text and font names, drawings, images, barcodes, exports). It is the schema
    /// of the golden files written by typescript/tools/golden-cs, so both can be compared.
    /// </summary>
    /// <remarks>
    /// Object fields are written in declaration order and nothing depends on the clock or on the machine, so
    /// the same metafile always gives the same text. Image bytes are not written: an image object carries its
    /// position, size, draw style and the position and size of its stream.
    /// </remarks>
    public static class MetaFileJson
    {
        /// <summary>The metafile as a JSON object.</summary>
        /// <param name="meta">A metafile whose pages have been computed (accessing a page computes it).</param>
        public static JObject ToJObject(MetaFile meta)
        {
            if (meta == null)
                throw new ArgumentNullException(nameof(meta));
            var result = new JObject();
            result["pageSizeIndex"] = meta.PageSizeIndex;
            result["customX"] = meta.CustomX;
            result["customY"] = meta.CustomY;
            result["orientation"] = meta.Orientation.ToString();
            result["backColor"] = meta.BackColor;
            result["docAuthor"] = meta.DocAuthor;
            result["docTitle"] = meta.DocTitle;
            result["docSubject"] = meta.DocSubject;
            result["docProducer"] = meta.DocProducer;
            result["docCreator"] = meta.DocCreator;
            result["docKeywords"] = meta.DocKeywords;
            result["docXMPContent"] = meta.DocXMPContent;
            result["docCreationDate"] = meta.DocCreationDate;
            result["docModificationDate"] = meta.DocModificationDate;
            result["pdfConformance"] = meta.PDFConformance.ToString();
            result["pdfCompressed"] = meta.PDFCompressed;
            var pages = new JArray();
            for (int i = 0; i < meta.Pages.Count; i++)
            {
                MetaPage page = meta.Pages[i];
                var jpage = new JObject();
                jpage["orientation"] = page.Orientation.ToString();
                jpage["updatedPageSize"] = page.UpdatedPageSize;
                jpage["pageDetail"] = JObject.FromObject(page.PageDetail);
                var objects = new JArray();
                foreach (MetaObject obj in page.Objects)
                {
                    JObject jo = JObject.FromObject(obj);
                    jo.AddFirst(new JProperty("class", obj.GetType().Name));
                    if (obj is MetaObjectText text)
                    {
                        jo["text"] = page.GetText(text);
                        jo["lFontName"] = PoolString(page, text.LFontNameP, text.LFontNameS);
                        jo["wFontName"] = PoolString(page, text.WFontNameP, text.WFontNameS);
                    }
                    if (obj is MetaObjectExport export)
                        jo["textExp"] = PoolString(page, export.TextExpP, export.TextExpS);
                    if (obj.AnnotationS > 0)
                        jo["annotation"] = PoolString(page, obj.AnnotationP, obj.AnnotationS);
                    objects.Add(jo);
                }
                jpage["objects"] = objects;
                pages.Add(jpage);
            }
            result["pages"] = pages;
            return result;
        }

        /// <summary>The metafile as JSON text.</summary>
        /// <param name="meta">A metafile whose pages have been computed.</param>
        /// <param name="indented">True for one property per line (readable diffs), false for one line.</param>
        public static string Serialize(MetaFile meta, bool indented = true)
        {
            return ToJObject(meta).ToString(indented ? Formatting.Indented : Formatting.None);
        }

        static string PoolString(MetaPage page, int position, int size)
        {
            if (size <= 0)
                return "";
            return new string(page.Pool, position - 1, size);
        }
    }
}
