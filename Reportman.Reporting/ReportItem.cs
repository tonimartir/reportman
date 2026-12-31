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

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Reportman.Drawing;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;

namespace Reportman.Reporting
{
    /// <summary>
    /// Enumeration indicating if the image should be shared, so only one instance of the image is stored
    /// while generating the report (ReportMetafile), if the image is repeated in the report, it's recommended
    /// to share it, so the image is stored only once, and not for each page (a internal reference is done).
    /// <see cref="ImageItem"/>
    /// </summary>
    /// <remarks>
    /// When exporting the Report to Adobe PDF format, it's recommended to share images that are repeated
    /// in each page, so the resulting file is smaller
    /// </remarks>
	public enum SharedImageType
    {
        /// <summary>The image will not be shared, recommended for variable images</summary>
        None,
        /// <summary>The image will be shared, for better performance, the reporting engine will assume that
        /// the image does not change in later drawings, recommended for page header logos for example</summary>
        Fixed,
        /// <summary>The image will be shared, but the engine must check it, so if the image changes while
        /// the report is processing, the new image will be stored and also shared until another change.
        /// This is recommended when the image will be printed in more than one page, then it changes and again 
        /// repeats in more pages. For example in a categorized price list, printing an image for each category (wines,
        /// cheese). Checking this option will optimize the size of the resulting MetaFile (or Adobe PDF file)
        /// but will hurt performance, specially for large images, because the engine must check for changes in the image
        /// each time is drawn</summary>
        Variable
    };
    /// <summary>
    /// Enumeration indicating the alignment of a Report Item related to his parent. This is useful when the 
    /// parent Section have properties like AutoExpand or AutoContract set, you can place a Rectangle 
    /// and set Align to AllClient, the rectangle will be adapted at run time to fill the section. You can also
    /// align to bottom or expand lines from top to bottom.
    /// <see cref="PrintPosItem"/><see cref="Section"/>
    /// </summary>
    public enum PrintItemAlign
    {
        /// <summary>No alignment, default will be used</summary>
        None,
        /// <summary>Align to bottom of the parent</summary>
        Bottom,
        /// <summary>Align to the right of the parent</summary>
        Right,
        /// <summary>Align to the right and bottom of the parent</summary>
        BottomRight,
        /// <summary>Expand from left to right of the parent</summary>
        LeftRight,
        /// <summary>Expand from top to bottom of the parent</summary>
        TopBottom,
        /// <summary>Expand to all area of the parent</summary>
        AllClient
    };
    /// <summary>
    /// Bidirectional (right to left) mode of the text of a <see cref="PrintItemText"/> in one report
    /// language, stored in <see cref="PrintItemText.BidiModes"/> as "BidiNo", "BidiPartial" or "BidiFull"
    /// (the Delphi TRpBidiMode).
    /// </summary>
    public enum BidiModeType
    {
        /// <summary>Left to right text</summary>
        No,
        /// <summary>Right to left text, the horizontal alignment keeps its meaning</summary>
        Partial,
        /// <summary>Right to left text with the horizontal alignment mirrored: left prints at the right
        /// and right prints at the left</summary>
        Full
    };
    /// <summary>
    /// Base classs for Report items providing common base functionality, and a relation to the owner (Report).
    /// <see cref="Report"/>
    /// <see cref="Section"/>
    /// </summary>
    //[TypeConverter(typeof(ReportItemTypeConverter))]
    public class ReportItem : IDisposable
    {
        private string FName;
        /// <summary>
        /// Name of the print item
        /// </summary>        
        [Browsable(false)]
        public string Name
        {
            get
            {
                return (FName);
            }
            set
            {
                if (FName.Length > 0)
                {
                    if (Report.Components.IndexOfKey(Name) >= 0)
                    {
                        if (Report.Components[Name] == this)
                        {
                            Report.RemoveComponent(this);
                        }
                    }
                }
                FName = value;
                if (FName.Length > 0 && Report != null)
                {
                    if (Report.Components.IndexOfKey(FName) >= 0)
                    {
                        FName = Report.FindNewName(this);
                    }
                    Report.AddComponent(this);
                }
            }
        }
        private BaseReport FReport;
        /// <summary>
        /// Constructor
        /// </summary>
		public ReportItem()
        {
            FName = "";
        }
        /// <summary>
        /// Report that owns the item
        /// </summary>
        [Browsable(false)]
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public BaseReport Report
        {
            get { return FReport; }
            set { SetReport(value); }
        }
        /// <summary>
        /// Sets the parent report that owns this item.
        /// </summary>
        /// <param name="rp">The owner report.</param>
        public virtual void SetReport(BaseReport rp)
        {
            FReport = rp;
        }
        /// <summary>
        /// Internal function to determine the object type name
        /// </summary>
        /// <returns>Object type name</returns>
        protected virtual string GetClassName()
        {
            return "";
        }
        /// <summary>
        /// Provide the class name, that is the object type name
        /// </summary>
        [Browsable(false)]
        public string ClassName
        {
            get
            {
                return GetClassName();
            }
        }
        /// <summary>
        /// Disposes any memory used
        /// </summary>
        public virtual void Dispose()
        {

        }
    }
    /// <summary>
    /// Basic class providing more basic functionality this item provides printing capability and some events
    /// </summary>
	public class PrintItem : ReportItem
    {
        /// <summary>Width in twips of the printable item</summary>
        [Category("Position")]
        public int Width { get; set; }
        /// <summary>Height in twips of the printable item</summary>
        [Category("Position")]
        public int Height { get; set; }
        /// <summary>Width in twips of the printable item, variable at runtime</summary>
        public int PrintWidth;
        /// <summary>Height in twips of the printable item, variable at runtime</summary>
        public int PrintHeight;
        /// <summary>Expression evaluated before printing the item</summary>
        public string DoBeforePrint { get; set; }
        /// <summary>Expression evaluated after printing the item</summary>
        public string DoAfterPrint { get; set; }
        /// <summary>When this property is not empty, it will be evaluated by the reporting engine,
        /// if the result is false, the item will not print</summary>
        public string PrintCondition { get; set; }
        /// <summary>Visible will determine if the item must be shown at design time</summary>
		public bool Visible;
        /// <summary>Last calculated extent at runtime, while processing the report</summary>
        public Point LastExtent;
        /// <summary>
        /// Selecction index
        /// </summary>
        public int SelectionIndex;
        /// <summary>
        /// Bounding box used to render selection handles for this item in the designer layout.
        /// </summary>
        public Rectangle SelectionRectangle;
        /// <summary>
        /// Constructor
        /// </summary>
		public PrintItem()
            : base()
        {
            Visible = true;
            Height = 0;
            Width = 0;
            PrintCondition = "";
            DoAfterPrint = "";
            DoBeforePrint = "";
        }
        /// <summary>
        /// Print
        /// </summary>
        /// <returns>Returns true if the print condition is empty or evaluated to true</returns>
		public bool EvaluatePrintCondition()
        {
            if (PrintCondition.Length == 0)
                return true;
            Evaluator fevaluator;
            bool nresult = false;
            fevaluator = Report.Evaluator;
            Variant aresult;
            try
            {
                fevaluator.Expression = PrintCondition;
                fevaluator.Evaluate();
                aresult = fevaluator.Result;
                nresult = aresult;
            }
            catch (Exception E)
            {
                throw new ReportException(E.Message + (char)10 + Name + " Prop:PrintCondition " + (char)10 + PrintCondition, this, "PrintCondition");
            }
            return nresult;
        }
        /// <summary>
        /// This event is generated while report is processing to allow the report items to update contents
        /// </summary>
        /// <param name="newstate">New state for the subreport</param>
        /// <param name="newgroup">New group if apply</param>
		public virtual void SubReportChanged(SubReportEvent newstate, string newgroup)
        {
        }
        /// <summary>
        /// This procedure will return the current size of the printed item
        /// </summary>
        /// <param name="adriver">Report processing driver</param>
        /// <param name="MaxExtent">Maximum extension</param>
        /// <param name="ForcePartial">When true, forces calculating partial page-break boundaries.</param>
        /// <returns></returns>
		public virtual Point GetExtension(PrintOut adriver, Point MaxExtent, bool ForcePartial)
        {
            Point aresult = new Point();
            aresult.X = Width;
            aresult.Y = Height;
            LastExtent = aresult;
            return aresult;
        }
        /// <summary>
        /// This procedure will print the item into the MetaFile, internal implementation
        /// </summary>
        /// <param name="adriver">Report processing driver</param>
        /// <param name="aposx">Horizontal position in twips</param>
        /// <param name="aposy">Vertical position in twips</param>
        /// <param name="newwidth">Width of the bounding box in twips</param>
        /// <param name="newheight">Height of the bounding box in twips</param>
        /// <param name="metafile">Destination MetaFile</param>
        /// <param name="MaxExtent">Maximum extension</param>
        /// <param name="PartialPrint">Returns true if some text will expand multiple pages</param>
		protected virtual void DoPrint(PrintOut adriver, int aposx, int aposy,
            int newwidth, int newheight, MetaFile metafile, Point MaxExtent,
            ref bool PartialPrint)
        {
            if (newwidth >= 0)
                PrintWidth = newwidth;
            else
                PrintWidth = Width;
            if (newheight >= 0)
                PrintHeight = newheight;
            else
                PrintHeight = Height;
            PartialPrint = false;
        }
        /// <summary>
        /// This procedure will print the item into the MetaFile
        /// </summary>
        /// <param name="adriver">Report processing driver</param>
        /// <param name="aposx">Horizontal position in twips</param>
        /// <param name="aposy">Vertical position in twips</param>
        /// <param name="newwidth">Width of the bounding box in twips</param>
        /// <param name="newheight">Height of the bounding box in twips</param>
        /// <param name="metafile">Destination MetaFile</param>
        /// <param name="MaxExtent">Maximum extension</param>
        /// <param name="PartialPrint">Returns true if some text will expand multiple pages</param>
        public void Print(PrintOut adriver, int aposx, int aposy,
            int newwidth, int newheight, MetaFile metafile, Point MaxExtent,
            ref bool PartialPrint)
        {
            if (!EvaluatePrintCondition())
                return;
            ExecuteBeforePrint();

            DoPrint(adriver, aposx, aposy, newwidth, newheight, metafile, MaxExtent, ref PartialPrint);

            ExecuteAfterPrint();
        }
        /// <summary>
        /// Internal implementation for actions to do before printing the item, in this base class
        /// the DoBeforePrint expression will be evaluated
        /// </summary>
		protected void ExecuteBeforePrint()
        {
            // Do Before print and doafter print
            Evaluator fevaluator;
            if (DoBeforePrint.Length > 0)
            {
                try
                {
                    fevaluator = Report.Evaluator;
                    fevaluator.Expression = DoBeforePrint;
                    fevaluator.Evaluate();
                }
                catch (Exception E)
                {
                    throw new ReportException(E.Message + (char)10 + Name + " Prop:BeforePrint",
                        this, "BeforePrint");
                }
            }

        }
        /// <summary>
        /// Internal implementation for actions to do after printing the item, in this base class
        /// the DoAfterPrint expression will be evaluated
        /// </summary>
        protected void ExecuteAfterPrint()
        {
            Evaluator fevaluator;
            if (DoAfterPrint.Length > 0)
            {
                try
                {
                    fevaluator = Report.Evaluator;
                    fevaluator.Expression = DoAfterPrint;
                    fevaluator.Evaluate();
                }
                catch (Exception E)
                {
                    throw new ReportException(E.Message + (char)10 + Name  + " Prop:AfterPrint" ,
                        this, "AfterPrint");
                }
            }
        }
    }
    /// <summary>
    /// Collections of ReportItems
    /// </summary>
    public class ReportItems : System.Collections.Generic.SortedList<string, ReportItem>
    {
        /// <summary>
        /// Returns the report component by index
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public ReportItem this[int index]
        {
            get
            {
                CheckRange(index);
                return this[Keys[index]];
            }
            set
            {
                CheckRange(index);
                this[Keys[index]] = value;
            }
        }
        private void CheckRange(int index)
        {
            if ((index < 0) || (index >= Count))
                throw new UnNamedException("Index out of range on ReportItems collection");
        }
        /// <summary>
        /// IEnumerable Interface Implementation:
        ///   Declaration of the GetEnumerator() method 
        ///   required by IEnumerable
        /// </summary>
        /// <returns></returns>
        public new IEnumerator GetEnumerator()
        {
            return new ReportItemEnumerator(this);
        }
        /// <summary>
        /// Inner class implements IEnumerator interface:
        /// </summary>
        public class ReportItemEnumerator : IEnumerator
        {
            private int position = -1;
            private ReportItems t;
            /// <summary>
            /// Constructor for a enumerator of report items
            /// </summary>
            /// <param name="t"></param>
            public ReportItemEnumerator(ReportItems t)
            {
                this.t = t;
            }

