using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;


namespace Reportman.Drawing
{
    /// <summary>
    /// This is the base class for all Report processing drivers working in Reportman.Drawing space,
    /// that is print to printer, preview on screen or exporting to bitmap, provides basic functionality
    /// to measure texts, bitmaps and shapes, but still not work with printers (System.Drawing.Printing)
    /// or printer dialogs (Windows Forms).
    /// So it's a step forward to the implementation of some Report processing drivers, useful for
    /// preview, becuase it can use bitmap as output
    /// <see cref="PrintOutPrint"/>
    /// </summary>
 	public class PrintOutNet : PrintOut, IDisposable
    {
        private Graphics gbitmap;
        /// <summary>
        /// This property allows scaling, usefull for drawing a preview inside a sized bitmap
        /// </summary>
		public float Scale;
        private Font stock_font;
        private int stock_style;
        StringFormat fl;
        private bool stock_WordWrap;
        private bool stock_CutText;
        private int stock_Alignment;
        private bool stock_RightToLeft;
        /// <summary>
        /// Optimization selection.
        /// <see cref="WMFOptimization"/>
        /// </summary>
		public WMFOptimization OptimizeWMF;
        /// <summary>
        /// When true, plain (non-HTML, non-justified, non-RTL, non-rotated) text is measured and
        /// drawn via the PDF font subsystem (DirectWrite/HarfBuzz shaping + glyph-indexed ExtTextOutW),
        /// matching exactly what the PDF preview produces. Default false preserves the historical
        /// GDI+ behavior. HTML, justified, embedded/linked-font, PDF/A-3 and RTL paths are unaffected
        /// by this flag (they already use the PDF subsystem where applicable).
        /// </summary>
        public bool UsePDFFonts = false;
        /// <summary>
        /// Effective switch for the glyph-exact (PDF metrics) text pipeline: enabled explicitly
        /// through UsePDFFonts or implicitly when the metafile being drawn was generated with
        /// PrinterFonts = Recalculate, the report-level option requesting PDF/print parity.
        /// </summary>
        protected bool UseExactPDFText
        {
            get
            {
                if (UsePDFFonts)
                    return true;
                return (CurrentMetafile != null) && (CurrentMetafile.PrinterFonts == PrinterFontsType.Recalculate);
            }
        }
        private PrintOutPDF npdfdriver;

        private Color stock_brushcolor;
        private Color stock_backbrushcolor;
        private float stock_fontsize;
        private SolidBrush stock_brush;
        private SolidBrush stock_backbrush;
        private string stock_fontname;
        /// <summary>
        /// This variables can be used as an offset, this is used by print preview to represent the non-printable
        /// area of the page
        /// </summary>
		protected int HardMarginX, HardMarginY;
        /// <summary>
        /// Because HardMargins are non-printable area, when printing to the device with this limitation, the offsets
        /// must be disabled
        /// </summary>
        protected bool UseHardMargin;
        private System.Drawing.Bitmap bitmap;
        /// <summary>
        /// The output in this driver is a bitmap, the output can be used to preview or convert it to serve in a
        /// web application
        /// </summary>
		public Bitmap Output;
        /// <summary>
        /// Free memory consumed by graphics resources
        /// </summary>
		public override void Dispose()
        {
            if (stock_brush != null)
                stock_brush.Dispose();
            if (stock_backbrush != null)
                stock_backbrush.Dispose();
            if (stock_font != null)
                stock_font.Dispose();
            if (fl != null)
                fl.Dispose();
            if (bitmap != null)
                bitmap.Dispose();
            if (npdfdriver != null)
                npdfdriver.Dispose();
            base.Dispose();
        }
        /// <summary>
        /// Constructor and initialization of graphics objects required for the driver
        /// </summary>
		public PrintOutNet() : base()
        {
            OptimizeWMF = WMFOptimization.None;
            bitmap = new System.Drawing.Bitmap(100, 100, PixelFormat.Format32bppArgb);
            bitmap.SetResolution(1440, 1440);
            gbitmap = Graphics.FromImage(bitmap);
            Scale = 1.0F;
        }
        /// <summary>
        /// Calculate graphic extent using System.Drawing, the stream must be a valid bitmap
        /// </summary>
        /// <param name="astream">Memory stream containing a valid bitmap</param>
        /// <param name="extent">Initial extent in twips of the drawing box)</param>
        /// <param name="dpi">Dots per inch, resolution of the bitmap</param>
        /// <returns>Final size of the bitmap in twips</returns>
		override public Point GraphicExtent(MemoryStream astream, Point extent,
            int dpi)
        {
            Point aresult = extent;
            astream.Seek(0, System.IO.SeekOrigin.Begin);
            System.Drawing.Bitmap abit = new Bitmap(astream);
            try
            {
                double bitwidth = abit.Width;
                double bitheight = abit.Height;
                aresult.X = (int)Math.Round(bitwidth * Twips.TWIPS_PER_INCH / dpi);
                aresult.Y = (int)Math.Round(bitheight * Twips.TWIPS_PER_INCH / dpi);
            }
            finally
            {
                abit.Dispose();
            }
            return aresult;

        }
        /// <summary>
        /// Calculate text size, font rotation is ignored
        /// </summary>
        /// <param name="aobj">Structure containing text properties like font, size and style</param>
        /// <param name="extent">Text box in twips where the text will be drawn</param>
        /// <returns>Returns the extent in twips of the text, it can be larger than the input extent</returns>
		override public Point TextExtent(TextObjectStruct aobj, Point extent)
        {
            // Text extent for justify is implemented separately.
            // UseExactPDFText forces the same delegation (including RTL) so the line/word
            // metrics seen on screen and on paper match the PDF preview byte-for-byte.
            if (UseExactPDFText || (!aobj.RightToLeft && ((CurrentMetafile.PDFConformance == PDFConformanceType.PDF_A_3) || (((aobj.Alignment & MetaFile.AlignmentFlags_AlignHJustify) > 0) || (aobj.Type1Font == PDFFontType.Linked) || (aobj.Type1Font == PDFFontType.Embedded)))))
            {
                if (npdfdriver == null)
                    npdfdriver = new PrintOutPDF();
                npdfdriver.PDFConformance = CurrentMetafile.PDFConformance;
                // With UseExactPDFText, force the PDF canvas to go through the DirectWrite/HarfBuzz
                // shaper (instead of TextExtentSimple) so measurements and the drawing path
                // (TextRectHtml) share identical glyph metrics.
                npdfdriver.ForceComplexShaping = UseExactPDFText;
                aobj.Type1Font = PDFFontType.Linked;

                extent = npdfdriver.TextExtent(aobj, extent);

                return extent;
            }
            float dpix = gbitmap.DpiX;
            float dpiy = gbitmap.DpiY;
            Point maxextent = new Point(extent.X, extent.Y);
            // This procedure allways returns the extension without font rotation
            //			if (aobj.FontRotation != 0)
            //				return extent;
            Font font = FontFromStruct(aobj);
            string atext = aobj.Text;
            // Implement text rotation here
            // by using Transform matrix for Graphics
            SizeF asize = new SizeF(extent.X, extent.Y);
            SizeF layout = new SizeF(asize.Width * dpix / 1440, asize.Height * dpiy / 1440);
            int charsfit, linesfit;
            asize = MeasureString(gbitmap, atext, font, layout, MetStructToStringFormat(aobj), out charsfit, out linesfit);
            extent.X = (int)System.Math.Round(asize.Width * 1440 / dpix);
            extent.Y = (int)System.Math.Round(asize.Height * 1440 / dpiy);
            if (aobj.CutText)
            {
                if (extent.Y > maxextent.Y)
                    extent.Y = maxextent.Y;
            }
            return extent;
        }

