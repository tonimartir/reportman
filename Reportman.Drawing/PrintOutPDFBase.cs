#region Copyright
/*
 *  Report Manager:  Database Reporting tool for .Net and Mono
 *
 *     This Source Code Form is subject to the terms of the Mozilla
 *     Public License, v. 2.0. If a copy of the MPL was not distributed
 *     with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
 *
 *     Software is distributed on an "AS IS" basis,
 *     WITHOUT WARRANTY OF ANY KIND, either
 *     express or implied.  See the License for the specific
 *     language governing rights and limitations.
 *
 *  Copyright (c) 1994 - 2008 Toni Martir (toni@reportman.es)
 *  All Rights Reserved.
*/
#endregion

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace Reportman.Drawing
{
    /// <summary>
    /// Report preocessing driver, capable of generate Adobe PDF files
    /// </summary>
	public abstract class PrintOutPDFBase : PrintOut, IDisposable
    {

        const int AlignmentFlags_SingleLine = 64;
        const int Rectangle_Radius = 160;

        private PDFFile FPDFFile;
        private int FPageWidth;
        private int FPageHeight;
        private int FPageRealWidth;
        private int FPageRealHeight;
        private int PageQt;
        /// <summary>
        /// The pdf is not generated but all size calculations are done
        /// </summary>
        public bool CalculateOnly;
        /// <summary>
        /// The resulting PDF file can be compressed to reduce the file size
        /// </summary>
		public bool Compressed;
        /// <summary>
        /// Destination file where the Adobe PDF format file will be saved
        /// </summary>
		public string FileName;
        /// <summary>
        /// In memory stream containing the Adobe PDF format file
        /// </summary>
		public Stream PDFStream
        {
            get { return FPDFFile.MainPDF; }
        }
        MetaFile MetaFile;
        PDFConformanceType FPDFConformance;
        /// <summary>
        /// Gets or sets the PDF conformance level (e.g., PDF/A) used when generating the output file.
        /// </summary>
        public PDFConformanceType PDFConformance
        {
            set
            {
                FPDFConformance = value;
                FPDFFile.PDFConformance = PDFConformance;
            }
            get
            {
                return FPDFConformance;
            }

        }
        /// <summary>
        /// Routes to PDFCanvas.ForceComplexShaping. When true, TextExtent/TextExtentLineInfo
        /// always populate LineInfo.Glyphs by going through the DirectWrite/HarfBuzz shaper,
        /// even for plain (non-HTML, non-RTL) text. Required for callers that need glyph-indexed
        /// rendering (e.g. ExtTextOutW with ETO_GLYPH_INDEX) on plain text.
        /// </summary>
        public bool ForceComplexShaping
        {
            get { return FPDFFile.Canvas.ForceComplexShaping; }
            set { FPDFFile.Canvas.ForceComplexShaping = value; }
        }
        /// <summary>
        /// Constructo and initialization
        /// </summary>
		public PrintOutPDFBase()
            : base()
        {
            FPDFFile = new PDFFile(GetFontInfoProvider(),GetBitmapInfoProvider());
            FileName = "";
            PageQt = 0;
            FPageWidth = 11904;
            FPageHeight = 16836;
            FPageRealWidth = FPageWidth;
            FPageRealHeight = FPageHeight;
        }
        /// <summary>
        /// When implemented in a derived class, returns the platform-specific font information provider
        /// used for measuring and rendering fonts in the PDF output.
        /// </summary>
        /// <returns>A <see cref="FontInfoProvider"/> instance for the current platform.</returns>
        public abstract FontInfoProvider GetFontInfoProvider();
        /// <summary>
        /// When implemented in a derived class, returns the platform-specific bitmap information provider
        /// used for reading image dimensions and metadata during PDF generation.
        /// </summary>
        /// <returns>An <see cref="IBitmapInfoProvider"/> instance for the current platform.</returns>
        public abstract IBitmapInfoProvider GetBitmapInfoProvider();
        /// <summary>
        /// Gets the collection of line layout information produced by the most recent text measurement,
        /// containing glyph positions and advance widths for each line.
        /// </summary>
        public System.Collections.Generic.List<LineInfo> LineInfo
        {
            get
            {
                return FPDFFile.Canvas.LineInfo;
            }
        }
        /// <summary>
        /// Free memory consumed by graphics resources
        /// </summary>
        public override void Dispose()
        {
            if (FPDFFile != null)
            {
                FPDFFile.Dispose();
                FPDFFile = null;
            }
            base.Dispose();
        }
        /// <summary>
        /// Initialization
        /// </summary>
        /// <param name="meta">MetaFile to process</param>
		override public void NewDocument(MetaFile meta)
        {
            MetaFile = meta;
            if (FPDFFile != null)
            {
                FPDFFile.Dispose();
                FPDFFile = null;
            }
            FPDFFile = new PDFFile(GetFontInfoProvider(), GetBitmapInfoProvider());
            FPDFFile.FileName = FileName;
            FPDFFile.Compressed = Compressed;
            FPDFFile.PDFConformance = meta.PDFConformance;

            FPDFFile.DocTitle = meta.DocTitle;
            FPDFFile.DocAuthor = meta.DocAuthor;
            FPDFFile.DocCreator = meta.DocCreator;
            FPDFFile.DocKeywords = meta.DocKeywords;
            FPDFFile.DocSubject = meta.DocSubject;
            FPDFFile.DocProducer = meta.DocProducer;
            FPDFFile.DocCreationDate = meta.DocCreationDate;
            FPDFFile.DocModificationDate = meta.DocModificationDate;
            FPDFFile.DocXMPContent = meta.DocXMPContent;

            FPDFFile.PageWidth = meta.CustomX;
            FPDFFile.PageHeight = meta.CustomY;
            FPageWidth = meta.CustomX;
            FPageHeight = meta.CustomY;
            FOrientation = meta.Orientation;
            if (FOrientation ==OrientationType.Landscape)
            {
                FPageRealWidth = meta.CustomY;
                FPageRealHeight = meta.CustomX;
            }
            else
            {
                FPageRealWidth = meta.CustomX;
                FPageRealHeight = meta.CustomY;
            }


            foreach (var efile in meta.EmbeddedFiles)
                {
                    FPDFFile.EmbeddedFiles.Add((EmbeddedFile)efile.Clone());
                }

            // PrinterFonts = Recalculate requests exact PDF/print parity: write plain text
            // glyph by glyph with shaped advances so the GDI redraw (TextRectHtml) can
            // reproduce the very same positions. Must be set after recreating FPDFFile
            // because the flag lives in its canvas.
            if (meta.PrinterFonts == PrinterFontsType.Recalculate)
                ForceComplexShaping = true;

            FPDFFile.CalculateOnly = CalculateOnly;
            FPDFFile.BeginDoc();
        }
        /// <summary>
        /// Layout (BeginPrint) runs before NewDocument, so the shaper must be forced here too:
        /// otherwise line breaks would be computed with the simple metrics and then drawn with
        /// the shaped ones.
        /// </summary>
        public override bool PreparePrint(MetaFile meta)
        {
            if ((meta != null) && (meta.PrinterFonts == PrinterFontsType.Recalculate))
                ForceComplexShaping = true;
            return base.PreparePrint(meta);
        }
        /// <summary>
        /// The report engine copies PrinterFonts into the metafile at the start of BeginPrint,
        /// which runs after PreparePrint already checked it. Re-checking before each measurement
        /// keeps the layout phase shaped regardless of that event ordering.
        /// </summary>
        private void SyncForceShaping()
        {
            if (FPDFFile.Canvas.ForceComplexShaping)
                return;
            MetaFile nmeta = CurrentMetafile;
            if (nmeta == null)
                nmeta = MetaFile;
            if ((nmeta != null) && (nmeta.PrinterFonts == PrinterFontsType.Recalculate))
                FPDFFile.Canvas.ForceComplexShaping = true;
        }
        /// <summary>
        /// Finalization
        /// </summary>
        /// <param name="meta">MetaFile to process</param>
        override public void EndDocument(MetaFile meta)
        {
            FPDFFile.EndDoc();
            /*if (FileName.Length > 0)
			{
				FileStream fstream = new FileStream(FileName, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None);
				try
				{
					FPDFFile.MainPDF.WriteTo(fstream);
				}
				finally
				{
					fstream.Close();
				}
			}*/
        }
        /// <summary>
        /// Creates a new page
        /// </summary>
		override public void NewPage(MetaFile meta, MetaPage page)
        {
            // Sets the page size for the pdf file, first if it's a qt page
            if (page.UpdatedPageSize)
            {
                FPageRealWidth = page.PageDetail.PhysicWidth;
                FPageRealHeight = page.PageDetail.PhysicHeight;
                if (page.Orientation == OrientationType.Landscape)
                {
                    FPageWidth = page.PageDetail.PhysicHeight;
                    FPageHeight = page.PageDetail.PhysicWidth;
                }
                else
                {
                    FPageWidth = page.PageDetail.PhysicWidth;
                    FPageHeight = page.PageDetail.PhysicHeight;
                }
            }
            FPDFFile.NewPage(FPageWidth, FPageHeight);
        }
        /// <summary>
        /// Draw an object to the PDF file
        /// </summary>
        /// <param name="page">MetaPage conatining the object</param>
        /// <param name="obj">Object to be drawn</param>
		public void DrawObject(MetaPage page, MetaObject obj)
        {
            if (CalculateOnly)
                return;
            int X, Y, W, H, S;
            int Width, Height, posx, posy;
            Rectangle rec;
            int aalign;
            MemoryStream stream;
            string astring;

            posx = obj.Left;
            posy = obj.Top;
            switch (obj.MetaType)
            {
                case MetaObjectType.Text:
                    MetaObjectText objt = (MetaObjectText)obj;
                    SyncForceShaping();
                    FPDFFile.Canvas.Font.WFontName = page.GetWFontNameText(objt);
                    FPDFFile.Canvas.Font.LFontName = page.GetLFontNameText(objt);
                    FPDFFile.Canvas.Font.Style = objt.FontStyle;
                    // Transparent ?
                    if (MetaFile.PDFConformance == PDFConformanceType.PDF_A_3)
                        FPDFFile.Canvas.Font.Name = PDFFontType.Embedded;
                    else
                        FPDFFile.Canvas.Font.Name = (PDFFontType)objt.Type1Font;
                    FPDFFile.Canvas.Font.Name = (PDFFontType)objt.Type1Font;
                    // Exact-parity mode (PrinterFonts = Recalculate): route standard Type1 fonts
                    // through the linked TrueType pipeline so the PDF shares glyph metrics with
                    // the GDI redraw. Embedded stays embedded, PDF/A-3 keeps its own handling.
                    if ((MetaFile.PrinterFonts == PrinterFontsType.Recalculate) &&
                        (MetaFile.PDFConformance != PDFConformanceType.PDF_A_3) &&
                        (FPDFFile.Canvas.Font.Name != PDFFontType.Embedded))
                        FPDFFile.Canvas.Font.Name = PDFFontType.Linked;
                    FPDFFile.Canvas.Font.Size = objt.FontSizeDecimal;
                    FPDFFile.Canvas.Font.Color = objt.FontColor;
                    FPDFFile.Canvas.Font.Bold = (objt.FontStyle & 1) > 0;
                    FPDFFile.Canvas.Font.Italic = (objt.FontStyle & 2) > 0;
                    FPDFFile.Canvas.Font.Underline = (objt.FontStyle & 4) > 0;
                    FPDFFile.Canvas.Font.StrikeOut = (objt.FontStyle & 8) > 0;
                    FPDFFile.Canvas.Font.BackColor = objt.BackColor;
                    FPDFFile.Canvas.Font.Transparent = objt.Transparent;
                    FPDFFile.Canvas.UpdateFonts();
                    aalign = objt.Alignment;
                    rec = new Rectangle(posx, posy, objt.Width, objt.Height);
                    astring = page.GetText(objt);
                    FPDFFile.Canvas.TextRect(rec, astring, aalign, objt.CutText,
                        objt.WordWrap, objt.FontRotation, objt.RightToLeft, objt.IsHtml);
                    string annotation = page.GetAnnotationText(objt);
                    if (annotation != null)
                    {
                        FPDFFile.NewAnnotation(posx, posy, objt.Width, objt.Height, annotation);
                    }
                    break;
                case MetaObjectType.Draw:
                    MetaObjectDraw objd = (MetaObjectDraw)obj;
                    Width = objd.Width;
                    Height = objd.Height;
                    FPDFFile.Canvas.BrushStyle = objd.BrushStyle;
                    FPDFFile.Canvas.PenStyle = objd.PenStyle;
                    FPDFFile.Canvas.PenColor = objd.PenColor;
                    FPDFFile.Canvas.BrushColor = objd.BrushColor;
                    FPDFFile.Canvas.PenWidth = objd.PenWidth;
                    X = (int)FPDFFile.Canvas.PenWidth / 2;
                    Y = X;
                    W = Width - FPDFFile.Canvas.PenWidth + 1;
                    H = Height - FPDFFile.Canvas.PenWidth + 1;
                    if (FPDFFile.Canvas.PenWidth == 0)
                    {
                        W--;
                        H--;
                    }
                    if (W < H)
                        S = W;
                    else
                        S = H;
                    ShapeType shape = (ShapeType)objd.DrawStyle;
                    if ((shape == ShapeType.Square) || (shape == ShapeType.RoundSquare)
                        || (shape == ShapeType.Circle))
                    {
                        X = X + (int)((W - S) / 2);
                        Y = Y + (int)((H - S) / 2);
                        W = S;
                        H = S;
                    }
                    switch (shape)
                    {
                        case ShapeType.Rectangle:
                        case ShapeType.Square:
                            FPDFFile.Canvas.Rectangle(X + posx, Y + posy, X + posx + W, Y + posy + H);
                            break;
                        case ShapeType.RoundRect:
                        case ShapeType.RoundSquare:
                            FPDFFile.Canvas.RoundedRectangle(X + posx, Y + posy, X + posx + W, Y + posy + H, Rectangle_Radius);
                            break;
                        case ShapeType.Ellipse:
                        case ShapeType.Circle:
                            FPDFFile.Canvas.Ellipse(X + posx, Y + posy, X + posx + W, Y + posy + H);
                            break;
                        case ShapeType.HorzLine:
                            FPDFFile.Canvas.Line(X + posx, Y + posy, X + posx + W, Y + posy);
                            //							if (objd.PenStyle >= 3 && objd.PenStyle <= 4)
                            //							{
                            //								FPDFFile.Canvas.PenStyle = 6;
                            //								FPDFFile.Canvas.Line(X + posx, Y + posy, X + posx, Y + posx + H);
                            //							}
                            break;
                        case ShapeType.VertLine:
                            FPDFFile.Canvas.Line(X + posx, Y + posy, X + posx, Y + posy + H);
                            break;
                        case ShapeType.Oblique1:
                            FPDFFile.Canvas.Line(X + posx, Y + posy, X + posx + W, Y + posy + H);
                            break;
                        case ShapeType.Oblique2:
                            FPDFFile.Canvas.Line(X + posx, Y + posy + H, X + posx + W, Y + posy);
                            break;
                    }
                    string drawAnnotation = page.GetAnnotationText(objd);
                    if (drawAnnotation != null)
                    {
                        FPDFFile.NewAnnotation(posx + X, Y + posy, posx + X + W, posy + Y + H, drawAnnotation);
                    }

                    break;
                case MetaObjectType.Image:
                    MetaObjectImage obji = (MetaObjectImage)obj;
                    // In pdf draw also preview only images
                    //if (!obji.PreviewOnly)
                    {
                        Width = obji.Width;
                        Height = obji.Height;
                        rec = new Rectangle(posx, posy, Width, Height);
                        stream = page.GetStream(obji);
                        ImageDrawStyleType dstyle = (ImageDrawStyleType)obji.DrawImageStyle;
                        long intimageindex = -1;
                        if (obji.SharedImage)
                            intimageindex = obji.StreamPos;
                        /*bool adaptsize = false;
                        if (dstyle == ImageDrawStyleType.Crop)
                        {
                            adaptsize = true;
                        }*/
                        switch (dstyle)
                        {
                            case ImageDrawStyleType.Full:
                                FPDFFile.Canvas.DrawImage(rec, stream, obji.DPIRes, false, false, intimageindex);
                                break;
                            case ImageDrawStyleType.Stretch:
                                FPDFFile.Canvas.DrawImage(rec, stream, 0, false, false, intimageindex);
                                break;
                            case ImageDrawStyleType.Crop:
                                int bitmapwidth = 0;
                                int bitmapheight = 0;
                                using (System.IO.MemoryStream newStream = Reportman.Drawing.StreamUtil.StreamToMemoryStream(stream))
                                {
                                    stream.Seek(0, SeekOrigin.Begin);
                                    newStream.Seek(0, SeekOrigin.Begin);
                                    var binfoprov = this.GetBitmapInfoProvider();
                                    var binfo = binfoprov.GetBitmapInfo(newStream);
                                    if (binfo != null)
                                    {
                                        bitmapwidth = binfo.Width;
                                        bitmapheight = binfo.Height;
                                    }
                                }
                                // The decoder does not know the image (a 15 bit bitmap, bytes that are no image; it
                                // was a NullReferenceException): nothing to fit, drawn as the stretch style draws it
                                if ((bitmapwidth <= 0) || (bitmapheight <= 0))
                                {
                                    FPDFFile.Canvas.DrawImage(rec, stream, 0, false, false, intimageindex);
                                    break;
                                }

                                /*                                  if (!BitmapUtil.GetJPegInfo(stream, out bitmapwidth, out bitmapheight))
                                                                                                {
                                                                                                    stream.Seek(0, SeekOrigin.Begin);
                                                                                                    int imagesize, bitsperpixel, numcolors;
                                                                                                    bool isgif, indexed;
                                                                                                    string palette;
                                                                                                    if (!BitmapUtil.GetBitmapInfo(stream, out bitmapwidth, out bitmapheight,
                                                                                                        out imagesize, null, out indexed, out bitsperpixel, out numcolors, out palette, out isgif))
                                                                                                    {
                                                                                                        throw new Exception("Image format not supported in .net standard");
                                                                                                    }
                                                                                                }*/
                                //using (Image nimage = Image.FromStream(stream))
                                //{
                                //    bitmapwidth = nimage.Width;
                                //    bitmapheight = nimage.Height;
                                // }
                                bool imageError = false;

                                /*if (adaptsize)
                                {
                                    double nwidth = bitmapwidth * Twips.TWIPS_PER_INCH / obji.DPIRes;
                                    double nheight = bitmapheight * Twips.TWIPS_PER_INCH / obji.DPIRes;
                                    if (nwidth > rec.Width)
                                        rec = new Rectangle(rec.Left, rec.Top, Convert.ToInt32(nwidth), Height);
                                    if (nheight > rec.Height)
                                        rec = new Rectangle(rec.Left, rec.Top, rec.Width, Convert.ToInt32(nheight));
                                }*/
                                if (imageError)
                                {
                                    FPDFFile.Canvas.BrushStyle = 1;
                                    FPDFFile.Canvas.PenStyle = 0;
                                    FPDFFile.Canvas.PenColor = 255;
                                    FPDFFile.Canvas.BrushColor = 0;
                                    FPDFFile.Canvas.PenWidth = 0;
                                    FPDFFile.Canvas.Rectangle(rec.Left, rec.Top, rec.Left + rec.Width, rec.Top + rec.Height);
                                }
                                else
                                {
                                    double propx = (double)rec.Width / bitmapwidth;
                                    double propy = (double)rec.Height / bitmapheight;
                                    H = 0;
                                    W = 0;
                                    if (propy > propx)
                                    {
                                        H = Convert.ToInt32(Math.Round(rec.Height * propx / propy));
                                        rec = new Rectangle(rec.Left, Convert.ToInt32(rec.Top + (rec.Height - H) / 2), rec.Width, H);
                                    }
                                    else
                                    {
                                        W = Convert.ToInt32(rec.Width * propy / propx);
                                        rec = new Rectangle(rec.Left + (rec.Width - W) / 2, rec.Top, W, rec.Height);
                                    }
                                    FPDFFile.Canvas.DrawImage(rec, stream, 0, false, false, intimageindex);
                                }
                                break;
                            case ImageDrawStyleType.Tile:
                            case ImageDrawStyleType.Tiledpi:
                                FPDFFile.Canvas.DrawImage(rec, stream, PDFFile.CONS_PDFRES, true, true, intimageindex);
                                break;
                        }
                    }
                    string imageAnnotation = page.GetAnnotationText(obji);
                    if (imageAnnotation != null)
                    {
                        FPDFFile.NewAnnotation(rec.Left, rec.Top, rec.Width, rec.Height, imageAnnotation);
                    }

                    break;
            }
        }
        /// <summary>
        /// Draw all objects of the page to current PDF file page
        /// </summary>
        /// <param name="meta">MetaFile containing the page</param>
        /// <param name="page">MetaPage to be drawn</param>
		override public void DrawPage(MetaFile meta, MetaPage page)
        {
            for (int i = 0; i < page.Objects.Count; i++)
            {
                DrawObject(page, page.Objects[i]);
            }
        }
        /// <summary>
        /// Generate the PDF file in a single pass
        /// </summary>
        /// <param name="meta"></param>
		override public bool Print(MetaFile meta)
        {
            try
            {
                return PrintDocument(meta);
            }
            catch (OperationCanceledException) when (meta.RunCancellation.IsCancellationRequested)
            {
                FPDFFile.AbortDoc();
                throw;
            }
        }
        private bool PrintDocument(MetaFile meta)
        {
            bool aresult = base.Print(meta);
            int FCurrentPage = FromPage - 1;
            meta.RequestPage(FCurrentPage);
            if (meta.Pages.CurrentCount < FromPage)
                return false;
            SetOrientation(meta.Orientation);
            SetPageSize(meta.Pages[0].PageDetail);
            MetaPage apage;
            // The pages to draw, when there is none left to calculate
            int? drawcount = null;
            if (meta.Finished)
                drawcount = Math.Min(ToPage, meta.Pages.CurrentCount) - FromPage + 1;
            while (meta.Pages.CurrentCount > FCurrentPage)
            {
                meta.DrawingPage(FCurrentPage - FromPage + 2, drawcount);
                apage = meta.Pages[FCurrentPage];
                if (apage.UpdatedPageSize)
                {
                    SetOrientation(apage.Orientation);
                    SetPageSize(apage.PageDetail);

                }
                if (FCurrentPage >= FromPage)
                {
                    NewPage(meta, apage);
                }
                DrawPage(meta, apage);
                FCurrentPage++;
                if (FCurrentPage > (ToPage - 1))
                    break;
                meta.RequestPage(FCurrentPage);
            }
            meta.FinishingDocument();
            EndDocument(meta);
            return aresult;
        }
        /// <summary>
        /// Obtain word extent using current settings
        /// </summary>
        public Point WordExtent(string text, Point extent)
        {
            Rectangle rect = new Rectangle(0, 0, extent.X, extent.Y);
            FPDFFile.Canvas.TextExtent(text, ref rect, false, true, false,false);
            extent.X = rect.Width;
            extent.Y = rect.Height;
            return extent;
        }
        /// <summary>
        /// Same measurement WordExtent performs, but returning the shaped LineInfo so the
        /// caller can reproduce the word glyph by glyph (glyph-exact justified printing).
        /// Uses the current canvas font, set by a previous TextExtentLineInfo call.
        /// </summary>
        public List<LineInfo> WordExtentLineInfo(string text, ref Point extent, bool rightToLeft = false)
        {
            Rectangle rect = new Rectangle(0, 0, extent.X, extent.Y);
            var result = FPDFFile.Canvas.TextExtent(text, ref rect, false, true, true, rightToLeft);
            extent.X = rect.Width;
            extent.Y = rect.Height;
            return result;
        }
        /// <summary>
        /// Obtain text extent
        /// </summary>
		override public Point TextExtent(TextObjectStruct aobj, Point extent)
        {
            bool singleline;
            Rectangle rect;
            Point maxextent;
            if (aobj.FontRotation != 0)
                return extent;
            SyncForceShaping();
            maxextent = extent;
            // single line
            singleline = (aobj.Alignment & AlignmentFlags_SingleLine) > 0;
            // RTL is always measured shaped; normalize like the PDF drawing path does
            // (PDFCanvas.TextRect) so line breaks and glyph advances stay identical.
            if (aobj.RightToLeft && aobj.Text != null)
                aobj.Text = StringUtil.NormalizeToNFC(aobj.Text);
            // The forced shaper needs a TrueType font (GetTTFontData): promote standard
            // Type1 fonts to Linked, only on the local struct copy.
            if (ForceComplexShaping && aobj.Type1Font != PDFFontType.Embedded)
                aobj.Type1Font = PDFFontType.Linked;
            FPDFFile.Canvas.Font.Name = aobj.Type1Font;
            FPDFFile.Canvas.Font.WFontName = aobj.WFontName;
            FPDFFile.Canvas.Font.LFontName = aobj.LFontName;

            FPDFFile.Canvas.Font.Size = aobj.FontSizeDecimal;
            FPDFFile.Canvas.Font.Bold = (aobj.FontStyle & 1) > 0;
            FPDFFile.Canvas.Font.Italic = (aobj.FontStyle & 2) > 0;
            rect = new Rectangle(0, 0, extent.X, 0);
            FPDFFile.Canvas.TextExtent(aobj.Text, ref rect, aobj.WordWrap, singleline, false, aobj.RightToLeft, aobj.IsHtml);
            extent.X = rect.Width;
            extent.Y = rect.Height;
            if (aobj.CutText)
            {
                if (maxextent.Y < extent.Y)
                    extent.Y = maxextent.Y;
            }
            return extent;
        }
        /// <summary>
        /// Obtain text extent, fills LineInfo (original signature for backward compatibility)
        /// </summary>
        public Point TextExtentLineInfo(TextObjectStruct aobj, Point extent)
        {
            bool singleline;
            Rectangle rect;
            Point maxextent;
            maxextent = extent;
            SyncForceShaping();
            singleline = (aobj.Alignment & AlignmentFlags_SingleLine) > 0;
            if (aobj.RightToLeft && aobj.Text != null)
                aobj.Text = StringUtil.NormalizeToNFC(aobj.Text);
            if (ForceComplexShaping && aobj.Type1Font != PDFFontType.Embedded)
                aobj.Type1Font = PDFFontType.Linked;
            FPDFFile.Canvas.Font.Name = aobj.Type1Font;
            FPDFFile.Canvas.Font.WFontName = aobj.WFontName;
            FPDFFile.Canvas.Font.LFontName = aobj.LFontName;

            FPDFFile.Canvas.Font.Size = aobj.FontSizeDecimal;
            FPDFFile.Canvas.Font.Bold = (aobj.FontStyle & 1) > 0;
            FPDFFile.Canvas.Font.Italic = (aobj.FontStyle & 2) > 0;
            rect = new Rectangle(0, 0, extent.X, 0);
            FPDFFile.Canvas.TextExtent(aobj.Text, ref rect, aobj.WordWrap, singleline, true, aobj.RightToLeft, aobj.IsHtml);
            extent.X = rect.Width;
            extent.Y = rect.Height;
            if (aobj.CutText)
            {
                if (maxextent.Y < extent.Y)
                    extent.Y = maxextent.Y;
            }
            return extent;
        }
        /// <summary>
        /// Obtain text extent and return LineInfo list directly
        /// </summary>
        public override List<LineInfo> TextExtentLineInfo(TextObjectStruct aobj, ref Point extent)
        {
            bool singleline;
            Rectangle rect;
            Point maxextent;
            maxextent = extent;
            SyncForceShaping();
            singleline = (aobj.Alignment & AlignmentFlags_SingleLine) > 0;
            if (aobj.RightToLeft && aobj.Text != null)
                aobj.Text = StringUtil.NormalizeToNFC(aobj.Text);
            if (ForceComplexShaping && aobj.Type1Font != PDFFontType.Embedded)
                aobj.Type1Font = PDFFontType.Linked;
            FPDFFile.Canvas.Font.Name = aobj.Type1Font;
            FPDFFile.Canvas.Font.WFontName = aobj.WFontName;
            FPDFFile.Canvas.Font.LFontName = aobj.LFontName;

            FPDFFile.Canvas.Font.Size = aobj.FontSizeDecimal;
            FPDFFile.Canvas.Font.Bold = (aobj.FontStyle & 1) > 0;
            FPDFFile.Canvas.Font.Italic = (aobj.FontStyle & 2) > 0;
            rect = new Rectangle(0, 0, extent.X, 0);
            var result = FPDFFile.Canvas.TextExtent(aobj.Text, ref rect, aobj.WordWrap, singleline, true, aobj.RightToLeft, aobj.IsHtml);
            extent.X = rect.Width;
            extent.Y = rect.Height;
            if (aobj.CutText)
            {
                if (maxextent.Y < extent.Y)
                    extent.Y = maxextent.Y;
            }
            return result;
        }
        /// <summary>
        /// Obtain graphic extent
        /// </summary>
        /// <param name="astream">Stream containing a bitmap or a Jpeg image</param>
        /// <param name="extent">Initial bounding box</param>
        /// <param name="dpi">Resolution in Dots per inch of the image</param>
        /// <returns>Size in twips of the image</returns>
        override public Point GraphicExtent(MemoryStream astream, Point extent,
            int dpi)
        {
            int imagesize;
            int bitmapwidth, bitmapheight;
            bool indexed;
            int numcolors, bitsperpixel;
            string palette;
            bitmapwidth = 0;
            bitmapheight = 0;
            string mask;
            astream.Seek(0, System.IO.SeekOrigin.Begin);
            if (!BitmapUtil.GetJPegInfo(astream, out bitmapwidth, out bitmapheight))
            {
                bool isgif = false;
                astream.Seek(0, System.IO.SeekOrigin.Begin);
                BitmapUtil.GetBitmapInfo(astream, out bitmapwidth, out bitmapheight, out imagesize, null,
                    out indexed, out bitsperpixel, out numcolors, out palette, out isgif, out mask, null);
                astream.Seek(0, System.IO.SeekOrigin.Begin);
            }
            if (dpi <= 0)
                return (new Point(extent.X, extent.Y));
            extent.X = (int)Math.Round((double)bitmapwidth / dpi * Twips.TWIPS_PER_INCH);
            extent.Y = (int)Math.Round((double)bitmapheight / dpi * Twips.TWIPS_PER_INCH);
            return new Point(extent.X, extent.Y);
        }
        /// <summary>
        /// Sets page orientation
        /// </summary>
        /// <param name="PageOrientation">Input value</param>
		override public void SetOrientation(OrientationType PageOrientation)
        {
            if (PageOrientation == FOrientation)
                return;
            if (PageOrientation == OrientationType.Default)
                return;
            if (PageOrientation == OrientationType.Portrait)
            {
                FOrientation = PageOrientation;
                FPageWidth = FPageRealWidth;
                FPageHeight = FPageRealHeight;
            }
            else
            {
                FOrientation = PageOrientation;
                FPageWidth = FPageRealHeight;
                FPageHeight = FPageRealWidth;
            }
        }
        /// <summary>
        /// Sets page size
        /// </summary>
        /// <param name="psize">Input value</param>
        /// <returns>Size in twips of the page</returns>
		override public Point SetPageSize(PageSizeDetail psize)
        {
            int newwidth, newheight;
            // Sets the page size for the pdf file, first if it's a qt page
            PageQt = psize.Index;
            if (psize.Custom)
            {
                PageQt = -1;
                newwidth = psize.CustomWidth;
                newheight = psize.CustomHeight;
            }
            else
            {
                newwidth = (int)Math.Round((double)MetaFile.PageSizeArray[psize.Index, 0] / 1000 * Twips.TWIPS_PER_INCH);
                newheight = (int)Math.Round((double)MetaFile.PageSizeArray[psize.Index, 1] / 1000 * Twips.TWIPS_PER_INCH);
            }
            FPageRealWidth = newwidth;
            FPageRealHeight = newheight;
            if (FOrientation == OrientationType.Landscape)
            {
                FPageWidth = newheight;
                FPageHeight = newwidth;
            }
            else
            {
                FPageWidth = newwidth;
                FPageHeight = newheight;
            }
            return new Point(FPageWidth, FPageHeight);
        }
        /// <summary>
        /// Get page size
        /// </summary>
        /// <param name="indexqt">Output parameters, index for PageSizeArray</param>
        /// <returns>Page size in twips</returns>
		override public Point GetPageSize(out int indexqt)
        {
            indexqt = PageQt;
            return new Point(FPageWidth, FPageHeight);
        }

    }
}