            /// <summary>
            /// Go to next element in the lis
            /// </summary>
            /// <returns></returns>
            public bool MoveNext()
            {
                if (position < t.Count - 1)
                {
                    position++;
                    return true;
                }
                else
                {
                    return false;
                }
            }

            /// <summary>
            /// Declare the Reset method required by IEnumerator
            /// </summary>
            public void Reset()
            {
                position = -1;
            }
            /// <summary>
            /// Declare the Current property required by IEnumerator
            /// </summary>
            public object Current
            {
                get
                {
                    return t[position];
                }
            }
        }
    }
    /// <summary>
    /// Base print item providing position and alignment properties
    /// </summary>
    [JsonConverter(typeof(PrintPosItemConverter))]
    public class PrintPosItem : PrintItem
    {
        /// <summary>
        /// Hidden flag
        /// </summary>
        public bool Hidden { get; set; }
        /// <summary>
        /// Horizontal print position in twips, related to the parent
        /// </summary>
        public int PosX { get; set; }
        /// <summary>
        /// Vertical print position in twips, related to the parent
        /// </summary>
        public int PosY { get; set; }
        /// <summary>
        /// Item alignment, when priting the
        /// parent section in multiple pages, the Z order (back/front) of
        /// the item and the alignment will determine if it will be printed
        /// at the last page, that is when aligned to bottom or bottom/right and
        /// in the front
        /// </summary>
        public PrintItemAlign Align { get; set; }
        /// <summary>
        /// Internal flag determining the behaviour 
        /// </summary>
        public bool PartialFlag { get; set; }
        /// <summary>
        /// Constructor
        /// </summary>
        /// <summary>
        /// Parent section
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public Section Section;
        /// <summary>
        /// Annotation expression
        /// </summary>
        public string AnnotationExpression;
        /// <summary>
        /// Constructor
        /// </summary>
        public PrintPosItem()
            : base()
        {

        }
        /// <summary>
        /// This procedure will return the current size of the printed item
        /// </summary>
        /// <param name="adriver">Report processing driver</param>
        /// <param name="MaxExtent">Maximum extension</param>
        /// <param name="ForcePartial">When true, forces calculating partial page-break boundaries.</param>
        /// <returns></returns>
        public override Point GetExtension(PrintOut adriver, Point MaxExtent, bool ForcePartial)
        {
            Point aresult = new Point();
            if (Align != PrintItemAlign.LeftRight)
                aresult.X = Width;
            if (Align != PrintItemAlign.TopBottom)
                aresult.Y = Height;
            LastExtent = aresult;
            return aresult;
        }
        /// <summary>
        /// Evaluates the annotation expression and attaches the resulting annotation text to the metafile object.
        /// </summary>
        /// <param name="meta">The metafile object representation.</param>
        /// <param name="page">The current metafile page being generated.</param>
        public void FillAnnotation(MetaObject meta, MetaPage page)
        {
            if ((AnnotationExpression == null) || (AnnotationExpression.Length == 0))
            {
                return;
            }
            try
            {
                var fevaluator = Report.Evaluator;
                var newValue = fevaluator.EvaluateText(AnnotationExpression);
                if (newValue.VarType == VariantType.String)
                {
                    string annotation = newValue;
                    if (annotation.Length > 0)
                    {
                        var pos = page.AddString(annotation);
                        meta.AnnotationP = pos;
                        meta.AnnotationS = annotation.Length;
                        if (page.MetaFile.Version < MetaFile.MetaFileVersion.MetaVersion4_0)
                            page.MetaFile.Version = MetaFile.MetaFileVersion.MetaVersion4_0;
                    }
                }
            }
            catch (Exception E)
            {
                throw new ReportException(E.Message + (char)10 + Name + " Prop:AnnotationExpression", this, "AnnotationExpression");
            }

        }
    }
    