        /// <summary>
        /// Computes the layout size and multi-line wrapping boundaries for a text object.
        /// </summary>
        /// <param name="aobj">The text object structure containing formatting, style and text.</param>
        /// <param name="extent">The maximum layout boundaries; receives the computed final width/height extent.</param>
        /// <returns>A list of LineInfo objects describing each wrapped line's position and metrics.</returns>
        public override List<LineInfo> TextExtentLineInfo(TextObjectStruct aobj, ref Point extent)
        {
            if (npdfdriver == null)
                npdfdriver = new PrintOutPDF();

            npdfdriver.PDFConformance = CurrentMetafile.PDFConformance;
            // When UseExactPDFText is on, force the shaper so LineInfo.Glyphs is populated
            // (required by TextRectHtml's glyph-indexed ExtTextOutW). Without this, plain text
            // would go through TextExtentSimple which leaves Glyphs null and TextRectHtml
            // silently skips drawing — the symptom is "no text on paper at all".
            npdfdriver.ForceComplexShaping = UseExactPDFText;
            aobj.Type1Font = PDFFontType.Linked;
            return npdfdriver.TextExtentLineInfo(aobj, ref extent);
        }
        /// <summary>
        /// Set page size
        /// </summary>
        /// <param name="psize">Customized page size description</param>
        /// <returns>Returns the size in twips of the page</returns>
		override public Point SetPageSize(PageSizeDetail psize)
        {
            int nwidth, nheight;
            int index = psize.Index;
            if (psize.Custom)
            {
                nwidth = psize.CustomWidth;
                nheight = psize.CustomHeight;
            }
            else
            {
                nwidth = (int)Math.Round((double)PageSizeArray[index, 0] / 1000 * Twips.TWIPS_PER_INCH);
                nheight = (int)Math.Round((double)PageSizeArray[index, 1] / 1000 * Twips.TWIPS_PER_INCH);
            }
            if (FOrientation == OrientationType.Landscape)
            {
                int nwidth2 = nwidth;
                nwidth = nheight;
                nheight = nwidth2;
            }
            return (new Point(nwidth, nheight));
        }
        /// <summary>
        /// Obtain current page size and also an index to the PageSizeArray
        /// </summary>
        /// <param name="indexqt">Output parameter, it will be filled with the index inside the PageSizeArray</param>
        /// <returns>Returns the size of the page in twips</returns>
		override public Point GetPageSize(out int indexqt)
        {
            indexqt = 0;
            Point apoint = new Point(11904, 16836);
            return apoint;
        }
        /// <summary>
        /// Create a Font object from a MetaObjectText structure
        /// </summary>
        /// <param name="page">MetaFilePage</param>
        /// <param name="obj">MetaObjectText, containing information to create the font</param>
        /// <returns>A Font object, created with parameter information</returns>
		public Font FontFromObject(MetaPage page, MetaObjectText obj)
        {
            const float MIN_FONT_SIZE = 2.3F;
            int intfontstyle = obj.FontStyle;
            float fontsize = (float)obj.FontSizeDecimal;
            fontsize = fontsize * Scale;
            if (fontsize < MIN_FONT_SIZE)
                fontsize = MIN_FONT_SIZE;
            string fontname = page.GetWFontNameText(obj);
            if (stock_font != null && fontname == stock_fontname && fontsize == stock_fontsize && intfontstyle == stock_style)
            {
                return stock_font;
            }
            else
            {
                FontStyle astyle = new FontStyle();
                if ((intfontstyle & 1) > 0)
                    astyle = astyle | FontStyle.Bold;
                if ((intfontstyle & 2) > 0)
                    astyle = astyle | FontStyle.Italic;
                if ((intfontstyle & 4) > 0)
                    astyle = astyle | FontStyle.Underline;
                if ((intfontstyle & 8) > 0)
                    astyle = astyle | FontStyle.Strikeout;
                float nfontsize = fontsize;
                //                if (fontsize == 11)
                //                    nfontsize = 12f;
                stock_font = new Font(page.GetWFontNameText(obj), nfontsize, astyle);
                stock_fontname = fontname;
                stock_fontsize = fontsize;
                stock_style = intfontstyle;

                return stock_font;
            }
        }
        /// <summary>
        /// Create a Font object from a TextObjectStruct structure
        /// </summary>
        /// <param name="objt">TextObjectStruct structure with text parameters like font name, size and style</param>
        /// <returns>Returns a Font object created from parameter information</returns>
		public Font FontFromStruct(TextObjectStruct objt)
        {
            FontStyle astyle = new FontStyle();
            int intfontstyle = objt.FontStyle;
            if ((intfontstyle & 1) > 0)
                astyle = astyle | FontStyle.Bold;
            if ((intfontstyle & 2) > 0)
                astyle = astyle | FontStyle.Italic;
            if ((intfontstyle & 4) > 0)
                astyle = astyle | FontStyle.Underline;
            if ((intfontstyle & 8) > 0)
                astyle = astyle | FontStyle.Strikeout;
            Font newfont = new Font(objt.WFontName, (float)objt.FontSizeDecimal, astyle);
            return newfont;
        }
        /// <summary>
        /// Generates a GDI+ StringFormat instance configured according to the alignment and wrapping properties.
        /// </summary>
        /// <param name="Alignment">The horizontal and vertical text alignment flag.</param>
        /// <param name="CutText">If true, clips text to layout bounds; if false, prevents clipping.</param>
        /// <param name="WordWrap">If true, enables word wrapping.</param>
        /// <param name="RightToLeft">If true, sets right-to-left layout direction.</param>
        /// <returns>A configured StringFormat instance.</returns>
        public static StringFormat IntAlignToStringFormat(int Alignment, bool CutText, bool WordWrap, bool RightToLeft)
        {
            StringFormat fl = new StringFormat();
            fl.HotkeyPrefix = HotkeyPrefix.None;

            fl.FormatFlags = (StringFormatFlags)0;
            fl.Alignment = StringAlignment.Near;
            fl.LineAlignment = StringAlignment.Near;
            if (!CutText)
            {
                fl.FormatFlags = fl.FormatFlags | StringFormatFlags.NoClip;
                fl.Trimming = StringTrimming.None;
            }
            if (!WordWrap)
                fl.FormatFlags = fl.FormatFlags | StringFormatFlags.NoWrap;
            if (RightToLeft)
                fl.FormatFlags = fl.FormatFlags | StringFormatFlags.DirectionRightToLeft;
            if ((Alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
                fl.Alignment = StringAlignment.Far;
            if ((Alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                fl.Alignment = StringAlignment.Center;
            if ((Alignment & MetaFile.AlignmentFlags_AlignBottom) > 0)
                fl.LineAlignment = StringAlignment.Far;
            if ((Alignment & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                fl.LineAlignment = StringAlignment.Center;
            return fl;
        }
        /// <summary>
        /// Generates a StringFormat from formatting information at MetaObjectText structure
        /// </summary>
        /// <param name="obj">MetaObjectText structure containint CutText,WordWrap and Alignment</param>
        /// <returns>Returns a StringFormat usable in any System.Drawing function</returns>
        public StringFormat MetaObjectToStringFormat(MetaObjectText obj)
        {
            bool wordWrap = obj.WordWrap;
            if ((obj.Alignment & MetaFile.AlignmentFlags_SingleLine)>0)
            {
                wordWrap = false;
            }
            if (fl == null || stock_WordWrap != wordWrap || stock_RightToLeft != obj.RightToLeft
                || stock_Alignment != obj.Alignment || obj.CutText != stock_CutText)
            {
                if (fl == null)
                    fl = new StringFormat();
                fl.HotkeyPrefix = HotkeyPrefix.None;

                fl.FormatFlags = (StringFormatFlags)0;
                fl.Alignment = StringAlignment.Near;
                fl.LineAlignment = StringAlignment.Near;


                if (!obj.CutText)
                {
                    fl.FormatFlags = fl.FormatFlags | StringFormatFlags.NoClip;
                    fl.Trimming = StringTrimming.None;
                }
                if (!wordWrap)
                    fl.FormatFlags = fl.FormatFlags | StringFormatFlags.NoWrap;
                if (obj.RightToLeft)
                    fl.FormatFlags = fl.FormatFlags | StringFormatFlags.DirectionRightToLeft;
                if ((obj.Alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
                    fl.Alignment = StringAlignment.Far;
                if ((obj.Alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                    fl.Alignment = StringAlignment.Center;
                if ((obj.Alignment & MetaFile.AlignmentFlags_AlignBottom) > 0)
                    fl.LineAlignment = StringAlignment.Far;
                if ((obj.Alignment & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                    fl.LineAlignment = StringAlignment.Center;
                stock_CutText = obj.CutText;
                stock_Alignment = obj.Alignment;
                stock_RightToLeft = obj.RightToLeft;
                stock_WordWrap = obj.WordWrap;
            }
            return fl;
        }

        /// <summary>
        /// Generates a StringFormat from formatting information at TextObjectStruct structure
        /// </summary>
        /// <param name="obj">TextObjectStruct structure containint CutText,WordWrap and Alignment</param>
        /// <returns>Returns a StringFormat usable in any System.Drawing function</returns>
		public static StringFormat MetStructToStringFormat(TextObjectStruct obj)
        {
            StringFormat fl = new StringFormat();
            fl.HotkeyPrefix = HotkeyPrefix.None;
            fl.FormatFlags = (StringFormatFlags)0;

            if (!obj.CutText)
            {
                fl.FormatFlags = fl.FormatFlags | StringFormatFlags.NoClip;
                fl.Trimming = StringTrimming.None;
            }
            if (!obj.WordWrap)
                fl.FormatFlags = fl.FormatFlags | StringFormatFlags.NoWrap;
            if (obj.RightToLeft)
                fl.FormatFlags = fl.FormatFlags | StringFormatFlags.DirectionRightToLeft;
            if ((obj.Alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
                fl.Alignment = StringAlignment.Far;
            if ((obj.Alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                fl.Alignment = StringAlignment.Center;
            if ((obj.Alignment & MetaFile.AlignmentFlags_AlignBottom) > 0)
                fl.LineAlignment = StringAlignment.Far;
            if ((obj.Alignment & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                fl.LineAlignment = StringAlignment.Center;
            return fl;
        }
        private Rectangle SquareRect(Rectangle arec)
        {
            int Left = arec.Left;
            int Top = arec.Top;
            int Width = arec.Width;
            int Height = arec.Height;
            if (Width > Height)
            {
                Left = Left + (Width - Height) / 2;
                Width = Height;
            }
            else
            {
                Top = Top + (Height - Width) / 2;
                Height = Width;
            }

            return new Rectangle(Left, Top, Width, Height);
        }
        /// <summary>
        /// Draws the specified text string within the given rectangle using GDI+.
        /// </summary>
        /// <param name="gr">The target graphics context.</param>
        /// <param name="atext">The string text to draw.</param>
        /// <param name="font">The font to apply.</param>
        /// <param name="brush">The brush defining fill color.</param>
        /// <param name="arec">The bounds of the layout rectangle.</param>
        /// <param name="sformat">The formatting options.</param>
        public virtual void DrawString(Graphics gr, string atext, Font font, Brush brush, Rectangle arec, StringFormat sformat)
        {
            //graph.TextRenderingHint = TextRenderingHint.SingleBitPerPixel;
            //gr.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;

            gr.DrawString(atext, font, brush, arec, sformat);

        }
        /// <summary>
        /// Draws the specified text string at the given coordinates using GDI+.
        /// </summary>
        /// <param name="gr">The target graphics context.</param>
        /// <param name="atext">The string text to draw.</param>
        /// <param name="font">The font to apply.</param>
        /// <param name="brush">The brush defining fill color.</param>
        /// <param name="posx">The horizontal coordinate where drawing starts.</param>
        /// <param name="posy">The vertical coordinate where drawing starts.</param>
        /// <param name="sformat">The formatting options.</param>
        public virtual void DrawString(Graphics gr, string atext, Font font, Brush brush, float posx, float posy, StringFormat sformat)
        {
            // gr.TextRenderingHint = TextRenderingHint.AntiAlias;
            //graph.TextRenderingHint = TextRenderingHint.SingleBitPerPixel;
            gr.DrawString(atext, font, brush, posx, posy, sformat);
        }
        /// <summary>
        /// Measures the width, height, and character alignment fit of the specified text.
        /// </summary>
        /// <param name="gr">The target graphics context.</param>
        /// <param name="atext">The string text to measure.</param>
        /// <param name="font">The font to apply.</param>
        /// <param name="layoutarea">The maximum boundary size allowed.</param>
        /// <param name="sformat">The formatting options.</param>
        /// <param name="charsfit">Output parameter: receives the number of characters that fit in the layout area.</param>
        /// <param name="linesfit">Output parameter: receives the number of lines of text that fit in the layout area.</param>
        /// <returns>A SizeF containing the measured dimensions.</returns>
        public virtual SizeF MeasureString(Graphics gr, string atext, Font font, SizeF layoutarea, StringFormat sformat, out int charsfit, out int linesfit)
        {
            return gr.MeasureString(atext, font, layoutarea, sformat, out charsfit, out linesfit);
        }

        /// <summary>
        /// Draws an object, into a Graphics surface
        /// </summary>
        /// <param name="graph">The grapchis surface</param>
        /// <param name="page">The MetaFilePage that contains the object</param>
        /// <param name="obj">The object to be drawn</param>
		public void DrawObject(Graphics graph, MetaPage page, MetaObject obj)
        {
            float dpix = graph.DpiX;
            float dpiy = graph.DpiY;
            graph.InterpolationMode = InterpolationMode.HighQualityBicubic;
            int atop, aleft;
            if (UseHardMargin)
            {
                atop = obj.Top - HardMarginY;
                aleft = obj.Left - HardMarginX;
            }
            else
            {
                atop = obj.Top;
                aleft = obj.Left;
            }
            Rectangle arec = new Rectangle((int)Math.Round((float)aleft * dpix / 1440 * Scale),
                 (int)Math.Round((float)atop * dpiy / 1440 * Scale),
                 (int)Math.Round((float)obj.Width * dpix / 1440 * Scale),
                 (int)Math.Round((float)obj.Height * dpiy / 1440 * Scale));
            switch (obj.MetaType)
            {
                case MetaObjectType.Text:
                    MetaObjectText objt = (MetaObjectText)obj;
                    bool selected = false;
                    Font font = FontFromObject(page, objt);
                    Color BackColor = GraphicUtils.ColorFromInteger(objt.BackColor);
                    Color FontColor = GraphicUtils.ColorFromInteger(objt.FontColor);
                    // Change colors if drawselecte
                    if (DrawFound)
                    {
                        if (page.MetaFile.ObjectFound(obj))
                        {
                            BackColor = SystemColors.Highlight;
                            FontColor = SystemColors.HighlightText;
                            selected = true;
                        }
                    }
                    bool drawbackground = (!objt.Transparent) || selected;
                    if (stock_brush == null || stock_brushcolor != FontColor)
                    {
                        if (stock_brush != null)
                            stock_brush.Dispose();
                        stock_brush = new SolidBrush(FontColor);
                        stock_brushcolor = FontColor;
                    }
                    string atext = page.GetText(objt);
                    // Implement text rotation here
                    // by using Transform matrix for Graphics
                    //					graph.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
                    if (objt.FontRotation != 0)
                    {
                        graph.TranslateTransform(arec.Left, arec.Top);
                        graph.RotateTransform(-objt.FontRotation / 10);
                        arec = new Rectangle(0, 0, arec.Width, arec.Height);
                        aleft = 0;
                        atop = 0;
                    }
                    if (drawbackground)
                    {
                        if (stock_backbrush == null || stock_backbrushcolor != BackColor)
                        {
                            if (stock_backbrush != null)
                                stock_backbrush.Dispose();
                            stock_backbrush = new SolidBrush(BackColor);
                            stock_backbrushcolor = BackColor;
                        }
                        Point oldextent = new Point(objt.Width, objt.Height);
                        Point extent;
                        if (UseExactPDFText || (!objt.RightToLeft && ((objt.Alignment & MetaFile.AlignmentFlags_AlignHJustify) > 0) || (objt.Type1Font == PDFFontType.Linked) || (objt.Type1Font == PDFFontType.Embedded) || (CurrentMetafile.PDFConformance == PDFConformanceType.PDF_A_3)))
                        {
                            if (npdfdriver == null)
                                npdfdriver = new PrintOutPDF();
                            npdfdriver.ForceComplexShaping = UseExactPDFText;
                            // Override Type1Font only on the local struct: mutating the metafile
                            // object would alter how it renders in later draws (preview vs print).
                            TextObjectStruct textstruct = TextObjectStruct.FromMetaObjectText(page, objt);
                            textstruct.Type1Font = PDFFontType.Linked;
                            extent = npdfdriver.TextExtent(textstruct, oldextent);
                        }
                        else
                            extent = TextExtent(TextObjectStruct.FromMetaObjectText(page, objt), oldextent);
                        int bleft, btop, bwidth, bheight;
                        if ((objt.Alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                            bleft = aleft + obj.Width / 2 - extent.X / 2;
                        else
                            if ((objt.Alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
                            bleft = aleft + obj.Width - extent.X;
                        else
                            bleft = aleft;
                        if ((objt.Alignment & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                            btop = atop + obj.Height / 2 - extent.Y / 2;
                        else
                            if ((objt.Alignment & MetaFile.AlignmentFlags_AlignBottom) > 0)
                            btop = atop + obj.Height - extent.Y;
                        else
                            btop = atop;

                        bwidth = extent.X;
                        bheight = extent.Y;
                        if ((objt.Alignment & MetaFile.AlignmentFlags_AlignHJustify) > 0)
                        {
                            bwidth = obj.Width;
                        }

                        Rectangle nrec = new Rectangle((int)Math.Round((float)bleft * dpix / 1440 * Scale),
                            (int)Math.Round((float)btop * dpiy / 1440 * Scale),
                            (int)Math.Round((float)bwidth * dpix / 1440 * Scale),
                            (int)Math.Round((float)bheight * dpiy / 1440 * Scale));
                        graph.FillRectangle(stock_backbrush, nrec);
                    }
                    // Text justify is implemented separaterly
                    if (objt.IsHtml)
                    {
                        TextRectHtml(graph, new Rectangle(aleft, atop, obj.Width, obj.Height), TextObjectStruct.FromMetaObjectText(page, objt), font, stock_brush);
                    }
                    else if (UseExactPDFText && objt.FontRotation == 0 &&
                             ((objt.Alignment & MetaFile.AlignmentFlags_AlignHJustify) == 0))
                    {
                        // Route plain text (LTR and RTL) through the glyph-perfect path so the
                        // printed output matches the PDF preview (same DirectWrite/HarfBuzz
                        // shaping + glyph-indexed ExtTextOutW the PDF subsystem uses). Justified
                        // and rotated text keep their own paths.
                        TextRectHtml(graph, new Rectangle(aleft, atop, obj.Width, obj.Height), TextObjectStruct.FromMetaObjectText(page, objt), font, stock_brush);
                    }
                    else if ((!objt.RightToLeft || UseExactPDFText) &&
                         (((objt.Alignment & MetaFile.AlignmentFlags_AlignHJustify) > 0) || (objt.Type1Font == PDFFontType.Linked) || (objt.Type1Font == PDFFontType.Embedded) || (CurrentMetafile.PDFConformance == PDFConformanceType.PDF_A_3)
                         ))
                    {
                        TextRectJustify(graph, new Rectangle(aleft, atop, obj.Width, obj.Height), TextObjectStruct.FromMetaObjectText(page, objt), font, stock_brush);
                    }
                    else
                    {
                        if ((objt.Alignment & MetaFile.AlignmentFlags_SingleLine)>0)
                        {
                            atext = atext.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", "");
                        }
                        DrawString(graph, atext, font, stock_brush, arec, MetaObjectToStringFormat(objt));
                    }
                    if (objt.FontRotation != 0)
                    {
                        graph.ResetTransform();
                    }
                    break;
                case MetaObjectType.Draw:
                    MetaObjectDraw objd = (MetaObjectDraw)obj;
                    bool drawoutside = true;
                    bool drawinside = true;
                    Pen apen = new Pen(GraphicUtils.ColorFromInteger(objd.PenColor), (float)objd.PenWidth / 1440 * dpix * Scale);
                    switch (objd.PenStyle)
                    {
                        case 1:
                            apen.DashStyle = DashStyle.Dash;
                            break;
                        case 2:
                            apen.DashStyle = DashStyle.Dot;
                            break;
                        case 3:
                            apen.DashStyle = DashStyle.DashDot;
                            break;
                        case 4:
                            apen.DashStyle = DashStyle.DashDotDot;
                            break;
                        case 5:
                            drawoutside = false;
                            break;
                    }
                    HatchStyle hstyle = HatchStyle.SolidDiamond;
                    switch ((BrushType)objd.BrushStyle)
                    {
                        case BrushType.Clear:
                            drawinside = false;
                            break;
                        case BrushType.Horizontal:
                            hstyle = HatchStyle.Horizontal;
                            break;
                        case BrushType.Vertical:
                            hstyle = HatchStyle.Vertical;
                            break;
                        case BrushType.ADiagonal:
                            hstyle = HatchStyle.LightUpwardDiagonal;
                            break;
                        case BrushType.BDiagonal:
                            hstyle = HatchStyle.LightDownwardDiagonal;
                            break;
                        case BrushType.ACross:
                            hstyle = HatchStyle.Cross;
                            break;
                        case BrushType.BCross:
                            hstyle = HatchStyle.DiagonalCross;
                            break;
                        case BrushType.Dense1:
                            hstyle = HatchStyle.Percent10;
                            break;
                        case BrushType.Dense2:
                            hstyle = HatchStyle.Percent20;
                            break;
                        case BrushType.Dense3:
                            hstyle = HatchStyle.Percent20;
                            break;
                        case BrushType.Dense4:
                            hstyle = HatchStyle.Percent40;
                            break;
                        case BrushType.Dense5:
                            hstyle = HatchStyle.Percent50;
                            break;
                        case BrushType.Dense6:
                            hstyle = HatchStyle.Percent60;
                            break;
                        case BrushType.Dense7:
                            hstyle = HatchStyle.Percent70;
                            break;
                    }
                    Brush abrush;
                    if (hstyle == HatchStyle.SolidDiamond)
                        abrush = new SolidBrush(GraphicUtils.ColorFromInteger(objd.BrushColor));
                    else
                        abrush = new HatchBrush(hstyle, GraphicUtils.ColorFromInteger(objd.BrushColor), Color.Empty);
                    ShapeType shape = (ShapeType)objd.DrawStyle;
                    if ((shape == ShapeType.Square) || (shape == ShapeType.RoundSquare)
                        || (shape == ShapeType.Circle))
                        arec = SquareRect(arec);
                    switch (shape)
                    {
                        case ShapeType.Rectangle:
                        case ShapeType.Square:
                            if (drawinside)
                                graph.FillRectangle(abrush, arec);
                            if (drawoutside)
                                graph.DrawRectangle(apen, arec.Left, arec.Top, arec.Width, arec.Height);
                            break;
                        case ShapeType.RoundRect:
                        case ShapeType.RoundSquare:
                            // Rounded rectangles implemented using a GraphicsPath instead of a rectangle (Alessio Pollero)
                            const int CornerRadius = 45;
                            int strokeOffset = Convert.ToInt32(Math.Ceiling(apen.Width));
                            arec = Rectangle.Inflate(arec, -strokeOffset, -strokeOffset);
                            apen.EndCap = apen.StartCap = LineCap.Round;
                            GraphicsPath gfxPath = new GraphicsPath();
                            gfxPath.AddArc(arec.X, arec.Y, CornerRadius, CornerRadius, 180, 90);
                            gfxPath.AddArc(arec.X + arec.Width - CornerRadius, arec.Y, CornerRadius, CornerRadius, 270, 90);
                            gfxPath.AddArc(arec.X + arec.Width - CornerRadius, arec.Y + arec.Height - CornerRadius, CornerRadius, CornerRadius, 0, 90);
                            gfxPath.AddArc(arec.X, arec.Y + arec.Height - CornerRadius, CornerRadius, CornerRadius, 90, 90);
                            gfxPath.CloseAllFigures();


                            if (drawinside)
                                graph.FillPath(abrush, gfxPath);
                            if (drawoutside)
                                graph.DrawPath(apen, gfxPath);
                            break;
                        case ShapeType.Ellipse:
                        case ShapeType.Circle:
                            if (drawinside)
                                graph.FillEllipse(abrush, arec);
                            if (drawoutside)
                                graph.DrawEllipse(apen, arec.Left, arec.Top, arec.Width, arec.Height);
                            break;
                        case ShapeType.HorzLine:
                            if (drawoutside)
                                graph.DrawLine(apen, arec.Left, arec.Top, arec.Left + arec.Width, arec.Top);
                            break;
                        case ShapeType.VertLine:
                            if (drawoutside)
                                graph.DrawLine(apen, arec.Left, arec.Top, arec.Left, arec.Top + arec.Height);
                            break;
                        case ShapeType.Oblique1:
                            if (drawoutside)
                                graph.DrawLine(apen, arec.Left, arec.Top, arec.Left + arec.Width, arec.Top + arec.Height);
                            break;
                        case ShapeType.Oblique2:
                            if (drawoutside)
                                graph.DrawLine(apen, arec.Left, arec.Top + arec.Height, arec.Left + arec.Width, arec.Top);
                            break;

                    }
                    break;
                case MetaObjectType.Image:
                    MetaObjectImage obji = (MetaObjectImage)obj;
                    if ((obji.PreviewOnly) && (!Previewing))
                        return;
                    System.Drawing.Image abit = null;
                    MemoryStream astream = page.GetStream(obji);
                    try
                    {
                        abit = Image.FromStream(astream);
                    }
                    catch
                    {
                        // Catch image reading errors, image will not print
                        // a red rectangle will print instead
                    }
                    //Make trasparent the image background if necessary
                    // This crashes some bitmaps
                    //abit.MakeTransparent();
                    Rectangle destrec = arec;
                    if (abit == null)
                    {
                        graph.DrawRectangle(Pens.Red, destrec);
                    }
                    else
                    {
                        ImageDrawStyleType dstyle = (ImageDrawStyleType)obji.DrawImageStyle;
                        float dpires = obji.DPIRes;
                        float bitwidth = abit.Width;
                        float bitheight = abit.Height;
                        //RectangleF srcrec=new RectangleF(0,0,bitwidth-1,bitheight-1);
                        Rectangle srcrec = new Rectangle(0, 0, (int)Math.Round(bitwidth), (int)Math.Round(bitheight));
                        switch (dstyle)
                        {
                            case ImageDrawStyleType.Crop:
                                double propx = (double)destrec.Width / bitwidth;
                                double propy = (double)destrec.Height / bitheight;
                                int H = 0;
                                int W = 0;
                                if (propy > propx)
                                {
                                    H = Convert.ToInt32(Math.Round(destrec.Height * propx / propy));
                                    destrec = new Rectangle(destrec.Left, Convert.ToInt32(destrec.Top + (destrec.Height - H) / 2), destrec.Width, H);
                                }
                                else
                                {
                                    W = Convert.ToInt32(destrec.Width * propy / propx);
                                    destrec = new Rectangle(destrec.Left + (destrec.Width - W) / 2, destrec.Top, W, destrec.Height);
                                }
                                graph.DrawImage(abit, destrec, srcrec, GraphicsUnit.Pixel);

                                /*Rectangle olddest = destrec;
                                destrec = new Rectangle(arec.Left, arec.Top, (int)Math.Round((float)abit.Width / dpires * dpix * Scale), (int)Math.Round((float)abit.Height / dpires * dpiy * Scale));
                                if (srcrec.Width > 0)
                                {
                                    float imaratio = (float)destrec.Width / (float)srcrec.Width;
                                    // Center image
                                    if (srcrec.Width * imaratio < olddest.Width)
                                        destrec = new Rectangle(System.Convert.ToInt32(destrec.Left + (olddest.Width - srcrec.Width * imaratio) / 2),
                                            destrec.Top, destrec.Width, destrec.Height);
                                    else
                                    {
                                        if (srcrec.Width * imaratio > olddest.Width)
                                        {
                                            srcrec = new Rectangle(0,0,System.Convert.ToInt32((srcrec.Width * imaratio-olddest.Width)/imaratio),
                                                srcrec.Height);
                                            imaratio = (float)destrec.Width / (float)srcrec.Width;
                                            srcrec = new Rectangle(0, 0, srcrec.Width,
                                                System.Convert.ToInt32(srcrec.Height / imaratio));
                                        }
                                    }
                                    if (srcrec.Height * imaratio < olddest.Height)
                                        destrec = new Rectangle(System.Convert.ToInt32(destrec.Left + (olddest.Height - srcrec.Height * imaratio) / 2),
                                            destrec.Top, destrec.Width, destrec.Height);
                                    graph.DrawImage(abit, destrec, srcrec, GraphicsUnit.Pixel);
                                }*/
                                break;
                            case ImageDrawStyleType.Full:
                                destrec = new Rectangle(arec.Left, arec.Top, (int)Math.Round((float)abit.Width / dpires * dpix * Scale), (int)Math.Round((float)abit.Height / dpires * dpiy * Scale));
                                if (destrec.Width < arec.Width && !obji.PreviewOnly)
                                    destrec = new Rectangle(destrec.Left + (arec.Width - destrec.Width) / 2, destrec.Top,
                                        destrec.Width, destrec.Height);
                                if (destrec.Height < arec.Height && !obji.PreviewOnly)
                                    destrec = new Rectangle(destrec.Left, destrec.Top + (arec.Height - destrec.Height) / 2,
                                        destrec.Width, destrec.Height);
                                graph.DrawImage(abit, destrec, srcrec, GraphicsUnit.Pixel);
                                break;
                            case ImageDrawStyleType.Stretch:
                                graph.DrawImage(abit, destrec, srcrec, GraphicsUnit.Pixel);
                                break;
                            case ImageDrawStyleType.Tile:
                                TextureBrush br2 = new TextureBrush(abit);
                                graph.FillRectangle(br2, destrec);
                                break;
                            case ImageDrawStyleType.Tiledpi:
                                // Pending, scale image to adjust dpi brush
                                TextureBrush br = new TextureBrush(abit, srcrec);
                                graph.FillRectangle(br, destrec);
                                break;
                        }
                    }
                    break;
            }

        }
        private void IntDrawPage(MetaFile meta, MetaPage page, Graphics gr)
        {
            for (int i = 0; i < page.Objects.Count; i++)
            {
                DrawObject(gr, page, page.Objects[i]);
            }
        }
        /// <summary>
        /// Draws all the objects inside a page to the Bitmap Output
        /// </summary>
        /// <param name="meta">MetaFile containing the page</param>
        /// <param name="page">MetaFilePage to be drawn into Output</param>
		override public void DrawPage(MetaFile meta, MetaPage page)
        {
            if (Output == null)
                throw new Exception("Ouptut not specified in printoutnet");
            Graphics gr = Graphics.FromImage(Output);

            if (OptimizeWMF != WMFOptimization.None)
            {
                if (page.WindowsMetafile == null)
                {
                    EmfType wmftype = EmfType.EmfPlusOnly;
                    if (OptimizeWMF == WMFOptimization.Gdi)
                        wmftype = EmfType.EmfOnly;
                    else
                    if (OptimizeWMF == WMFOptimization.Gdiplus)
                        wmftype = EmfType.EmfPlusDual;

                    int awidth = (int)Math.Round(bitmap.HorizontalResolution * meta.CustomX / 1440);
                    int aheight = (int)Math.Round(bitmap.VerticalResolution * meta.CustomY / 1440);
                    float oldscale = Scale;
                    try
                    {
                        Scale = bitmap.HorizontalResolution / Output.HorizontalResolution;
                        Rectangle arec = new Rectangle(0, 0, awidth, aheight);
                        System.Drawing.Imaging.Metafile wmf;
                        IntPtr dc = gbitmap.GetHdc();
                        try
                        {
                            wmf = new System.Drawing.Imaging.Metafile(dc, arec, MetafileFrameUnit.Pixel, wmftype);
                        }
                        finally
                        {
                            gbitmap.ReleaseHdc(dc);
                        }
                        Graphics gr2 = Graphics.FromImage(wmf);
                        try
                        {
                            gr2.FillRectangle(new SolidBrush(GraphicUtils.ColorFromInteger(meta.BackColor)), 0, 0, awidth, aheight);
                            IntDrawPage(meta, page, gr2);
                        }
                        finally
                        {
                            gr2.Dispose();
                        }
                        page.WindowsMetafile = wmf;
                        page.WindowsMetafileScale = Scale;
                    }
                    finally
                    {
                        Scale = oldscale;
                    }
                }
                gr.DrawImage((System.Drawing.Imaging.Metafile)page.WindowsMetafile, new Rectangle(0, 0, Output.Width, Output.Height));
            }
            else
            {
                page.WindowsMetafileScale = bitmap.HorizontalResolution / Output.HorizontalResolution;
                gr.FillRectangle(new SolidBrush(GraphicUtils.ColorFromInteger(meta.BackColor)), 0, 0, Output.Width, Output.Height);
                IntDrawPage(meta, page, gr);
            }
        }

        // GDI P/Invoke declarations for HTML glyph rendering
        private const uint ETO_GLYPH_INDEX = 0x0010;
        private const int TRANSPARENT = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct TEXTMETRIC
        {
            public int tmHeight;
            public int tmAscent;
            public int tmDescent;
            public int tmInternalLeading;
            public int tmExternalLeading;
            public int tmAveCharWidth;
            public int tmMaxCharWidth;
            public int tmWeight;
            public int tmOverhang;
            public int tmDigitizedAspectX;
            public int tmDigitizedAspectY;
            public char tmFirstChar;
            public char tmLastChar;
            public char tmDefaultChar;
            public char tmBreakChar;
            public byte tmItalic;
            public byte tmUnderlined;
            public byte tmStruckOut;
            public byte tmPitchAndFamily;
            public byte tmCharSet;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern bool ExtTextOutW(IntPtr hdc, int x, int y, uint options,
            IntPtr lpRect, ushort[] lpString, uint count, int[] lpDx);

        [DllImport("gdi32.dll")]
        private static extern bool GetTextMetricsW(IntPtr hdc, out TEXTMETRIC lptm);

        [DllImport("gdi32.dll")]
        private static extern uint SetTextColor(IntPtr hdc, uint color);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private const uint OBJ_FONT = 6;

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetCurrentObject(IntPtr hdc, uint type);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(uint color);

        [DllImport("user32.dll")]
        private static extern int FillRect(IntPtr hdc, ref RECT rect, IntPtr brush);

        [DllImport("gdi32.dll")]
        private static extern int SetBkMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int index);

        [DllImport("gdi32.dll")]
        private static extern int SaveDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool RestoreDC(IntPtr hdc, int nSavedDC);

        [DllImport("gdi32.dll")]
        private static extern int SetGraphicsMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll")]
        private static extern bool SetWorldTransform(IntPtr hdc, float[] xform);

        [DllImport("gdi32.dll")]
        private static extern int IntersectClipRect(IntPtr hdc, int left, int top, int right, int bottom);

        private const int LOGPIXELSY = 90;

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFontW(
            int cHeight, int cWidth, int cEscapement, int cOrientation,
            int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut,
            uint iCharSet, uint iOutPrecision, uint iClipPrecision,
            uint iQuality, uint iPitchAndFamily, string pszFaceName);

        private const int FW_NORMAL = 400;
        private const int FW_BOLD = 700;
        private const uint DEFAULT_CHARSET = 1;
        private const uint OUT_DEFAULT_PRECIS = 0;
        private const uint CLIP_DEFAULT_PRECIS = 0;
        private const uint ANTIALIASED_QUALITY = 4;
        private const uint DEFAULT_PITCH = 0;

        // A COLORREF keeps red in the low byte, as the colors of the report do
        private static uint ToColorRef(int color)
        {
            Color rgb = GraphicUtils.ColorFromInteger(color);
            return (uint)(rgb.R | (rgb.G << 8) | (rgb.B << 16));
        }

        /// <summary>
        /// Creates an HFONT sized correctly for the rendering context.
        /// Uses the same DPI as pixel position calculations (from gr.DpiY) to ensure
        /// font size and glyph positions are always proportional.
        /// </summary>
        private IntPtr CreateFontForDC(IntPtr hdc, string family, float sizeInPoints, FontStyle style, float dpiY, float scale)
        {
            int dcDpi = GetDeviceCaps(hdc, LOGPIXELSY);
            if (dcDpi == 0) dcDpi = 96;
            double effectiveScale = (dpiY * scale) / dcDpi;
            int height = -(int)Math.Round(sizeInPoints * dcDpi / 72.0 * effectiveScale);
            int weight = (style & FontStyle.Bold) != 0 ? FW_BOLD : FW_NORMAL;
            uint italic = (style & FontStyle.Italic) != 0 ? 1u : 0u;
            uint underline = (style & FontStyle.Underline) != 0 ? 1u : 0u;
            uint strikeOut = (style & FontStyle.Strikeout) != 0 ? 1u : 0u;
            return CreateFontW(height, 0, 0, 0, weight, italic, underline, strikeOut,
                DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                ANTIALIASED_QUALITY, DEFAULT_PITCH, family);
        }

        /// <summary>
        /// Renders HTML-formatted text onto a Graphics surface, handling parsing, tags, and formatting.
        /// </summary>
        /// <param name="gr">The target graphics context.</param>
        /// <param name="arect">The layout boundary rectangle.</param>
        /// <param name="atext">The text object structure containing formatting, style and raw HTML text.</param>
        /// <param name="nfont">The fallback font used when no HTML tags specify a font.</param>
        /// <param name="sbrush">The fallback solid brush used when no HTML tags specify a color.</param>
        protected void TextRectHtml(Graphics gr, Rectangle arect, TextObjectStruct atext, Font nfont, SolidBrush sbrush)
        {
            float intdpix = gr.DpiX;
            float intdpiy = gr.DpiY;

            // Use the PDF driver for line metrics (vertical alignment, line count)
            if (npdfdriver == null)
            {
                npdfdriver = new PrintOutPDF();
            }
            npdfdriver.PDFConformance = CurrentMetafile.PDFConformance;
            Point full_extent = new Point(arect.Width, arect.Height);
            var linfos = TextExtentLineInfo(atext, ref full_extent);
            Rectangle recsize = new Rectangle(0, 0, full_extent.X, full_extent.Y);

            int Alignment = atext.Alignment;
            int posy = arect.Top;
            if ((Alignment & MetaFile.AlignmentFlags_AlignBottom) > 0)
                posy = arect.Bottom - recsize.Height;
            if ((Alignment & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                posy = arect.Top + (((arect.Bottom - arect.Top) - recsize.Bottom) / 2);

            // Base font style from element
            bool baseBold = (atext.FontStyle & 1) > 0;
            bool baseItalic = (atext.FontStyle & 2) > 0;
            bool baseUnderline = (atext.FontStyle & 4) > 0;
            bool baseStrikeOut = (atext.FontStyle & 8) > 0;

            // Shared variables for both preview and print paths
            uint origColorRef = ToColorRef(atext.FontColor);
            float baseFontSizePt = Scale > 0 ? nfont.Size / Scale : nfont.Size;
            int ascent = 0;

            // The rotation of the text is in the Graphics, and its DC does not have it
            const int GM_ADVANCED = 2;
            float[] transform = null;
            if (atext.FontRotation != 0)
            {
                using (System.Drawing.Drawing2D.Matrix matrix = gr.Transform)
                    transform = matrix.Elements;
            }
            int rotatedDC = 0;
            int graphicsMode = 0;

            // Get GDI DC for ExtTextOutW
            IntPtr hdc = gr.GetHdc();
            int savedDC = 0;
            try
            {
                SetBkMode(hdc, TRANSPARENT);

                // Apply clipping if CutText is enabled
                if (atext.CutText)
                {
                    savedDC = SaveDC(hdc);
                    int clipLeft = (int)Math.Round(arect.Left * intdpix / 1440 * Scale);
                    int clipTop = (int)Math.Round(arect.Top * intdpiy / 1440 * Scale);
                    int clipRight = (int)Math.Round(arect.Right * intdpix / 1440 * Scale);
                    int clipBottom = (int)Math.Round(arect.Bottom * intdpiy / 1440 * Scale);
                    // The box is not turned, as in the PDF
                    int turnX = transform == null ? 0 : (int)Math.Round(transform[4]);
                    int turnY = transform == null ? 0 : (int)Math.Round(transform[5]);
                    IntersectClipRect(hdc, turnX + clipLeft, turnY + clipTop, turnX + clipRight, turnY + clipBottom);
                }
                if (transform != null)
                {
                    rotatedDC = SaveDC(hdc);
                    graphicsMode = SetGraphicsMode(hdc, GM_ADVANCED);
                    SetWorldTransform(hdc, transform);
                }

                for (int i = 0; i < linfos.Count; i++)
                {
                    var linfo = linfos[i];
                    if (i == 0) ascent = linfo.TopPos;

                    if (linfo.Glyphs != null && linfo.Glyphs.Count > 0)
                    {
                        int[] allDx;
                        int[] allPixPos = ComputeGlyphPixPositions(linfo, linfo.GetAlignment(Alignment, atext.RightToLeft), arect, intdpix, out allDx);
                        int nposy = posy + linfo.TopPos - ascent;
                        DrawGlyphBackgrounds(hdc, linfo, allPixPos, allDx, nposy, nfont, baseFontSizePt, baseBold, baseItalic, intdpiy);
                        DrawGlyphRuns(hdc, linfo, allPixPos, allDx, nposy, nfont, baseFontSizePt, origColorRef,
                            baseBold, baseItalic, baseUnderline, baseStrikeOut, intdpiy, intdpix);
                    }
                }
            }
            finally
            {
                if (rotatedDC != 0)
                {
                    RestoreDC(hdc, rotatedDC);
                    SetGraphicsMode(hdc, graphicsMode);
                }
                if (atext.CutText && savedDC != 0)
                    RestoreDC(hdc, savedDC);
                gr.ReleaseHdc(hdc);
            }
        }

        /// <summary>
        /// Computes the device pixel X position of every glyph of a shaped line, applying
        /// horizontal alignment inside arect (twips). Right alignment anchors at the right
        /// edge so rounding error goes left; left/center anchor at the left.
        /// </summary>
        private int[] ComputeGlyphPixPositions(LineInfo linfo, int alignment, Rectangle arect, float intdpix, out int[] allDx)
        {
            int glyphCount = linfo.Glyphs.Count;
            int[] allPixPos = new int[glyphCount];
            allDx = new int[glyphCount];

            if ((alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
            {
                int pixRight = (int)Math.Round(arect.Right * intdpix / 1440 * Scale);
                int cumRight = 0;
                for (int k = glyphCount - 1; k >= 0; k--)
                {
                    cumRight += linfo.Glyphs[k].XAdvance;
                    allPixPos[k] = pixRight - (int)Math.Round(cumRight * intdpix / 1440 * Scale);
                }
            }
            else
            {
                int pixLeft = (int)Math.Round(arect.Left * intdpix / 1440 * Scale);
                if ((alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                {
                    int totalTwips = 0;
                    for (int k = 0; k < glyphCount; k++)
                        totalTwips += linfo.Glyphs[k].XAdvance;
                    int totalPix = (int)Math.Round(totalTwips * intdpix / 1440 * Scale);
                    int rectPix = (int)Math.Round(arect.Right * intdpix / 1440 * Scale) - pixLeft;
                    pixLeft = pixLeft + (rectPix - totalPix) / 2;
                }
                int cumLeft = 0;
                for (int k = 0; k < glyphCount; k++)
                {
                    allPixPos[k] = pixLeft + (int)Math.Round(cumLeft * intdpix / 1440 * Scale);
                    cumLeft += linfo.Glyphs[k].XAdvance;
                }
            }

            for (int k = 0; k < glyphCount - 1; k++)
                allDx[k] = allPixPos[k + 1] - allPixPos[k];
            allDx[glyphCount - 1] = (int)Math.Round(linfo.Glyphs[glyphCount - 1].XAdvance * intdpix / 1440 * Scale);
            return allPixPos;
        }

        /// <summary>
        /// Paints the colors behind the texts of an HTML line before its glyphs: one rectangle for each
        /// stretch with the same color, blanks included, as high as the letters of its fonts over the
        /// baseline (PDFCanvas.DrawTextBackgrounds).
        /// </summary>
        private void DrawGlyphBackgrounds(IntPtr hdc, LineInfo linfo, int[] allPixPos, int[] allDx, int nposy,
            Font nfont, float baseFontSizePt, bool baseBold, bool baseItalic, float intdpiy)
        {
            List<TGlyphPos> glyphs = linfo.Glyphs;
            if (!glyphs.Exists(g => g.HasBackColor))
                return;
            string baseFontName = nfont.FontFamily.Name;
            IntPtr hOldFont = GetCurrentObject(hdc, OBJ_FONT);
            IntPtr currentFont = IntPtr.Zero;
            string curFontFamily = "";
            float curFontSize = -1;
            int curStyle = -1;
            int curTmAscent = 0;
            // The baseline of the line, as DrawGlyphRuns takes it
            currentFont = EnsureFont(hdc, ref curFontFamily, ref curFontSize, ref curStyle, ref curTmAscent,
                baseFontName, baseFontSizePt, (int)nfont.Style & 3, false, false, false, false, intdpiy, Scale, currentFont);
            int baseline = (int)Math.Round(nposy * intdpiy / 1440 * Scale) + curTmAscent;
            int index = 0;
            while (index < glyphs.Count)
            {
                TGlyphPos first = glyphs[index];
                RECT rect = new RECT { Left = allPixPos[index], Top = baseline, Right = allPixPos[index], Bottom = baseline };
                for (; index < glyphs.Count && glyphs[index].HasBackColor == first.HasBackColor && glyphs[index].BackColor == first.BackColor; index++)
                {
                    TGlyphPos g = glyphs[index];
                    rect.Right = allPixPos[index] + allDx[index];
                    if (!g.HasBackColor)
                        continue;
                    currentFont = EnsureFont(hdc, ref curFontFamily, ref curFontSize, ref curStyle, ref curTmAscent,
                        g.FontFamily ?? baseFontName, g.HasFontSize ? g.FontSize : baseFontSizePt, g.GetFontStyle(baseBold, baseItalic),
                        false, false, false, false, intdpiy, Scale, currentFont);
                    GetTextMetricsW(hdc, out TEXTMETRIC tm);
                    rect.Top = Math.Min(rect.Top, baseline - tm.tmAscent);
                    rect.Bottom = Math.Max(rect.Bottom, baseline + tm.tmDescent);
                }
                if (first.HasBackColor)
                {
                    IntPtr brush = CreateSolidBrush(ToColorRef(first.BackColor));
                    FillRect(hdc, ref rect, brush);
                    DeleteObject(brush);
                }
            }
            SelectObject(hdc, hOldFont);
            DeleteObject(currentFont);
        }

        /// <summary>
        /// Draws the glyphs of a shaped line with ExtTextOutW (ETO_GLYPH_INDEX), batching
        /// consecutive glyphs into runs whenever style/family/size/color stay constant.
        /// nposy is the line top in twips; per-run ascent differences are compensated so
        /// all runs share the same baseline.
        /// </summary>
        private void DrawGlyphRuns(IntPtr hdc, LineInfo linfo, int[] allPixPos, int[] allDx, int nposy,
            Font nfont, float baseFontSizePt, uint origColorRef,
            bool baseBold, bool baseItalic, bool baseUnderline, bool baseStrikeOut, float intdpiy, float intdpix)
        {
            int glyphCount = linfo.Glyphs.Count;
            // The style of a glyph: the bold and italic of its face, the lines of its text
            int RunStyleOf(TGlyphPos g) => g.GetFontStyle(baseBold, baseItalic) | (g.Underline ? 4 : 0) | (g.StrikeOut ? 8 : 0);
            int runStyle = RunStyleOf(linfo.Glyphs[0]);
            string runFontFamily = linfo.Glyphs[0].FontFamily ?? nfont.FontFamily.Name;
            float runFontSize = linfo.Glyphs[0].HasFontSize ? linfo.Glyphs[0].FontSize : baseFontSizePt;
            int runColor = linfo.Glyphs[0].Color;
            bool runHasColor = linfo.Glyphs[0].HasColor;
            string origFontName = nfont.FontFamily.Name;

            // Get base ascent
            IntPtr hBaseFont = CreateFontForDC(hdc, origFontName, baseFontSizePt, nfont.Style, intdpiy, Scale);
            IntPtr hOldFont = SelectObject(hdc, hBaseFont);
            GetTextMetricsW(hdc, out TEXTMETRIC baseTM);
            int baseAscent = baseTM.tmAscent;
            SelectObject(hdc, hOldFont);
            DeleteObject(hBaseFont);

            // Font caching
            IntPtr currentFont = IntPtr.Zero;
            string curFontFamily = "";
            float curFontSize = -1;
            int curStyle = -1;
            int curTmAscent = 0;

            int runFirstGlyph = 0;
            var runGlyphs = new List<ushort>();
            var runDx = new List<int>();

            // Selects the font and color of the current run (without underline and strikeout when
            // asked) and returns the top of its glyphs in pixels, on the baseline of the line
            int SelectRunFont(bool withoutLines)
            {
                int style = withoutLines ? runStyle & ~(4 | 8) : runStyle;
                currentFont = EnsureFont(hdc, ref curFontFamily, ref curFontSize, ref curStyle, ref curTmAscent,
                    runFontFamily, runFontSize, style, false, false,
                    !withoutLines && baseUnderline, !withoutLines && baseStrikeOut,
                    intdpiy, Scale, currentFont);
                if (runHasColor)
                    SetTextColor(hdc, ToColorRef(runColor));
                else
                    SetTextColor(hdc, origColorRef);
                int baselineOffset = curTmAscent - baseAscent;
                return (int)Math.Round(nposy * intdpiy / 1440 * Scale) - baselineOffset;
            }

            void FlushRun()
            {
                if (runGlyphs.Count == 0)
                    return;
                int pixY = SelectRunFont(false);
                ExtTextOutW(hdc, allPixPos[runFirstGlyph], pixY, ETO_GLYPH_INDEX, IntPtr.Zero,
                    runGlyphs.ToArray(), (uint)runGlyphs.Count, runDx.ToArray());
                runGlyphs.Clear(); runDx.Clear();
            }

            for (int k = 0; k < glyphCount; k++)
            {
                var g = linfo.Glyphs[k];
                int glyphStyle = RunStyleOf(g);
                string gFontFamily = g.FontFamily ?? origFontName;
                float gFontSize = g.HasFontSize ? g.FontSize : baseFontSizePt;
                int gColor = g.Color;
                bool gHasColor = g.HasColor;

                if (glyphStyle != runStyle || gFontFamily != runFontFamily ||
                     Math.Abs(gFontSize - runFontSize) > 0.01f || gColor != runColor ||
                     gHasColor != runHasColor)
                {
                    FlushRun();
                    runStyle = glyphStyle; runFontFamily = gFontFamily;
                    runFontSize = gFontSize; runColor = gColor;
                    runHasColor = gHasColor;
                }

                // A GLYPH OFF ITS PEN POSITION, ALONE AT ITS OFFSET (12-10-2026, as rpgdidriver.pas
                // DrawGlyphRuns). ExtTextOutW places glyphs by their advances only: the marks a shaper
                // moves (the dots of Noto Sans Arabic, vowels, combining accents) came out displaced
                // to the left and up. YOffset goes upwards. Without underline and strikeout: the run
                // of its base glyph draws them, here GDI would draw them again over its own width.
                if (g.XOffset != 0 || g.YOffset != 0)
                {
                    FlushRun();
                    int pixYMark = SelectRunFont(true);
                    ushort[] uno = new ushort[] { (ushort)g.GlyphIndex };
                    ExtTextOutW(hdc,
                        allPixPos[k] + (int)Math.Round(g.XOffset * intdpix / 1440 * Scale),
                        pixYMark - (int)Math.Round(g.YOffset * intdpiy / 1440 * Scale),
                        ETO_GLYPH_INDEX, IntPtr.Zero, uno, 1, null);
                    runFirstGlyph = k + 1;
                    continue;
                }

                if (runGlyphs.Count == 0)
                    runFirstGlyph = k;
                runGlyphs.Add((ushort)g.GlyphIndex);
                runDx.Add(allDx[k]);
            }

            // Flush last run
            FlushRun();

            if (currentFont != IntPtr.Zero)
            {
                SelectObject(hdc, hOldFont);
                DeleteObject(currentFont);
            }
        }

        /// <summary>
        /// Creates/selects font only when properties change. Returns current HFONT.
        /// </summary>
        private IntPtr EnsureFont(IntPtr hdc, ref string curFamily, ref float curSize, ref int curStyle, ref int curTmAscent,
            string wantFamily, float wantSize, int wantStyle,
            bool baseBold, bool baseItalic, bool baseUnderline, bool baseStrikeOut,
            float intdpiy, float scale, IntPtr currentFont)
        {
            // Compute effective style
            FontStyle fs = FontStyle.Regular;
            if (baseBold || (wantStyle & 1) > 0) fs |= FontStyle.Bold;
            if (baseItalic || (wantStyle & 2) > 0) fs |= FontStyle.Italic;
            if (baseUnderline || (wantStyle & 4) > 0) fs |= FontStyle.Underline;
            if (baseStrikeOut || (wantStyle & 8) > 0) fs |= FontStyle.Strikeout;
            int effStyle = (int)fs;

            if (wantFamily == curFamily && Math.Abs(wantSize - curSize) < 0.01f && effStyle == curStyle)
                return currentFont; // No change needed

            // Need new font
            IntPtr newFont = CreateFontForDC(hdc, wantFamily, wantSize, fs, intdpiy, scale);
            if (currentFont != IntPtr.Zero)
                DeleteObject(currentFont);
            SelectObject(hdc, newFont);
            GetTextMetricsW(hdc, out TEXTMETRIC tm);
            curTmAscent = tm.tmAscent;
            curFamily = wantFamily;
            curSize = wantSize;
            curStyle = effStyle;
            return newFont;
        }

        /// <summary>
        /// Draws the text full justified
        /// </summary>
        /// <param name="gr"></param>
        /// <param name="arect"></param>
        /// <param name="atext"></param>
        /// <param name="nfont"></param>
        /// <param name="sbrush"></param>
        protected void TextRectJustify(Graphics gr, Rectangle arect, TextObjectStruct atext, Font nfont, SolidBrush sbrush)
        {
            int i, index;
            int posx, posy, currpos, alinedif;
            bool singleline;
            string astring;
            int alinesize;
            Strings lwords;
            Integers lwidths;
            StringBuilder aword;
            int nposx, nposy;
            string Text = atext.Text;
            int Alignment = atext.Alignment;
            bool wordbreak = atext.WordWrap;
            bool RightToLeft = atext.RightToLeft;
            StringFormat sformat = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.NoClip);
            StringFormat rformat = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.NoClip);
            rformat.Alignment = StringAlignment.Far;
            atext.Type1Font = PDFFontType.Linked;
            sformat.HotkeyPrefix = HotkeyPrefix.None;
            rformat.HotkeyPrefix = HotkeyPrefix.None;

            singleline = ((Alignment & MetaFile.AlignmentFlags_SingleLine) > 0);
            if (!atext.WordWrap)
            {
                singleline = true;
            }
            if (singleline)
            {
                wordbreak = false;
                Text.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", "");
            }
            float intdpix = gr.DpiX;
            float intdpiy = gr.DpiY;
            // Calculates text extent and apply alignment
            if (npdfdriver == null)
            {
                npdfdriver = new PrintOutPDF();
            }
            npdfdriver.PDFConformance = CurrentMetafile.PDFConformance;
            // Stay coherent with the rest of the pipeline: if UseExactPDFText is on, all measuring
            // (TextExtentLineInfo + WordExtent calls below) goes through the same shaper.
            npdfdriver.ForceComplexShaping = UseExactPDFText;
            Point full_extent = new Point(arect.Width, arect.Height);
            var linfos = npdfdriver.TextExtentLineInfo(atext, ref full_extent);
            Rectangle recsize = new Rectangle(0, 0, full_extent.X, full_extent.Y);
            // When the measurement comes from the complex shaper (UsePDFFonts / FreeType / RTL /
            // HTML) LineInfo.TopPos is baseline-relative (line top + ascent), the same convention
            // the PDF TextOut and the glyph ExtTextOutW paths consume. GDI+ DrawString below
            // positions text by the TOP of the rectangle, so the baseline-relative TopPos must be
            // converted to a top offset by subtracting the first line's TopPos, exactly as
            // TextRectHtml does. The legacy (non-shaped) path leaves Glyphs null and already
            // returns a top-relative TopPos, so no adjustment is applied there.
            int baselineToTop = (linfos.Count > 0 && linfos[0].Glyphs != null) ? linfos[0].TopPos : 0;
            // Align bottom or center
            posy = arect.Top;
            if ((Alignment & MetaFile.AlignmentFlags_AlignBottom) > 0)
                posy = arect.Bottom - recsize.Height;
            if ((Alignment & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                posy = arect.Top + (((arect.Bottom - arect.Top) - recsize.Bottom) / 2);
            // Exact mode draws every word glyph by glyph with the same space-distribution
            // arithmetic the PDF canvas uses, so justified output matches the PDF.
            // Rotated text keeps the legacy GDI+ path (the raw DC used by the glyph
            // renderer does not inherit the GDI+ rotation transform).
            if (UseExactPDFText && atext.FontRotation == 0)
            {
                TextRectJustifyGlyphs(gr, arect, atext, nfont, linfos, posy, baselineToTop);
                return;
            }
            bool dojustify;
            for (i = 0; i < linfos.Count; i++)
            {
                LineInfo linfo = linfos[i];
                astring = Text.Substring(linfo.Position, linfo.Size);
                // Right-to-left lines are not justified, same as PDFCanvas.TextRect
                dojustify = (((Alignment & MetaFile.AlignmentFlags_AlignHJustify) > 0) &&
                     (!linfo.LastLine) && !RightToLeft);
                lwords = new Strings();
                posx = arect.Left;
                if (dojustify)
                {
                    // Calculate the sizes of the words, then
                    // share space between words
                    aword = new StringBuilder();
                    index = 0;
                    while (index < astring.Length)
                    {
                        if (astring[index] != ' ')
                            aword.Append(astring[index]);
                        else
                        {
                            if (aword.Length > 0)
                                lwords.Add(aword.ToString());
                            aword = new StringBuilder();
                        }
                        index++;
                    }
                    if (aword.Length > 0)
                        lwords.Add(aword.ToString());
                    // Calculate all words size
                    alinesize = 0;
                    lwidths = new Integers();
                    foreach (string nword in lwords)
                    {
                        Point extent = new Point(arect.Width, arect.Height);
                        extent = npdfdriver.WordExtent(nword, extent);
                        if (RightToLeft)
                            lwidths.Add(-extent.X);
                        else
                            lwidths.Add(extent.X);
                        alinesize = alinesize + extent.X;
                    }
                    alinedif = arect.Width - alinesize;
                    if ((alinedif > 0) || ((alinedif == 0) && (lwords.Count == 1)))
                    {
                        if (lwords.Count > 1)
                            alinedif = alinedif / (lwords.Count - 1);
                        if (RightToLeft)
                        {
                            currpos = arect.Right;
                            alinedif = -alinedif;
                        }
                        else
                            currpos = posx;
                        index = 0;
                        for (int lindex = 0; lindex < lwords.Count; lindex++)
                        {
                            string nword = lwords[lindex];
                            nposy = posy + linfo.TopPos - baselineToTop;
                            nposy = (int)Math.Round((double)(nposy * intdpiy) / 1440 * Scale);
                            // Last word aligned to the right
                            if ((lwords.Count > 1) && (lindex == lwords.Count - 1))
                            {
                                nposx = arect.Left;
                                nposx = (int)Math.Round(((double)(nposx) * intdpix) / 1440 * Scale);
                                DrawString(gr, nword, nfont, sbrush, new Rectangle(nposx, nposy,
                                    (int)Math.Round(((float)(arect.Width) * intdpix) / 1440 * Scale),
                                    (int)Math.Round(((float)linfo.Height * intdpix) / 1440 * Scale)), rformat);
                            }
                            else
                            {
                                nposx = currpos;
                                nposx = (int)Math.Round(((double)nposx * intdpix) / 1440 * Scale);
                                DrawString(gr, nword, nfont, sbrush, nposx, nposy, sformat);
                            }
                            currpos = currpos + lwidths[index] + alinedif;
                            index++;
                        }
                    }
                    else
                        dojustify = false;
                }
                // Not justified alignment
                if (!dojustify)
                {
                    sformat = IntAlignToStringFormat(atext.Alignment, atext.CutText, atext.WordWrap, atext.RightToLeft);
                    sformat.FormatFlags = sformat.FormatFlags | StringFormatFlags.NoWrap;
                    //StringFormat.GenericTypographic
                    posx = arect.Left;
                    nposx = posx;
                    nposy = posy + linfo.TopPos - baselineToTop;

                    nposy = (int)Math.Round((double)(nposy * intdpiy) / 1440 * Scale);
                    //gr.DrawRectangle(new Pen(Brushes.Black, 0), new Rectangle((int)Math.Round((double)(nposx * intdpix) / 1440 * Scale),
                    //    nposy, (int)Math.Round(((float)arect.Width * intdpix) / 1440 * Scale),
                    //    (int)Math.Round(((float)linfo.Height * intdpix) / 1440 * Scale)));


                    int newWidth = arect.Width;
                    /*if ((Alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
                    {
                        nposx = nposx - 60;
                    } else
                    if ((Alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                    {
                        nposx = nposx - 30;
                        newWidth = newWidth + 30;
                    } else
                    {
                        newWidth = newWidth + 60;
                    }^*/
                    nposx = (int)Math.Round((double)(nposx * intdpix) / 1440 * Scale);
                    newWidth = (int)Math.Round(((float)newWidth * intdpix) / 1440 * Scale);
                    int newHeight = (int)Math.Round(((float)linfo.Height * intdpix) / 1440 * Scale);
                    StringFormat newFormat = (StringFormat)sformat.Clone();
                    newFormat.FormatFlags = sformat.FormatFlags | StringFormatFlags.NoClip;
                    if ((sformat.Alignment == StringAlignment.Far || sformat.LineAlignment == StringAlignment.Far) && (!atext.CutText))
                    {
                        SizeF textSize = gr.MeasureString(astring, nfont, new SizeF(float.MaxValue, float.MaxValue), newFormat);
                        if (textSize.Width > newWidth && sformat.Alignment == StringAlignment.Far)
                        {
                            int overWidth = Convert.ToInt32(Math.Ceiling(textSize.Width));
                            int dif = overWidth - newWidth;
                            newWidth = overWidth;
                            nposx = nposx - dif;
                        }
                        if (textSize.Height > newHeight && sformat.LineAlignment == StringAlignment.Far)
                        {
                            int overHeight = Convert.ToInt32(Math.Ceiling(textSize.Height));
                            int dif = overHeight - newWidth;
                            newHeight = overHeight;
                            nposy = nposy - dif;
                        }
                    }
                    DrawString(gr, astring, nfont, sbrush, new Rectangle(nposx, nposy,
                        newWidth, newHeight), sformat);
                }
            }
        }

        /// <summary>
        /// Glyph-exact justified drawing: word origins computed with the same arithmetic the
        /// PDF canvas uses (double space distribution, no last-word re-anchoring) and every
        /// word drawn glyph by glyph, so justified paragraphs print identical to the PDF.
        /// Lines that cannot be justified (last line of paragraph, or no space to share)
        /// are drawn as a single shaped line at their aligned position.
        /// </summary>
        private void TextRectJustifyGlyphs(Graphics gr, Rectangle arect, TextObjectStruct atext, Font nfont,
            List<LineInfo> linfos, int posy, int baselineToTop)
        {
            float intdpix = gr.DpiX;
            float intdpiy = gr.DpiY;
            bool RightToLeft = atext.RightToLeft;
            // The shaped LineInfos were measured over the NFC-normalized text (RTL is
            // always normalized like the PDF does), so line substrings must use it too.
            string Text = RightToLeft ? StringUtil.NormalizeToNFC(atext.Text) : atext.Text;
            int Alignment = atext.Alignment;

            bool baseBold = (atext.FontStyle & 1) > 0;
            bool baseItalic = (atext.FontStyle & 2) > 0;
            bool baseUnderline = (atext.FontStyle & 4) > 0;
            bool baseStrikeOut = (atext.FontStyle & 8) > 0;
            uint origColorRef = ToColorRef(atext.FontColor);
            float baseFontSizePt = Scale > 0 ? nfont.Size / Scale : nfont.Size;

            IntPtr hdc = gr.GetHdc();
            int savedDC = 0;
            try
            {
                SetBkMode(hdc, TRANSPARENT);
                if (atext.CutText)
                {
                    savedDC = SaveDC(hdc);
                    int clipLeft = (int)Math.Round(arect.Left * intdpix / 1440 * Scale);
                    int clipTop = (int)Math.Round(arect.Top * intdpiy / 1440 * Scale);
                    int clipRight = (int)Math.Round(arect.Right * intdpix / 1440 * Scale);
                    int clipBottom = (int)Math.Round(arect.Bottom * intdpiy / 1440 * Scale);
                    IntersectClipRect(hdc, clipLeft, clipTop, clipRight, clipBottom);
                }

                for (int i = 0; i < linfos.Count; i++)
                {
                    LineInfo linfo = linfos[i];
                    if (linfo.Glyphs == null || linfo.Glyphs.Count == 0)
                        continue;
                    string astring = Text.Substring(linfo.Position, linfo.Size);
                    int nposy = posy + linfo.TopPos - baselineToTop;
                    // Line start with horizontal alignment, same expressions as PDFCanvas.TextRect
                    int posx = arect.Left;
                    if ((Alignment & MetaFile.AlignmentFlags_AlignRight) > 0)
                        posx = arect.Left + arect.Width - linfo.Width;
                    if ((Alignment & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                        posx = arect.Left + (int)((arect.Width - linfo.Width) / 2);
                    // Right-to-left lines are not justified, same as PDFCanvas.TextRect: the
                    // line is drawn whole at its aligned position, so print matches the PDF.
                    bool dojustify = ((Alignment & MetaFile.AlignmentFlags_AlignHJustify) > 0) && !linfo.LastLine && !RightToLeft;
                    if (dojustify)
                    {
                        // Word splitting, same criteria the PDF canvas uses (ASCII space)
                        Strings lwords = new Strings();
                        StringBuilder aword = new StringBuilder();
                        int index = 0;
                        while (index < astring.Length)
                        {
                            if (astring[index] != ' ')
                                aword.Append(astring[index]);
                            else
                            {
                                if (aword.Length > 0)
                                    lwords.Add(aword.ToString());
                                aword = new StringBuilder();
                            }
                            index++;
                        }
                        if (aword.Length > 0)
                            lwords.Add(aword.ToString());

                        // Measure every word with the shaper, keeping its glyphs
                        int alinesize = 0;
                        Integers lwidths = new Integers();
                        List<LineInfo> lwordinfos = new List<LineInfo>();
                        foreach (string nword in lwords)
                        {
                            Point extent = new Point(arect.Width, arect.Height);
                            var winfos = npdfdriver.WordExtentLineInfo(nword, ref extent, RightToLeft);
                            if (winfos.Count > 0)
                                lwordinfos.Add(winfos[0]);
                            else
                                lwordinfos.Add(linfo);
                            // RTL words accumulate negative, exactly like PDFCanvas.TextRect
                            int nwidth = RightToLeft ? -extent.X : extent.X;
                            lwidths.Add(nwidth);
                            alinesize = alinesize + nwidth;
                        }
                        // Same arithmetic as PDFCanvas.TextRect: double space distribution
                        double alinedif = arect.Width - alinesize;
                        if (alinedif > 0)
                        {
                            if (lwords.Count > 1)
                                alinedif = alinedif / (lwords.Count - 1);
                            double currpos = posx;
                            if (RightToLeft)
                            {
                                currpos = arect.Width;
                                alinedif = -alinedif;
                            }
                            for (int lindex = 0; lindex < lwords.Count; lindex++)
                            {
                                LineInfo winfo = lwordinfos[lindex];
                                if (winfo.Glyphs != null && winfo.Glyphs.Count > 0)
                                {
                                    Rectangle wordrect = new Rectangle(Convert.ToInt32(currpos), 0, 0, 0);
                                    int[] wDx;
                                    int[] wPixPos = ComputeGlyphPixPositions(winfo, 0, wordrect, intdpix, out wDx);
                                    DrawGlyphRuns(hdc, winfo, wPixPos, wDx, nposy, nfont, baseFontSizePt, origColorRef,
                                        baseBold, baseItalic, baseUnderline, baseStrikeOut, intdpiy, intdpix);
                                }
                                currpos = currpos + lwidths[lindex] + alinedif;
                            }
                        }
                        else
                            dojustify = false;
                    }
                    if (!dojustify)
                    {
                        // Whole line at its aligned position (last paragraph line or
                        // lines where the space cannot be distributed)
                        int[] allDx;
                        int[] allPixPos = ComputeGlyphPixPositions(linfo, Alignment, arect, intdpix, out allDx);
                        DrawGlyphRuns(hdc, linfo, allPixPos, allDx, nposy, nfont, baseFontSizePt, origColorRef,
                            baseBold, baseItalic, baseUnderline, baseStrikeOut, intdpiy, intdpix);
                    }
                }
            }
            finally
            {
                if (atext.CutText && savedDC != 0)
                    RestoreDC(hdc, savedDC);
                gr.ReleaseHdc(hdc);
            }
        }
    }
    /// <summary>
    /// This enumeration indicates diferent optimization implementations while drawing pages
    /// (preview, web presentation or print). Microsoft .Net have an optimized graphic object, 
    /// called Windows Metafile, so when the same graphic operations must be done multiple times,
    /// they can be stored in it and "played" multiple times. This is the case for example, 
    /// when previewing a Report, you can go forward and backwards drawing again and again the
    /// same pages. If the engine have the capability of drawing multiple pages in the screen,
    /// like Report Manager Windows Forms preview does, the use of playing optimized windows
    /// metafiles can enhace performance, specially if the pages are dense (lot of text items).
    /// The drawbacks of playing metafiles is that they must be stored into memory, so when you
    /// optimize performance you hit memory consumption.
    /// <see cref="PrintOutNet"/>
    /// </summary>   
    public enum WMFOptimization : int
    {
        /// <summary>No Windows Metafile caching will be done</summary>
        None,
        /// <summary>Windows Metafile caching will be done, EmfType.EmfOnly Windows Metafile will be used</summary>
        Gdi,
        /// <summary>Windows Metafile caching will be done, EmfType.EmfPlusDual Windows Metafile will be used</summary>
        Gdiplus,
        /// <summary>Windows Metafile caching will be done, EmfType.EmfPlusOnly Windows Metafile will be used</summary>
        Gdiplusonly
    };
}