    /// <summary>
    /// Base class for any report item containing text properties, ExpressionItem and LabelItem are examples
    /// </summary>
	public class PrintItemText : PrintPosItem
    {
        /// <summary>Font family name for Microsoft Windows operating system</summary>
        public string WFontName { get; set; }
        /// <summary>Font family name for Linux operating system</summary>
        public string LFontName { get; set; }
        private short FFontSize;
        private short FFontSizeHundredths;
        /// <summary>Whole points of the font size (72 points=1 inchess). Setting it leaves the size without
        /// decimals, see <see cref="FontSizeDecimal"/></summary>
		public short FontSize
        {
            get { return FFontSize; }
            set { FFontSize = value; FFontSizeHundredths = 0; }
        }
        /// <summary>Hundredths of a point of the font size, from 0 to 99. Saved only when there are any, after
        /// <see cref="FontSize"/></summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public short FontSizeHundredths
        {
            get { return FFontSizeHundredths; }
            set { FFontSizeHundredths = FontSizes.Hundredths(value); }
        }
        /// <summary>Font size in points with its decimals, two at most</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public double FontSizeDecimal
        {
            get { return FontSizes.Join(FFontSize, FFontSizeHundredths); }
            set { FontSizes.Split(value, out FFontSize, out FFontSizeHundredths); }
        }
        /// <summary>Rotation angle in degrees for the text. Rotation in reverse clock wise, internally stored as 
        /// an integer in degrees*10 scale.</summary>
        public short FontRotation { get; set; }
        /// <summary>Combination of a set of possible effects for the font: bold, italic, underline and strikeout, 
        /// all the styles are compatible. Internally stored as an Integer</summary>
        public int FontStyle { get; set; }
        /// <summary>Font color, internally stored as a quad byte 0x0BGR integer</summary>
        public int FontColor { get; set; }
        /// <summary>Background color for the printed text, if Transparent property is set to false</summary>
        public int BackColor { get; set; }
        /// <summary>If false a background color (Back Color) will be used for the text</summary>
        public bool Transparent { get; set; }
        /// <summary>If true, the text will be clipped to the defined box, else the text will expand outside the box, 
        /// if word wrap is true, the widh of the box will be preserved.</summary>
        public bool CutText { get; set; }
        /// <summary>Will break the sentences in more lines if the lines does not fit in current box width</summary>
        public bool WordWrap { get; set; }
        /// <summary>
        /// Gets or sets a value indicating whether the text contains HTML markup to render formatted text.
        /// </summary>
        public bool IsHtml { get; set; }
        /// <summary>Still not implemented, for future use, to break words when they not fit on single line</summary>
        public bool WordBreak { get; set; }
        /// <summary>Still not implemented, for future use, when multiple lines are drawn represents the space 
        /// between lines</summary>
        public int InterLine { get; set; }
        /// <summary>Horizontal alignment for the text inside the box defined by the component. The text can be 
        /// aligned Left (also None), Right and Center. The right toleft property can alter the meaning of 
        /// this property</summary>
        public TextAlignType Alignment { get; set; }
        /// <summary>Vertical alignment for the text inside the box defined by the component. The text can be 
        /// aligned top (also None), bottom and Center..</summary>
        public TextAlignVerticalType VAlignment { get; set; }
        /// <summary>Will force printing of text in a single line even if it contains line feeds. </summary>
        public bool SingleLine { get; set; }
        /// <summary>Font used when exporting to Adobe PDF file format</summary>
		public PDFFontType Type1Font { get; set; }
        /// <summary>If true, then the print value (usually a string) will print in diferent pages if needed, 
        /// usually you set autoexpand and autocontract to true in the parent section and word 
        /// wrap property to true</summary>
        public bool MultiPage { get; set; }
        /// <summary>Font used when printing to Pos devices</summary>
        public PrintStepType PrintStep { get; set; }
        private Strings FBidiModes = new Strings();
        /// <summary>
        /// Right to left text (arabic, hebrew...) in the current report language: true when its
        /// <see cref="BidiMode"/> is Partial or Full. Assigning it sets the mode of the current language
        /// to Partial (true) or No (false), as the Delphi engine does.
        /// </summary>
        public bool RightToLeft
        {
            get { return BidiMode != BidiModeType.No; }
            set { BidiMode = value ? BidiModeType.Partial : BidiModeType.No; }
        }
        /// <summary>
        /// Bidirectional mode of the text in the current report language, kept in <see cref="BidiModes"/>.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public BidiModeType BidiMode
        {
            get
            {
                int langindex = GetBidiLanguageIndex();
                if (FBidiModes.Count > langindex)
                {
                    if (FBidiModes[langindex] == BidiModeToString(BidiModeType.Partial))
                        return BidiModeType.Partial;
                    if (FBidiModes[langindex] == BidiModeToString(BidiModeType.Full))
                        return BidiModeType.Full;
                }
                return BidiModeType.No;
            }
            set
            {
                int langindex = GetBidiLanguageIndex();
                while (FBidiModes.Count <= langindex)
                    FBidiModes.Add(BidiModeToString(BidiModeType.No));
                FBidiModes[langindex] = BidiModeToString(value);
            }
        }
        // Declared after RightToLeft and BidiMode, and ordered last in json, so it is restored after them
        // (they only know the current language, RightToLeft not even BidiFull)
        /// <summary>
        /// Bidirectional mode of the text in every report language, one line per language with "BidiNo",
        /// "BidiPartial" or "BidiFull": line 0 is the default language and line n + 1 the language n.
        /// </summary>
        [Newtonsoft.Json.JsonProperty(Order = 1)]
        public Strings BidiModes
        {
            get { return FBidiModes; }
            set { FBidiModes = value ?? new Strings(); }
        }
        // Index of the current report language in BidiModes, computed as Delphi does: Language + 1,
        // 0 when it is out of range or the item has no report yet
        internal int GetBidiLanguageIndex()
        {
            int langindex = Report == null ? 0 : Report.Language + 1;
            if (langindex < 0 || langindex > 256)
                langindex = 0;
            return langindex;
        }
        internal static string BidiModeToString(BidiModeType mode)
        {
            switch (mode)
            {
                case BidiModeType.Partial:
                    return "BidiPartial";
                case BidiModeType.Full:
                    return "BidiFull";
                default:
                    return "BidiNo";
            }
        }
        /// <summary>
        /// Constructor
        /// </summary>
		public PrintItemText()
            : base()
        {
            Transparent = true;
    IsHtml = false;
            FontSize = 10;
            BackColor = 0xFFFFFF;
            WFontName = "Arial";
            LFontName = "Helvetica";
        }
        /// <summary>
        /// Returns the horizontal alignment converted to an integer value, mirrored (left and right
        /// swapped) when the <see cref="BidiMode"/> of the current language is Full
        /// </summary>
		public int PrintAlignment
        {
            get
            {
                int aresult = 0;
                if (Alignment == TextAlignType.Right)
                    aresult = MetaFile.AlignmentFlags_AlignRight;
                else
                    if (Alignment == TextAlignType.Center)
                    aresult = MetaFile.AlignmentFlags_AlignHCenter;
                else
                        if (Alignment == TextAlignType.Justify)
                    aresult = MetaFile.AlignmentFlags_AlignHJustify;
                // Inverse the alignment for BidiMode Full
                if (BidiMode == BidiModeType.Full)
                {
                    if (Alignment == TextAlignType.Left)
                        aresult = MetaFile.AlignmentFlags_AlignRight;
                    else
                        if (Alignment == TextAlignType.Right)
                        aresult = MetaFile.AlignmentFlags_AlignLeft;
                }
                return aresult;
            }
        }
        /// <summary>
        /// Returns the vertical alignment converted to an integer value
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public int VPrintAlignment
        {
            get
            {
                // Inverse the alignment for BidiMode Full
                int aresult = 0;
                if (VAlignment == TextAlignVerticalType.Center)
                    aresult = MetaFile.AlignmentFlags_AlignVCenter;
                else
                    if (VAlignment == TextAlignVerticalType.Bottom)
                    aresult = MetaFile.AlignmentFlags_AlignBottom;
                return aresult;
            }
        }        
        /// <summary>
        /// Replaces the {{expression}} and {{{expression}}} placeholders of an HTML text with the
        /// result of their expressions. Between two braces the result is a text, printed as it is;
        /// between three it is HTML. The expression can be written as an HTML editor saves it
        /// (&amp;gt; for &gt;). A placeholder that can not be evaluated is left as it was, and the
        /// results are not evaluated again.
        /// Only intended to be called when IsHtml is true.
        /// </summary>
        protected string EvaluateHtmlExpressions(string text)
        {
            if (Report?.Evaluator == null || string.IsNullOrEmpty(text))
                return text;

            var sb = new System.Text.StringBuilder();
            int pos = 0;
            while (pos < text.Length)
            {
                int start = text.IndexOf("{{", pos, StringComparison.Ordinal);
                if (start < 0)
                    break;
                bool isHtmlValue = start + 2 < text.Length && text[start + 2] == '{';
                string close = isHtmlValue ? "}}}" : "}}";
                int first = start + close.Length;
                int end = text.IndexOf(close, first, StringComparison.Ordinal);
                if (isHtmlValue && end >= 0 && text.IndexOf("{{", first, end - first, StringComparison.Ordinal) >= 0)
                    end = -1; // The end of another one
                if (end < 0)
                {
                    if (!isHtmlValue)
                        break;
                    // Without its end it is text, but another placeholder can follow
                    sb.Append(text, pos, first - pos);
                    pos = first;
                    continue;
                }
                // Append text before {{
                sb.Append(text, pos, start - pos);
                // Extract and evaluate expression
                pos = end + close.Length;
                try
                {
                    string expr = HtmlTextParser.DecodeExpression(text.Substring(first, end - first)).Trim();
                    string result = Report.Evaluator.EvaluateText(expr).AsString;
                    sb.Append(isHtmlValue ? result : HtmlTextParser.EncodeText(result));
                }
                catch
                {
                    // On error, keep the original placeholder
                    sb.Append(text, start, pos - start);
                }
            }
            if (pos < text.Length)
                sb.Append(text, pos, text.Length - pos);
            return sb.ToString();
        }
    }
    /*    class ReportItemTypeConverter : ExpandableObjectConverter
        {
            public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes)
            {
                PropertyDescriptorCollection props = base.GetProperties(context, value, attributes);
                List<PropertyDescriptor> list = new List<PropertyDescriptor>(props.Count);
                foreach (PropertyDescriptor prop in props)
                {
                    switch (prop.Name)
                    {
                        case "Width":
                            list.Add(new DisplayNamePropertyDescriptor(
                                prop, Translator.TranslateStr(554), "Twips", Translator.TranslateStr(280)));
                            break;
                        case "Height":
                            list.Add(new DisplayNamePropertyDescriptor(
                                prop, Translator.TranslateStr(555), "Twips", Translator.TranslateStr(280)));
                            break;
                        default:
                            list.Add(prop);
                            break;
                    }
                }
                return new PropertyDescriptorCollection(list.ToArray(), true);
            }
        }
        class DisplayNamePropertyDescriptor : PropertyDescriptor
        {
            private readonly string displayName;
            private readonly PropertyDescriptor parent;
            private readonly string categoryName;
            private readonly string sType;
            public DisplayNamePropertyDescriptor(
                PropertyDescriptor parent, string displayName, string sType, string categoryName) : base(parent)
            {
                this.displayName = displayName;
                this.parent = parent;
                this.categoryName = categoryName;
                this.sType = sType;
            }
            public override string DisplayName
            { get { return displayName; } }
            public override string Category
            {
                get { return categoryName; }
            }
            public override bool ShouldSerializeValue(object component)
            { return parent.ShouldSerializeValue(component); }

            public override void SetValue(object component, object value)
            {
                switch (sType)
                {
                    case "Twips":
                        int twipsValue = Twips.TwipsFromUnits(Variant.VariantFromObject(Convert.ToDecimal(value)));
                        parent.SetValue(component, twipsValue);
                        break;
                    default:
                        parent.SetValue(component, value);
                        break;
                }
                switch (parent.Name)
                {
                    case "Width":
                        break;
                    case "Height":
                        break;
                }

            }
            public override object GetValue(object component)
            {
                switch (sType)
                {
                    case "Twips":
                        int twipsValue = Convert.ToInt32(parent.GetValue(component));
                        decimal unitValue = Convert.ToDecimal(Twips.UnitsFromTwips(Convert.ToInt32(twipsValue)));
                        unitValue = Math.Round(unitValue, 6);
                        return unitValue;
                    default:
                        return parent.GetValue(component);
                }
            }
            public override void ResetValue(object component)
            {
                parent.ResetValue(component);
            }
            public override bool CanResetValue(object component)
            {
                return parent.CanResetValue(component);
            }
            public override bool IsReadOnly
            {
                get { return parent.IsReadOnly; }
            }
            public override void AddValueChanged(object component, EventHandler handler)
            {
                parent.AddValueChanged(component, handler);
            }
            public override void RemoveValueChanged(object component, EventHandler handler)
            {
                parent.RemoveValueChanged(component, handler);
            }
            public override bool SupportsChangeEvents
            {
                get { return parent.SupportsChangeEvents; }
            }
            public override Type PropertyType
            {
                get { return parent.PropertyType; }
            }
            DecimalConverter decimalConverter = new DecimalConverter();
            public override TypeConverter Converter
            {
                get
                {
                    switch (sType)
                    {
                        case "Twips":
                            //Twips.TwipsFromUnits(Variant.VariantFromObject(args.Row["VALUE"])
                            return this.decimalConverter;
                        default:
                            return parent.Converter;
                    }

                }
            }
            public override Type ComponentType
            {
                get
                {
                    switch (sType)
                    {
                        case "Twips":
                            //Twips.TwipsFromUnits(Variant.VariantFromObject(args.Row["VALUE"])
                            return Type.GetType("System.Decimal");
                        default:
                            return parent.ComponentType;
                    }

                }
            }
            public override string Description
            {
                get { return parent.Description; }
            }
            public override PropertyDescriptorCollection GetChildProperties(object instance, Attribute[] filter)
            {
                return parent.GetChildProperties(instance, filter);
            }
            public override string Name
            {
                get { return parent.Name; }
            }

        }
        */
    /// <summary>
    /// Json.NET converter that serializes and deserializes <see cref="PrintPosItem"/> instances,
    /// using the "className" discriminator to instantiate the correct concrete report item type
    /// (shape, label, expression, image, barcode or chart).
    /// </summary>
    public class PrintPosItemConverter : JsonConverter
    {
        /// <summary>
        /// Determines whether this converter can convert the specified object type.
        /// </summary>
        /// <param name="objectType">The Type of the object to check.</param>
        /// <returns>True if the type is assignable to PrintPosItem; otherwise, false.</returns>
        public override bool CanConvert(Type objectType)
        {
            return typeof(PrintPosItem).IsAssignableFrom(objectType);
        }

        /// <summary>
        /// Reads and deserializes a JSON representation of a report item into the correct concrete PrintPosItem subclass instance.
        /// </summary>
        /// <param name="reader">The JSON reader.</param>
        /// <param name="objectType">The target Type of the object.</param>
        /// <param name="existingValue">The existing value being read.</param>
        /// <param name="serializer">The active serializer instance.</param>
        /// <returns>A concrete PrintPosItem instance.</returns>
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            JObject jo = JObject.Load(reader);           
            
            // Lee el discriminador
            string className = null;
            if (jo.TryGetValue("className", StringComparison.OrdinalIgnoreCase, out JToken classNameToken))
            {
                className = classNameToken.ToObject<string>();
            }
            Type targetType;
            switch (className)
            {
                case "TRPSHAPE":
                    targetType = typeof(ShapeItem);
                    break;
                case "TRPLABEL":
                    targetType = typeof(LabelItem);
                    break;
                case "TRPEXPRESSION":
                    targetType = typeof(ExpressionItem);
                    break;
                case "TRPIMAGE":
                    targetType = typeof(ImageItem);
                    break;
                case "TRPBARCODE":
                    targetType = typeof(BarcodeItem);
                    break;
                case "TRPCHART":
                    targetType = typeof(ChartItem);
                    break;
                default:
                    throw new Exception("No se puede instanciar un PrintPosItem: " + (className ?? "<null>"));
            }
            // Crear instancia manualmente
            var obj = Activator.CreateInstance(targetType);

            // Asignar propiedades de forma segura
            var contract = serializer.ContractResolver.ResolveContract(targetType) as JsonObjectContract;
            foreach (var prop in contract.Properties)
            {
                if (!prop.Writable || !prop.Readable)
                {
                    continue;
                }
                if (!jo.TryGetValue(prop.PropertyName, StringComparison.OrdinalIgnoreCase, out JToken token))
                {
                    continue;
                }
                /*if (prop.PropertyType.Name == "Int32")
                {
                    var valueInt64 = token.ToObject(System.Type.GetType("System.Int64"), serializer);
                    int valueInt32 = Convert.ToInt32(valueInt64);
                    prop.ValueProvider.SetValue(obj, valueInt32);
                }
                else
                {*/
                    var value = token.ToObject(prop.PropertyType, serializer);
                    prop.ValueProvider.SetValue(obj, value);
                //}
            }

            return obj;

        }

        /// <summary>
        /// Writes the JSON representation of the concrete PrintPosItem instance.
        /// </summary>
        /// <param name="writer">The JSON writer.</param>
        /// <param name="value">The PrintPosItem instance to serialize.</param>
        /// <param name="serializer">The active serializer instance.</param>
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null)
            {
                writer.WriteNull();
                return;
            }

            var item = (PrintPosItem)value;
            writer.WriteStartObject();

            // Escribir classname
            //writer.WritePropertyName("classname");
            //writer.WriteValue(GetClassName(item.GetType()));

            // Serializar otras propiedades automáticamente
            var contract = serializer.ContractResolver.ResolveContract(item.GetType()) as JsonObjectContract;
            foreach (var prop in contract.Properties)
            {
                if (prop.Ignored || !prop.Readable) continue;
                var propValue = prop.ValueProvider.GetValue(item);
                // The ones that are written only when they say something, as the decimals of a font size
                if (prop.DefaultValueHandling == DefaultValueHandling.Ignore &&
                    (propValue == null || (prop.PropertyType.IsValueType && propValue.Equals(Activator.CreateInstance(prop.PropertyType)))))
                    continue;
                writer.WritePropertyName(prop.PropertyName);
                serializer.Serialize(writer, propValue);
            }

            writer.WriteEndObject();
        }
    }
}
