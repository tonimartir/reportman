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
 *  Copyright (c) 1994 - 2006 Toni Martir (toni@reportman.es)
 *  All Rights Reserved.
*/
#endregion

using Reportman.Drawing;
using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Threading;


namespace Reportman.Reporting
{
    /// <summary>
    /// Delegate definition for report processing 
    /// </summary>
    /// <param name="Report">Report being processed</param>
    /// <param name="docancel">Setting this variable to true, the report processing will be cancelled</param>
	public delegate void ReportProgress(BaseReport Report, ref bool docancel);
    /// <summary>
    /// Report stream format
    /// </summary>
	public enum StreamFormatType
    {
        /// <summary>
        /// Zlib, binary and compressed, only usable in Win32 native reporting engine
        /// </summary>
        Zlib,
        /// <summary>
        /// Text, objext oriented, only usable in Win32 native reporting engine
        /// </summary>
        Text,
        /// <summary>
        /// Binary, only usable in Win32 native reporting engine
        /// </summary>
        Binary,
        /// <summary>
        /// XML Text, usable in Win32 native reporting engine and .Net engine
        /// </summary>
        XML,
        /// <summary>
        /// XML Text, zlib compressed, usable in Win32 native reporting engine and .Net engine
        /// </summary>
        XMLZlib
    };
    /// <summary>
    /// Page size configuration for report scheme
    /// </summary>
	public enum PageSizeType
    {
        /// <summary>
        /// The printer configuration will be used to obtain the page size
        /// </summary>
        Default,
        /// <summary>
        /// A page size will be selected from a list of available page sizes
        /// </summary>
        Custom,
        /// <summary>
        /// The page size will be specified with fixed height and width. The user executing the
        /// report must have administrator privileges over destination printer to use this setting,
        /// at least the first time the report is executed, because a new form will be created in
        /// the printer configuration
        /// </summary>
        User
    };
    /// <summary>
    /// Exception class, used by reporting engine when an error in report processing occur
    /// </summary>
	public class ReportException : System.Exception
    {
        /// <summary>
        /// Property name when applicable
        /// </summary>
		public string PropertyName;
        /// <summary>
        /// Report item causing the problem, when applicable
        /// </summary>
		public ReportItem Item;
        /// <summary>
        /// Constructor to launch a report exception
        /// </summary>
        /// <param name="amessage"></param>
        /// <param name="element"></param>
        /// <param name="propname"></param>
		public ReportException(string amessage, ReportItem element, string propname)
            : base(amessage)
        {
            Item = element;
            PropertyName = propname;
        }
    }
    /// <summary>
    /// Exception class, used by reporting engine when an error in report item by name
    /// </summary>
    public class ReportNamedException : System.Exception
    {
        /// <summary>
        /// Property name when applicable
        /// </summary>
        public string PropertyName;
        /// <summary>
        /// Report item causing the problem, when applicable
        /// </summary>
        public string ItemName;
        /// <summary>
        /// Constructor to launch a report exception
        /// </summary>
        /// <param name="amessage">Message describing the error condition.</param>
        /// <param name="elementName">Name of the report item that caused the problem.</param>
        /// <param name="propname">Name of the property related to the error, when applicable.</param>
        public ReportNamedException(string amessage, string elementName, string propname)
            : base(amessage)
        {
            ItemName = elementName;
            PropertyName = propname;
        }
    }
    /// <summary>
    /// Base class for Report, defines basic functionallity
    /// </summary>
    abstract public class BaseReport : ReportItem, IDisposable
    {
        /// <summary>
        /// Undo cue
        /// </summary>
        public UndoCue UndoCue;

        /// <summary>
        /// Page size details captured for the first page of the report.
        /// </summary>
        public PageSizeDetail InitialPageDetail;

        /// <summary>
        /// Maximum number of pages a report can handle
        /// </summary>
		public const int MAX_PAGENUM = 100000;
        /// <summary>
        /// A Dataset set can be passed to the engine to replace the datasets 
        /// definitions in the report scheme
        /// </summary>
		protected DatasetAlias FDataAlias;
        private const int MILIS_PROGRESS_DEFAULT = 500;
        // 1 cms=574
        // 0.5 cms=287
        private const int CONS_DEFAULT_GRIDWIDTH = 115;
        private const int CONS_DEFAULT_GRIDCOLOR = 0xFF0000;
        private const int CONS_MIN_GRID_WIDTH = 50;
        // 29,7/2.54*1440
        private const int DEFAULT_PAGEHEIGHT = 16837;
        private const int DEFAULT_PAGEWIDTH = 11906;
        // default Margins
        // Left 1 cm, Right 1 cm, Top 1 cm Bottom 1.5 cm
        private const int DEFAULT_LEFTMARGIN = 574;
        private const int DEFAULT_RIGHTMARGIN = 574;
        private const int DEFAULT_BOTTOMMARGIN = 861;
        private const int DEFAULT_TOPMARGIN = 574;
        private int fintpageindex;
        /// <summary>
        /// Tells the engine if the background thread must be abort
        /// </summary>
		protected bool AbortingThread;
        /// <summary>
        /// Current print driver
        /// </summary>
		protected PrintOut FDriver;
        /// <summary>
        /// Driver por charting
        /// </summary>
        public PrintOut ChartingDriver;
        /// <summary>
        /// Used to check a runtime error in report processing
        /// </summary>
		protected bool ErrorProcessing;
        /// <summary>
        /// Error message when a error in report processing occur
        /// </summary>
		protected string LastErrorProcessing;
        private MetaFile FMetaFile;
        // protected PageSizeDetail PageDetail = new PageSizeDetail();
        /// <summary>
        /// List of subreports to execute, if not assigned or empty all subreports 
        /// will be executed
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public List<int> ExecuteSubReportIndexes;
        /// <summary>
        /// Folder of the file the report was loaded from (set by <see cref="LoadFromFile"/>, and by the
        /// designer when it saves the report elsewhere). A relative SQLite database of a connection is
        /// looked for there first, so a report and its database can be copied together. Not saved.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public string ReportFolder { get; set; } = "";
        /// <summary>
        /// Report Metafile storing drawing information for the report, 
        /// that is pages and objects inside pages
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public MetaFile MetaFile
        {
            get { return FMetaFile; }
            set { FMetaFile = value; }
        }
        /// <summary>
        /// Sections still not drawn, but mandatory to draw before continuing report
        /// processing
        /// </summary>
		protected Sections PendingSections;
        /// <summary>
        /// A list of expression evaluator identifiers, added to handle special report
        /// items like  current page, current language...
        /// </summary>
		protected EvalIdentifiers EvalIdens;
        /// <summary>
        /// List of group headers
        /// </summary>
		protected Sections FGroupHeaders;
        /// <summary>
        /// List of page headers, to be repeated on each page (groups and page headers)
        /// </summary>
		protected Sections GHeaders;
        /// <summary>
        /// List of page footers to be printed in the bottom of the page
        /// </summary>
		protected Sections GFooters;
        private TotalPages FTotalPages;
        /// <summary>
        /// Variable storing the last time the report progress was updated
        /// </summary>
		protected DateTime mmlast;
        /// <summary>
        /// Variable storing the first time the report progress was updated
        /// </summary>
		protected DateTime mmfirst;
        /// <summary>
        /// Determine if the report is composed of multiple reports
        /// </summary>
		protected bool FCompose;


        /// <summary>
        /// True when the report is being composed as part of a group of reports,
        /// so its total page counters are not reset between subreports.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public bool Compose
        {
            set { FCompose = value; }
            get { return FCompose; }
        }

        /// <summary>
        /// This variable is true if the report have ended and the current page is the last
        /// page
        /// </summary>
		protected bool LastPage;
        /// <summary>
        /// Current section being processed
        /// </summary>
		protected Section section;
        /// <summary>
        /// Current subreport being processed
        /// </summary>
		protected SubReport subreport;
        /// <summary>
        /// True if the report is printing
        /// </summary>
		protected bool printing;
        /// <summary>
        /// Number of records processed by the main dataset in the current subreport
        /// </summary>
		protected int FRecordCount;
        /// <summary>
        /// Number of records processed by the main dataset in the current subreport
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public int RecordCount
        {
            get { return FRecordCount; }
        }

        /// <summary>
        /// Current subreport index being processed
        /// </summary>
		public int CurrentSubReportIndex;
        /// <summary>
        /// Current section index being processed
        /// </summary>
        protected int CurrentSectionIndex;
        /// <summary>
        /// Latest section index already measured
        /// </summary>
        protected Point oldprintedsectionext;
        /// <summary>
        /// Latest subreport
        /// </summary>
        protected SubReport oldsubreport;
        /// <summary>
        /// True if there are page footers to print
        /// </summary>
		protected bool havepagefooters;
        /// <summary>
        /// True if the section extension have already evaluated
        /// </summary>
		protected bool sectionextevaluated;
        /// <summary>
        /// Latest printed section
        /// </summary>
		protected Section oldprintedsection;
        /// <summary>
        /// Current horizontal position in the current page
        /// </summary>
        protected int pageposx;
        /// <summary>
        /// Current vertical position in the current page
        /// </summary>
        protected int pageposy;
        /// <summary>
        /// Maximum horizontal space in the current page
        /// </summary>
        protected int pagespacex;
        /// <summary>
        /// Page footers to print at the end of the page
        /// </summary>
		protected Sections pagefooters;
        /// <summary>
        /// Temporary section
        /// </summary>
		protected Section asection;
        /// <summary>
        /// Position to print page footers
        /// </summary>
		protected int pagefooterpos;
        /// <summary>
        /// Currrent section size
        /// </summary>
		protected Point sectionext;
        /// <summary>
        /// Secondary execution thread (while asynchronous execution is enabled)
        /// </summary>
		private Thread FThreadExec;
        /// <summary>
        /// True if the report is still executing in the bacground thread
        /// </summary>
		protected bool FExecuting;
        /// <summary>
        /// Set this property to true if you want to enable asynchronous execution,
        /// that is the first page will be calculated and the other pages will be
        /// calculated in a background thread
        /// </summary>
		public bool AsyncExecution;
        /// <summary>
        /// Priority for the background execution thread, usually lower than the main thread
        /// </summary>
		public ThreadPriority AsyncPriority;
        /// <summary>
        /// Event to track the report progress and cancel the progress if needed
        /// </summary>
		public event ReportProgress OnProgress;
        /// <summary>
        /// Event to track report progress
        /// </summary>
		public event MetaFileWorkProgress OnWorkProgress;
        /// <summary>
        /// Event to track report errors
        /// </summary>
        public event MetaFileWorkAsyncError OnWorkAsyncError;
        /// <summary>
        /// True if the engine have printed some item
        /// </summary>
		public bool PrintedSomething;
        /// <summary>
        /// The print driver used by the engine to calculate or print the report
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public PrintOut Driver { get { return FDriver; } }


        /// <summary>
        /// Current page number (zero based index)
        /// </summary>
        public int PageNum;
        /// <summary>
        /// Current page number for current group (zero based index)
        /// </summary>
        public int PageNumGroup;
        /// <summary>
        /// Effective page width for current page
        /// </summary>
		public int InternalPageWidth;
        /// <summary>
        /// Effective page height for current page
        /// </summary>
        public int InternalPageHeight;
        /// <summary>
        /// Current free space in the current page (at the bottom)
        /// </summary>
		public int FreeSpace;
        /// <summary>
        /// Report has been modified (designer)
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]

        public bool Modified;
        /// <summary>
        /// <see cref="ConvertToDotNet"/> converted the report from data drivers only the Delphi engine has
        /// (Zeos, IBX, FireDAC, BDE...): its parameters keep the meaning they have in Delphi
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public bool ConvertedFromDelphi;


        /// <summary>
        /// List of all components related to the report
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]

        public ReportItems Components = new ReportItems();
        private int FLanguage;
        /// <summary>
        /// Current language index
        /// </summary>
		public int Language
        {
            set
            {
                FLanguage = value;
                if (Evaluator != null)
                    Evaluator.Language = FLanguage;
            }
            get
            {
                return FLanguage;
            }
        }
        /// <summary>
        /// Windows font name, that is the default font name while designing the report scheme
        /// </summary>		
		public string WFontName { get; set; }
        /// <summary>
        /// Linux font name, that is the default font name while designing the report scheme
        /// </summary>		
        public string LFontName { get; set; }

        /// <summary>
        /// Define if the grid should be visible while designing the report
        /// </summary>
		public bool GridVisible { get; set; }

        /// <summary>
        /// Define if the grid should be painted as horizontal and vertical lines instead of
        /// points
        /// </summary>
        public bool GridLines { get; set; }

        /// <summary>
        /// Define if the grid is enabled while designing the report, that is, by default
        /// report components will be placed at the nearest grid position
        /// </summary>
        public bool GridEnabled { get; set; }

        /// <summary>
        /// Define the grid color while designing the report
        /// </summary>
		public int GridColor { get; set; }

        /// <summary>
        /// Grid width interval in twips
        /// </summary>
		public int GridWidth { get; set; }

        /// <summary>
        /// Grid height interval in twips
        /// </summary>
        public int GridHeight { get; set; }

        /// <summary>
        /// Page orientation for the report
        /// </summary>
		public OrientationType PageOrientation { get; set; }

        /// <summary>
        /// Page size for the report
        /// </summary>
		public PageSizeType PageSize { get; set; }


        /// <summary>
        /// Page size index if applicable, when it matchs the Windows GDI page size indexes
        /// </summary>
		public int PageSizeIndex { get; set; }

        /// <summary>
        /// Page height in twips
        /// </summary>
        public int PageHeight { get; set; }

        /// <summary>
        /// Page width in twips
        /// </summary>
        public int PageWidth { get; set; }

        /// <summary>
        /// Page height in twips, if the page size is custom defined
        /// </summary>
        public int CustomPageHeight { get; set; }

        /// <summary>
        /// Page width in twips, if the page size is custom defined
        /// </summary>
        public int CustomPageWidth { get; set; }

        /// <summary>
        /// Background color for the pages in preview
        /// </summary>
		public int PageBackColor { get; set; }

        /// <summary>
        /// Default scale when the preview is executed
        /// </summary>
        public AutoScaleType AutoScale { get; set; }

        /// <summary>
        /// Default window size when the preview is executed
        /// </summary>
        public PreviewWindowStyleType PreviewWindow { get; set; }

        /// <summary>
        /// Left margin in twips
        /// </summary>
		public int LeftMargin { get; set; }

        /// <summary>
        /// Top margin in twips
        /// </summary>
        public int TopMargin { get; set; }

        /// <summary>
        /// Right margin in twips
        /// </summary>
        public int RightMargin { get; set; }

        /// <summary>
        /// Bottom margin in twips
        /// </summary>
        public int BottomMargin { get; set; }

        private PrinterSelectType FPrinterSelect;
        /// <summary>
        /// Printer selection option
        /// </summary>
        public PrinterSelectType PrinterSelect
        {
            get { return FPrinterSelect; }
            set
            {
                FPrinterSelect = value;
                FMetaFile.PrinterSelect = FPrinterSelect;
            }
        }
        /// <summary>
        /// Collection of subreports
        /// </summary>
		public SubReports SubReports { get; set; }
        /// <summary>
        /// Report parameters collection
        /// </summary>
		public Params Params { get; set; }

        /// <summary>
        /// Report datasets collection
        /// </summary>
		public DataInfos DataInfo { get; set; }

        /// <summary>
        /// Report databases collections (available connections)
        /// </summary>
		public DatabaseInfos DatabaseInfo { get; set; }

        /// <summary>
        /// Number of copies to print by default
        /// </summary>
		public int Copies { get; set; }

        /// <summary>
        /// Collate copies by default
        /// </summary>
		public bool CollateCopies { get; set; }

        /// <summary>
        /// Two pass report option, when two pass is enabled the first page of the report 
        /// is not shown (or print) until the full report is calculated, this option allow
        /// the use of PAGECOUNT special expression and other advanced features like skip to
        /// page and position properties in sections.
        /// </summary>
        public bool TwoPass { get; set; }

        /// <summary>
        /// Selects how fonts are handled when printing, using printer resident fonts when applicable.
        /// </summary>
        public PrinterFontsType PrinterFonts { get; set; }
        /// <summary>
        /// When true, the report is only generated if at least one of its datasets contains data.
        /// </summary>
        public bool PrintOnlyIfDataAvailable { get; set; }

        /// <summary>
        /// Format used when serializing the report to a stream or file.
        /// </summary>
        public StreamFormatType StreamFormat { get; set; }

        /// <summary>
        /// True if an action must be executed before the report is printed.
        /// </summary>
        public bool ActionBefore { get; set; }
        /// <summary>
        /// True if an action must be executed after the report is printed.
        /// </summary>
        public bool ActionAfter { get; set; }
        /// <summary>
        /// True if the about box may be shown from the preview window.
        /// </summary>
        public bool PreviewAbout { get; set; }
        /// <summary>
        /// Default PDF (Type1) font used for new text items while designing the report.
        /// </summary>
        public PDFFontType Type1Font { get; set; }
        private short FFontSize;
        private short FFontSizeHundredths;
        /// <summary>
        /// Whole points of the default font size for new text items while designing the report. Setting it
        /// leaves the size without decimals, see <see cref="FontSizeDecimal"/>.
        /// </summary>
        public short FontSize
        {
            get { return FFontSize; }
            set { FFontSize = value; FFontSizeHundredths = 0; }
        }
        /// <summary>
        /// Hundredths of a point of the default font size, from 0 to 99. Saved only when there are any,
        /// after <see cref="FontSize"/>.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public short FontSizeHundredths
        {
            get { return FFontSizeHundredths; }
            set { FFontSizeHundredths = FontSizes.Hundredths(value); }
        }
        /// <summary>
        /// Default font size in points for new text items, with its decimals, two at most.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public double FontSizeDecimal
        {
            get { return FontSizes.Join(FFontSize, FFontSizeHundredths); }
            set { FontSizes.Split(value, out FFontSize, out FFontSizeHundredths); }
        }
        /// <summary>
        /// Default font rotation in tenths of a degree for new text items.
        /// </summary>
        public short FontRotation { get; set; }
        /// <summary>
        /// Default font style flags (bold, italic, underline) for new text items.
        /// </summary>
        public int FontStyle { get; set; }
        /// <summary>
        /// Default font color for new text items.
        /// </summary>
        public int FontColor { get; set; }
        /// <summary>
        /// Default background color for new text items.
        /// </summary>
        public int BackColor { get; set; }
        /// <summary>
        /// Default transparency for new text items; when true the background is not painted.
        /// </summary>
        public bool Transparent { get; set; }
        /// <summary>
        /// Default value indicating whether text that does not fit is cut for new text items.
        /// </summary>
        public bool CutText { get; set; }
        /// <summary>
        /// Default horizontal text alignment for new text items.
        /// </summary>
        public TextAlignType Alignment { get; set; }
        /// <summary>
        /// Default vertical text alignment for new text items.
        /// </summary>
        public TextAlignVerticalType VAlignment { get; set; }
        /// <summary>
        /// Default word wrapping setting for new text items.
        /// </summary>
        public bool WordWrap { get; set; }
        /// <summary>
        /// Default value indicating whether new text items are restricted to a single line.
        /// </summary>
        public bool SingleLine { get; set; }
        /// <summary>
        /// Default value indicating whether new text items may span multiple pages.
        /// </summary>
        public bool MultiPage { get; set; }
        /// <summary>
        /// Default print step (character pitch) for new text items.
        /// </summary>
        public PrintStepType PrintStep { get; set; }
        /// <summary>
        /// Default paper source (bin) index requested from the printer.
        /// </summary>
        public int PaperSource { get; set; }
        /// <summary>
        /// Default duplex printing mode requested from the printer.
        /// </summary>
        public int Duplex { get; set; }
        /// <summary>
        /// Name of the paper form to force on the printer, when specified.
        /// </summary>
        public string ForcePaperName { get; set; }
        private short FLinesPerInch;
        /// <summary>
        /// Number of lines per inch used to align sections, propagated to the metafile.
        /// </summary>
        public short LinesPerInch
        {
            get
            {
                return FLinesPerInch;
            }
            set
            {
                FLinesPerInch = value;
                FMetaFile.LinesPerInch = FLinesPerInch;
            }
        }
        /// <summary>
        /// Files embedded into the generated document, such as PDF attachments.
        /// </summary>
        public List<EmbeddedFile> EmbeddedFiles = new List<EmbeddedFile>();
        /// <summary>
        /// PDF conformance level used when exporting to PDF.
        /// </summary>
        public PDFConformanceType PDFConformance = PDFConformanceType.PDF_1_4;
        /// <summary>
        /// True to compress the generated PDF streams.
        /// </summary>
        public bool PDFCompressed;
        // Metadata
        /// <summary>
        /// Document author stored in the generated document metadata.
        /// </summary>
        public string DocAuthor { get; set; }
        /// <summary>
        /// Document title stored in the generated document metadata.
        /// </summary>
        public string DocTitle { get; set; }
        /// <summary>
        /// Document subject stored in the generated document metadata.
        /// </summary>
        public string DocSubject { get; set; }
        /// <summary>
        /// Document producer stored in the generated document metadata.
        /// </summary>
        public string DocProducer { get; set; }
        /// <summary>
        /// Document creator stored in the generated document metadata.
        /// </summary>
        public string DocCreator { get; set; }
        /// <summary>
        /// Document creation date stored in the generated document metadata.
        /// </summary>
        public string DocCreationDate { get; set; }
        /// <summary>
        /// Document modification date stored in the generated document metadata.
        /// </summary>
        public string DocModificationDate { get; set; }
        /// <summary>
        /// Document keywords stored in the generated document metadata.
        /// </summary>
        public string DocKeywords { get; set; }
        /// <summary>
        /// XMP metadata content embedded in the generated document.
        /// </summary>
        public string DocXMPContent { get; set; }
        /// <summary>
        /// True to show the page margins in the preview window.
        /// </summary>
        public bool PreviewMargins { get; set; }
        /// <summary>
        /// Expression evaluator used to resolve report expressions and identifiers.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public Evaluator Evaluator;
        /// <summary>
        /// Page orientation currently applied while processing the report.
        /// </summary>
        public OrientationType CurrentOrientation;
        /// <summary>
        /// True when the page size must be recalculated for the current page.
        /// </summary>
        public bool UpdatePageSize;
        /// <summary>
        /// Receives where the run of the report is: the stage, the dataset, the record and the page (see
        /// <see cref="ReportRunProgress"/>). It is called in the thread of the run, at most twice a second, and an
        /// error in it does not stop the report. <see cref="OnProgress"/> and <see cref="OnWorkProgress"/> are not
        /// affected.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public IProgress<ReportRunProgress> RunProgress
        {
            get { return FMetaFile.RunProgress; }
            set { FMetaFile.RunProgress = value; }
        }
        /// <summary>
        /// Cancels the run of the report from any thread, also while it waits for the database: the query is stopped
        /// (IDbCommand.Cancel, or the request of the Agent). The run ends in an
        /// <see cref="OperationCanceledException"/> with the datasets closed. With a connection of the host
        /// (<see cref="Reportman.Reporting.DatabaseInfo.SqlExecuter"/>) it depends on the Cancel of its commands.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public CancellationToken RunCancellation
        {
            get { return FMetaFile.RunCancellation; }
            set { FMetaFile.RunCancellation = value; }
        }
        /// <summary>
        /// The end of a run that was cancelled: whatever error it stopped with (the one of the database, or that one
        /// wrapped with the name of an item), it is said as what it is, with the datasets closed.
        /// </summary>
        protected Exception RunCancelled(Exception E)
        {
            try
            {
                DeActivateDatasets();
            }
            catch (Exception)
            {
                // A connection whose query was stopped may refuse to end its transaction: closed all the same
            }
            return new OperationCanceledException(Translator.TranslateStr(503), E, RunCancellation);
        }
        private void NotifyOpening(string alias)
        {
            RunCancellation.ThrowIfCancellationRequested();
            if (FMetaFile.RunProgressDue(ReportRunStage.Opening, true))
                FMetaFile.NotifyRunProgress(new ReportRunProgress { Stage = ReportRunStage.Opening, Dataset = alias });
        }
        /// <summary>A dataset that is read whole into memory has this many rows already.</summary>
        internal void ReadingRecords(string alias, int records, int? total)
        {
            RunCancellation.ThrowIfCancellationRequested();
            if (FMetaFile.RunProgressDue(ReportRunStage.Reading, false))
                FMetaFile.NotifyRunProgress(new ReportRunProgress
                {
                    Stage = ReportRunStage.Reading,
                    Dataset = alias,
                    Record = records,
                    RecordCount = total
                });
        }
        // The record is the one of the main subreport that prints: the datasets of its details are opened again for
        // each one of its records, and their names and numbers would jump
        private void NotifyProcessing()
        {
            ReportRunProgress progress = new ReportRunProgress { Stage = ReportRunStage.Processing };
            int pages = FMetaFile.Pages.CurrentCount;
            if (pages > 0)
                progress.Page = pages;
            int index = Math.Min(CurrentSubReportIndex, SubReports.Count - 1);
            if (index >= 0)
            {
                SubReport main = SubReports[index];
                for (int i = 0; (i < SubReports.Count) && (main.ParentSubReport != null); i++)
                    main = main.ParentSubReport;
                int dataindex = main.Alias.Length == 0 ? -1 : DataInfo.IndexOf(main.Alias);
                if (dataindex >= 0)
                {
                    ReportDataset data = DataInfo[dataindex].Data;
                    progress.Dataset = main.Alias;
                    // Closed at the end of the report, when its numbers are gone
                    if (data.Active && (data.RecordNumber > 0))
                    {
                        progress.Record = data.RecordNumber;
                        progress.RecordCount = data.TotalRecords;
                    }
                }
            }
            FMetaFile.NotifyRunProgress(progress);
        }
        /// <summary>
        /// Internal progress procedure
        /// </summary>
        /// <param name="finished">When finished calls an event if assigned</param>
		protected void CheckProgress(bool finished)
        {
            RunCancellation.ThrowIfCancellationRequested();
            if (FMetaFile.RunProgressDue(ReportRunStage.Processing, finished))
                NotifyProcessing();
            mmlast = System.DateTime.Now;
            TimeSpan difmilis = mmlast - mmfirst;
#if REPMAN_COMPACT
			if ((difmilis.Seconds>=(double)MILIS_PROGRESS_DEFAULT/1000) || finished)
#else
            if ((difmilis.TotalMilliseconds >= MILIS_PROGRESS_DEFAULT) || finished)
#endif
            {
                mmfirst = System.DateTime.Now;
                bool docancel = false;
                if (OnProgress != null)
                    OnProgress(this, ref docancel);
                if (!docancel)
                {
                    if (OnWorkProgress != null)
                        OnWorkProgress(FRecordCount, FMetaFile.Pages.CurrentCount, ref docancel);
                }
                if (docancel)
                    throw new UnNamedException(Translator.TranslateStr(503));
            }
        }
        /// <summary>
        /// Registers a report item in the components collection, indexed by its uppercase name.
        /// </summary>
        /// <param name="it">Report item to add.</param>
        public void AddComponent(ReportItem it)
        {
            if (it.Name.Length > 0)
            {
                if (Components.IndexOfKey(it.Name.ToUpper()) >= 0)
                {

                }
                else
                    Components.Add(it.Name.ToUpper(), it);
            }
        }
        /// <summary>
        /// Rounds the top margin and every section height so they align to the grid
        /// defined by the given number of lines per inch.
        /// </summary>
        /// <param name="linesPerInch">Number of lines per inch used as the alignment step.</param>
        public void AlignSectionsTo(int linesPerInch)
        {
            double lineHeightDouble = Math.Round((double)Twips.TWIPS_PER_INCH / ((double)linesPerInch));
            double lineasTopMarginDouble = (double)TopMargin / lineHeightDouble;
            int lineasTopMargin = Convert.ToInt32(Math.Round(lineasTopMarginDouble));
            TopMargin = Convert.ToInt32(lineasTopMargin * lineHeightDouble);
            foreach (var subrep in SubReports)
            {
                foreach (var section in subrep.Sections)
                {
                    double lineasSeccionDouble = (double)section.Height / lineHeightDouble;
                    int lineas = Convert.ToInt32(Math.Round(lineasSeccionDouble));
                    int newHeight = Convert.ToInt32(lineas * lineHeightDouble);
                    section.Height = newHeight;
                }
            }
        }
        /// <summary>
        /// Removes a report item from the components collection.
        /// </summary>
        /// <param name="it">Report item to remove.</param>
        public void RemoveComponent(ReportItem it)
        {
            int index = Components.IndexOfKey(it.Name);
            if (index >= 0)
                Components.Remove(it.Name);
        }
        private void StopWork()
        {
            if (FExecuting)
                if (FThreadExec != null)
                {
                    AbortingThread = true;
#if REPMAN_COMPACT
#else
                    FThreadExec.Interrupt();
#endif
                    FExecuting = false;
                    FThreadExec = null;
                }
        }
        private void ReleaseMetafile()
        {
            EndPrint();
        }

        /// <summary>
        /// Initializes a new report with default margins, grid, fonts, collections and evaluator.
        /// </summary>
        protected BaseReport()
        {
            FMetaFile = new MetaFile();
            AsyncPriority = ThreadPriority.Normal;
            FGroupHeaders = new Sections();
            GFooters = new Sections();
            GHeaders = new Sections();
            Components = new ReportItems();
            FTotalPages = new TotalPages();
            LinesPerInch = 600;
            PaperSource = 0;
            Duplex = 0;
            PreviewMargins = false;
            PreviewAbout = true;
            StreamFormat = StreamFormatType.Text;
            Language = -1;
            Copies = 1;
            PageOrientation = OrientationType.Default;
            // Means default pagesize
            PageSize = PageSizeType.Default;
            LeftMargin = DEFAULT_LEFTMARGIN;
            RightMargin = DEFAULT_RIGHTMARGIN;
            BottomMargin = DEFAULT_BOTTOMMARGIN;
            TopMargin = DEFAULT_TOPMARGIN;
            // Means white
            PageBackColor = 0xFFFFFF;
            PageWidth = DEFAULT_PAGEWIDTH;
            PageHeight = DEFAULT_PAGEHEIGHT;
            CustomPageWidth = DEFAULT_PAGEWIDTH;
            CustomPageHeight = DEFAULT_PAGEHEIGHT;
            AutoScale = AutoScaleType.Wide;
            // Def values of grid
            GridVisible = true;
            GridEnabled = true;
            GridColor = CONS_DEFAULT_GRIDCOLOR;
            GridWidth = CONS_DEFAULT_GRIDWIDTH;
            GridHeight = CONS_DEFAULT_GRIDWIDTH;
            // Subreports
            SubReports = new SubReports();
            // Data Info
            DataInfo = new DataInfos();
            DatabaseInfo = new DatabaseInfos();
            Params = new Params();
            // Metafile
            FMetaFile.OnRequestPage += new RequestPageEvent(RequestPage);
            FMetaFile.OnRelease += new MetaStopWork(ReleaseMetafile);
            FMetaFile.OnBeginPrint += new BeginPrintOut(BeginPrint);
            this.OnWorkProgress += new MetaFileWorkProgress(FMetaFile.WorkProgress);
            this.OnWorkAsyncError += new MetaFileWorkAsyncError(FMetaFile.WorkAsyncError);
            FMetaFile.OnStopWork += new MetaStopWork(StopWork);
            FDataAlias = new DatasetAlias();
            // Other
            // Default font
            LFontName = "Helvetica";
            WFontName = "Arial";
            FontSize = 10;
            FontRotation = 0;
            FontStyle = 0;
            FontColor = 0;
            BackColor = 0xFFFFFF;
            Transparent = true;
            CutText = false;
            PendingSections = new Sections();
            EvalIdens = new EvalIdentifiers
            {
                { "PAGE", new IdenReportVar(Evaluator, this, "PAGE") },
                { "PAGINA", new IdenReportVar(Evaluator, this, "PAGE") },
                { "LANGUAGE", new IdenReportVar(Evaluator, this, "LANGUAGE") },
                { "PAGENUM", new IdenReportVar(Evaluator, this, "PAGENUM") },
                { "PAGEWIDTH", new IdenReportVar(Evaluator, this, "PAGEWIDTH") },
                { "PAGEHEIGHT", new IdenReportVar(Evaluator, this, "PAGEHEIGHT") },
                { "FREE_SPACE_CMS", new IdenReportVar(Evaluator, this, "FREE_SPACE_CMS") },
                { "FREE_SPACE_INCH", new IdenReportVar(Evaluator, this, "FREE_SPACE_INCH") },
                { "FREE_SPACE_TWIPS", new IdenReportVar(Evaluator, this, "FREE_SPACE_TWIPS") },
                { "CURRENTGROUP", new IdenReportVar(Evaluator, this, "CURRENTGROUP") },
                { "CURRENTPOSX", new IdenReportVar(Evaluator, this, "CURRENTPOSX") },
                { "CURRENTPOSY", new IdenReportVar(Evaluator, this, "CURRENTPOSY") },
                { "FIRSTSECTION", new IdenReportVar(Evaluator, this, "FIRSTSECTION") },
                { "EOF", new IdenEof(Evaluator, this) },
                { "SETLANGUAGE", new IdenSetLanguage(Evaluator, this) },
                { "REOPEN", new IdenReOpen(Evaluator, this) },
                { "GRAPHICOP", new IdenGraphicOp(Evaluator, this) },
                { "IMAGEOP", new IdenImageOp(Evaluator, this) },
                { "BARCODEOP", new IdenBarcodeOp(Evaluator, this) },
                { "TEXTOP", new IdenTextOp(Evaluator, this) },
                { "TEXTHEIGHT", new IdenTextHeight(Evaluator, this) },
                { "PARAMINFO", new IdenParamInfo(Evaluator, this) },
                { "SETPAGESOURCE", new IdenPageOp(Evaluator, this) },
                { "SETPAGEORIENTATION", new IdenOrientationOp(Evaluator, this) },
                { "GETVALUEFROMSQL", new IdenGetValueFromSQL(Evaluator, this) },
                { "GRAPHICNEW", new IdenGraphicNew(Evaluator, this) },
                { "GRAPHICNEWXY", new IdenGraphicNewXY(Evaluator, this) },
                { "GRAPHICNEWFUNCTION", new IdenGraphicNewFunction(Evaluator, this) },
                { "GRAPHICCLEAR", new IdenGraphicClear(Evaluator, this) },
                { "GRAPHICCOLOR", new IdenGraphicColor(Evaluator, this) },
                { "GRAPHICSERIECOLOR", new IdenGraphicSerieColor(Evaluator, this) },
                { "GRAPHICBOUNDS", new IdenGraphicBounds(Evaluator, this) }
            };

            InitEvaluator();
        }
        /// <summary>
        /// Loads a report from the first row returned by the given database command.
        /// </summary>
        /// <param name="selecommand">Command whose first column of the first row holds the report bytes.</param>
        public void LoadFromCommand(IDbCommand selecommand)
        {
            using (IDataReader reader = selecommand.ExecuteReader())
            {
                if (reader.Read())
                {
                    LoadFromDataReader(reader);
                }
                else
                    throw new Exception("No rows in command");
            }
        }
        /// <summary>
        /// Loads a report from the first column of the current row of a data reader.
        /// </summary>
        /// <param name="areader">Data reader positioned on the row that holds the report bytes.</param>
        public void LoadFromDataReader(IDataReader areader)
        {
            int blength = System.Convert.ToInt32(areader.GetBytes(0, 0, null, 0, 0));
            byte[] bytes = new byte[blength];
            areader.GetBytes(0, 0, bytes, 0, blength);
            MemoryStream mems = new MemoryStream(bytes);
            try
            {
                LoadFromStream(mems);
            }
            finally
            {
#if REPMAN_DOTNET1

#else
                mems.Dispose();
#endif
            }
        }
        /// <summary>
        /// Loads a report from a stream, optionally converting it to the .Net data drivers.
        /// </summary>
        /// <param name="astream">Stream containing the report definition.</param>
        /// <param name="convertToDotNet">When true, converts data drivers and SQL parameters to the .Net format after loading.</param>
        public void LoadFromStream(Stream astream, bool convertToDotNet = true)
        {
            ReportReader areader = new ReportReader(this);
            areader.LoadFromStream(astream);
            if (convertToDotNet)
                ConvertToDotNet();
        }
        /// <summary>
        /// Converts a report to dot net, changing data driver type and parameters in sql sentences
        /// </summary>
        public void ConvertToDotNet()
        {
            int index;
            bool doconvert = false;
            for (index = 0; index < DatabaseInfo.Count; index++)
            {
                // A SQLite connection of the Delphi engine kept in the report (the samples) already
                // runs here (DatabaseInfo.IsEngineSqlite): converting it would change its SQL
                // parameters and its driver, and the report would stop working in Delphi once saved
                if ((DatabaseInfo[index].Driver != (DriverType.DotNet2)) && (DriverType.Mybase != DatabaseInfo[index].Driver)
                    && !DatabaseInfo[index].IsEngineSqlite())
                {
                    doconvert = true;
                    break;
                }
            }
            if (!doconvert)
                return;
            // Before the conversion changes the drivers: a connection of a driver only the Delphi engine
            // has. The Reportman Agent (HttpAgent) is in both engines, keeps its driver and is converted
            // each time the report is loaded, so it does not tell where the report was designed
            bool fromDelphi = false;
            foreach (DatabaseInfo dbinfo in DatabaseInfo)
            {
                if ((dbinfo.Driver != DriverType.DotNet2) && (dbinfo.Driver != DriverType.Mybase) &&
                    (dbinfo.Driver != DriverType.HttpAgent) && !dbinfo.IsEngineSqlite())
                    fromDelphi = true;
            }
            ReportReader.ConvertToDotNet((Report)this, DriverType.DotNet2, "");
            if (fromDelphi)
            {
                ConvertedFromDelphi = true;
                // The evaluator of the report may be there already (created with the report)
                if (Evaluator != null)
                    Evaluator.DelphiMasks = true;
            }
        }
        /// <summary>
        /// Loads a report from a stream using the given read buffer size.
        /// </summary>
        /// <param name="astream">Stream containing the report definition.</param>
        /// <param name="bufsize">Buffer size in bytes used while reading the stream.</param>
        public void LoadFromStream(Stream astream, int bufsize)
        {
            ReportReader areader = new ReportReader(this);
            areader.LoadFromStream(astream, bufsize);
        }
        /// <summary>
        /// Loads a report from a file on disk.
        /// </summary>
        /// <param name="filename">Path of the report file to load.</param>
        public void LoadFromFile(string filename)
        {
            ReportReader areader = new ReportReader(this);
            areader.LoadFromFile(filename);
            ReportFolder = Path.GetDirectoryName(Path.GetFullPath(filename));
        }
        /// <summary>
        /// Saves the report definition to a stream using the given stream version.
        /// </summary>
        /// <param name="astream">Destination stream.</param>
        /// <param name="version">Stream format version to write.</param>
        public void SaveToStream(Stream astream, StreamVersion version = StreamVersion.V2)
        {
            // An initial expression evaluated to show or print the report is saved as the expression,
            // not as the value it gave today (as the Delphi engine does).
            RestoreInitialValues();
            ReportWriter areader = new ReportWriter(this);
            areader.SaveToStream(astream, version);
        }
        /// <summary>
        /// Saves the report definition to a file using the given stream version.
        /// </summary>
        /// <param name="filename">Destination file path.</param>
        /// <param name="version">Stream format version to write.</param>
        public void SaveToFile(string filename, StreamVersion version = StreamVersion.V2)
        {
            RestoreInitialValues();
            ReportWriter areader = new ReportWriter(this);
            areader.SaveToFile(filename, version);

        }
        /// <summary>
        /// Registers a metafile object that must display the total number of pages once the
        /// report has finished processing.
        /// </summary>
        /// <param name="apageindex">Index of the page that contains the object.</param>
        /// <param name="aobjectindex">Index of the object within the page.</param>
        /// <param name="adisplayformat">Display format applied to the total pages value.</param>
        public void AddTotalPagesItem(int apageindex, int aobjectindex,
                        string adisplayformat)
        {
            TotalPage aobject = new TotalPage();
            aobject.PageIndex = apageindex;
            aobject.ObjectIndex = aobjectindex;
            aobject.DisplayFormat = adisplayformat;
            FTotalPages.Add(aobject);
        }
        /// <summary>
        /// Ensures the requested page has been generated, processing pages synchronously or
        /// asynchronously as needed, and returns whether the last page has been reached.
        /// </summary>
        /// <param name="pageindex">Zero based index of the page to generate.</param>
        /// <returns>True if the report has reached its last page.</returns>
        public bool RequestPage(int pageindex)
        {
            if (pageindex == int.MaxValue)
                pageindex--;
            if (this.LastPage)
                return true;
            if (this.TwoPass)
            {
                AsyncExecution = false;
                pageindex = int.MaxValue - 1;
            }
            if (pageindex < FMetaFile.Pages.CurrentCount)
                return LastPage;
            if (FExecuting)
            {
                while ((FExecuting) && (FMetaFile.Pages.CurrentCount <= (pageindex)))
#if REPMAN_COMPACT
					Thread.Sleep(100);
#else
                    Thread.Sleep(System.TimeSpan.FromMilliseconds(100));
#endif
                return LastPage;
            }
            else
            {
                if (AsyncExecution)
                {
                    PrintNextPage();
                    fintpageindex = int.MaxValue;
                    FExecuting = true;
                    try
                    {
                        FThreadExec = new System.Threading.Thread(new ThreadStart(DoPrintInternal));
                        FThreadExec.Priority = AsyncPriority;
                        AbortingThread = false;
                        FThreadExec.Start();
                    }
                    catch (Exception)
                    {
                        FExecuting = false;
                        FThreadExec = null;
                        throw;
                    }
                    while ((FExecuting) && (FMetaFile.Pages.CurrentCount <= (pageindex)))
#if REPMAN_COMPACT
						Thread.Sleep(100);
#else
                        Thread.Sleep(System.TimeSpan.FromMilliseconds(100));
#endif
                }
                else
                {
                    fintpageindex = pageindex;
                    DoPrintInternal();
                }
            }
            return LastPage;
        }
        private void DoPrintInternal()
        {
            try
            {
                if (!this.LastPage)
                {
                    CheckProgress(false);
                    while (!PrintNextPage())
                    {
                        CheckProgress(false);
                        if (PageNum > MAX_PAGENUM)
                            throw new UnNamedException("Maximum number of pages reached" +
                                MAX_PAGENUM.ToString());
                        if (PageNum >= fintpageindex)
                            break;
                        if (LastPage)
                            break;
                    }
                }
                FExecuting = false;
                CheckProgress(false);
            }
            catch (Exception E)
            {
                FExecuting = false;
                // Cancelled by its token in its own thread: nobody waits for the exception, and it is not an error
                if ((FThreadExec != null) && RunCancellation.IsCancellationRequested)
                    return;
                if ((FThreadExec == null && (!AbortingThread)))
                    throw;
                if (!(AbortingThread))
                {
                    if (OnWorkAsyncError != null)
                        OnWorkAsyncError(E.Message);
                    else
                        throw;
                }
            }
        }

        /// <summary>
        /// Rebuilds the lists of global page headers and footers from every subreport.
        /// </summary>
        protected void FillGlobalHeaders()
        {
            GHeaders.Clear();
            GFooters.Clear();
            for (int i = 0; i < SubReports.Count; i++)
            {
                SubReport subrep = SubReports[i];
                int j = subrep.FirstPageHeader;
                for (int k = 0; k < subrep.PageHeaderCount; k++)
                {
                    if (subrep.Sections[j + k].Global)
                        GHeaders.Add(subrep.Sections[j + k]);

                }
                j = subrep.FirstPageFooter;
                for (int k = 0; k < subrep.PageFooterCount; k++)
                {
                    if (subrep.Sections[j + k].Global)
                        GFooters.Add(subrep.Sections[j + k]);

                }
            }
        }
        /// <summary>
        /// Finishes report processing, deactivating datasets, updating total pages and
        /// releasing the metafile.
        /// </summary>
        public void EndPrint()
        {
            DeActivateDatasets();
            section = null;
            subreport = null;
            printing = false;
            FDriver = null;
            if (FMetaFile != null)
            {
                FMetaFile.UpdateTotalPages(FTotalPages);
                FMetaFile.Finish();
            }
            LastPage = true;
        }
        /// <summary>
        /// Creates a fresh expression evaluator and wires its dataset needed event and language.
        /// </summary>
        public void InitEvaluator()
        {
            Evaluator = new Evaluator();
            Evaluator.OnDatasetNeeded += Evaluator_OnDatasetNeeded;
            Evaluator.Language = Language;
            Evaluator.DelphiMasks = ConvertedFromDelphi;
        }
        SortedList<string, string> openingDatasets = new SortedList<string, string>();
        private void Evaluator_OnDatasetNeeded(DataNeededEventArgs args)
        {
            if (openingDatasets.ContainsKey(args.Dataset))
            {
                return;
            }
            openingDatasets.Add(args.Dataset, args.Dataset);
            try
            {
                DataInfo dinfo = DataInfo[args.Dataset];
                if (dinfo != null)
                {
                    if (dinfo.DataReader == null)
                    {
                        UpdateParamsBeforeOpen(DataInfo.IndexOf(args.Dataset), true);
                        dinfo.Connect();
                    }
                }
            }
            finally
            {
                openingDatasets.Remove(args.Dataset);
            }
        }

        /// <summary>
        /// Registers report items in the evaluator and computes the initial value of every parameter.
        /// </summary>
        public void InitializeParams()
        {
            AddReportItemsToEvaluator(Evaluator);

            for (int i = 0; i < Params.Count; i++)
            {
                // An initial expression not evaluated yet (no parameters form was shown): its value
                // is the expression's result, as in the Delphi engine at BeginPrint.
                Params[i].UpdateInitialValue();
                if (Params[i].ParamType == ParamType.ExpreB)
                {
                    string paramname = Params[i].Alias;
                    try
                    {
                        if (Params[i].Value.VarType != VariantType.Null)
                        {
                            string text = "M." + paramname + ":=(" + Params[i].Value.ToString() + ")";
                            Evaluator.EvaluateText(text);
                            Params[i].LastValue = Evaluator.EvaluateText(paramname);
                        }
                    }
                    catch (Exception E)
                    {
                        throw new ReportException(E.Message + "Parameter error:" +
                            Params[i].Alias, Params[i], "Value");
                    }
                }
                else
                    Params[i].LastValue = Params[i].ListValue;
            }
            Evaluator.Language = Language;

        }
        private int NewLanguage(int newlanguage)
        {
            // Setting this property, sets the language for evaluator and parameters
            Language = newlanguage;
            return newlanguage;
        }
        private Variant GetSQLValueOp(string connectionname, string SQL)
        {
            int index = DatabaseInfo.IndexOf(connectionname.ToUpper());
            if (index < 0)
                throw new NamedException("Connection name not found:" + connectionname, connectionname);
            Variant aresult = new Variant();
            // Closed at once: an open reader would keep the connection busy for the next command
            using (IDataReader adatareader = DatabaseInfo[index].GetDataReaderFromSQL(SQL, "", Params, false))
            {
                if (adatareader != null && adatareader.Read())
                    aresult.AssignFromObject(adatareader[0]);
            }
            return aresult;
        }
        private bool GraphicClear(string graphicident)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicClear");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.Clear();
            return true;
        }
        private bool GraphicNew(string graphicident, double newvalue, bool change, string valuecaption, string seriecaption)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicNew");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.NewValue(newvalue, change, valuecaption, seriecaption);
            return true;
        }
        private bool GraphicNewXY(string graphicident, double xvalue, double newvalue, bool change, string valuecaption, string seriecaption)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicNew");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.NewValueXY(xvalue, newvalue, change, valuecaption, seriecaption);
            return true;
        }
        private bool GraphicNewFunction(string graphicident, string functionName, string functionParams, string seriecaption)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicNew");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.NewFunction(functionName, functionParams, seriecaption);
            return true;
        }
        private bool GraphicBounds(string graphicident, bool autol, bool autoh, double lvalue, double hvalue, bool logaritmic,
            double logBase, bool inverted)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicNew");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.GraphicBounds(autol, autoh, lvalue, hvalue, logaritmic, logBase, inverted);
            return true;
        }
        private bool GraphicColor(string graphicident, int newcolor)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicColor");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.GraphicColor(newcolor);
            return true;
        }
        private bool GraphicSerieColor(string graphicident, int newcolor)
        {
            EvalIdentifier niden = Evaluator.SearchIdentifier(graphicident);
            if (!(niden is VariableGraph))
                throw new Exception("Identifier: " + graphicident + " is not a grafic, calling GraphicSerieColor");
            VariableGraph vgraph = (VariableGraph)niden;
            vgraph.GraphicSerieColor(newcolor);
            return true;
        }
        private bool GraphicOp(int Left, int Top, int Width,
            int Height, int DrawStyle, int BrushStyle, int BrushColor,
            int PenStyle, int PenWidth, int PenColor)
        {
            // GRAPHICOP, IMAGEOP, BARCODEOP and TEXTOP take (Top, Left, ...) in the Delphi engine, as their
            // help says; this engine reads them as (Left, Top, ...), and reports written for it rely on
            // that order. A report converted from Delphi keeps the order of Delphi
            if (ConvertedFromDelphi)
            {
                int delphiTop = Left;
                Left = Top;
                Top = delphiTop;
            }
            MetaObjectDraw obj = new MetaObjectDraw();
            obj.MetaType = MetaObjectType.Draw;
            obj.Top = Top; obj.Left = Left; obj.Height = Height; obj.Width = Width;
            obj.DrawStyle = (ShapeType)DrawStyle; obj.BrushStyle = BrushStyle;
            obj.BrushColor = BrushColor; obj.PenStyle = PenStyle;
            obj.PenWidth = PenWidth; obj.PenColor = PenColor;
            FMetaFile.Pages[FMetaFile.CurrentPage].Objects.Add(obj);
            return true;
        }
        private bool OrientationOp(int orientation)
        {
            if ((orientation < 0) || (orientation > 2))
            {
                throw new UnNamedException("Invalid page orientation");
            }
            CurrentOrientation = (OrientationType)orientation;
            UpdatePageSize = true;
            return true;
        }
        private bool PageOp(int pageIndex, bool custom,
            int customwidth, int customheight, int papersource,
            string forcepapername, int duplex)
        {
            if (pageIndex < MetaFile.Pages.Count)
            {
                var page = MetaFile.Pages[pageIndex];
                page.UpdatedPageSize = true;
                if (page.PageDetail == null)
                {
                    page.PageDetail = new PageSizeDetail();
                }
                PageSizeDetail PageDetail = page.PageDetail;
                PageDetail.Duplex = Duplex;

                PageDetail.Index = pageIndex;
                PageDetail.Custom = custom;
                PageDetail.CustomHeight = customheight;
                PageDetail.CustomWidth = customwidth;
                PageDetail.PaperSource = papersource;
                PageDetail.ForcePaperName = forcepapername;
            }
            return true;

        }
        private bool ImageOp(int Left, int Top, int Width,
            int Height, int DrawStyle, int dpires, bool PreviewOnly,
            string Image)
        {
            // GRAPHICOP, IMAGEOP, BARCODEOP and TEXTOP take (Top, Left, ...) in the Delphi engine, as their
            // help says; this engine reads them as (Left, Top, ...), and reports written for it rely on
            // that order. A report converted from Delphi keeps the order of Delphi
            if (ConvertedFromDelphi)
            {
                int delphiTop = Left;
                Left = Top;
                Top = delphiTop;
            }
            MemoryStream astream;
            // Search for the image
            bool aresult = false;
            astream = Evaluator.GetStreamFromExpression(Image);
            if (astream != null)
            {
                MetaObjectImage obj = new MetaObjectImage();
                obj.MetaType = MetaObjectType.Image;
                obj.Top = Top; obj.Left = Left; obj.Height = Height; obj.Width = Width;
                obj.DrawImageStyle = (ImageDrawStyleType)DrawStyle; obj.DPIRes = dpires;
                obj.PreviewOnly = PreviewOnly;
                obj.DPIRes = dpires;
                obj.StreamPos = FMetaFile.Pages[FMetaFile.CurrentPage].AddStream(astream, false);
                obj.StreamSize = astream.Length;
                FMetaFile.Pages[FMetaFile.CurrentPage].Objects.Add(obj);
            }
            return aresult;
        }
        private bool BarcodeOp(int Left, int Top, int Width,
            int Height, string Expression, string DisplayFormat,
            int BarType, int Modul, double Ratio, double Rotation,
            bool CalcChecksum, int BrushColor)
        {
            // GRAPHICOP, IMAGEOP, BARCODEOP and TEXTOP take (Top, Left, ...) in the Delphi engine, as their
            // help says; this engine reads them as (Left, Top, ...), and reports written for it rely on
            // that order. A report converted from Delphi keeps the order of Delphi
            if (ConvertedFromDelphi)
            {
                int delphiTop = Left;
                Left = Top;
                Top = delphiTop;
            }
            Variant FValue;
            string data;
            BarcodeItem barcode = new BarcodeItem();
            barcode.Report = this;
            barcode.Width = Width;
            barcode.Height = Height;
            barcode.BarType = (BarcodeType)BarType;
            barcode.Modul = Modul;
            barcode.Ratio = Ratio;
            barcode.Rotation = System.Convert.ToInt16(Rotation * 10);
            barcode.Checksum = CalcChecksum;
            FValue = Evaluator.EvaluateText(Expression);
            barcode.CurrentText = FValue.ToString(DisplayFormat, ParamType.Unknown, true, ConvertedFromDelphi);
            data = barcode.CalculateBarcode();
            // Draws Barcode
            barcode.PrintHeight = Height;
            barcode.BColor = BrushColor;
            barcode.DoLines(data, Left, Top, FMetaFile);    // draw the barcode
            return true;
        }
        private bool TextOp(int Left, int Top, int Width,
            int Height, string Text, string LFontName, string WFontName,
            int FontSize, int FontRotation, int FontStyle, int FontColor,
            PDFFontType Type1Font, bool CutText, int Alignment, bool WordWrap,
            bool RightToLeft, PrintStepType PrintStep, int BackColor,
            bool Transparent)
        {
            // As GraphicOp: the order of Delphi, (Top, Left, ...), in a report converted from Delphi
            if (ConvertedFromDelphi)
            {
                int delphiTop = Left;
                Left = Top;
                Top = delphiTop;
            }
            MetaObjectText obj = new MetaObjectText();
            obj.Left = Left; obj.Top = Top; obj.Height = Height; obj.Width = Width;
            obj.FontSize = (short)FontSize;
            obj.FontRotation = (short)FontRotation;
            obj.FontStyle = (short)FontStyle;
            obj.FontColor = FontColor; obj.RightToLeft = RightToLeft;
            obj.CutText = CutText; obj.Alignment = Alignment;
            obj.WordWrap = WordWrap; obj.PrintStep = PrintStep;
            obj.BackColor = BackColor; obj.Transparent = Transparent;
            obj.Type1Font = Type1Font;
            MetaPage page = FMetaFile.Pages[FMetaFile.CurrentPage];
            obj.TextP = page.AddString(Text);
            obj.TextS = Text.Length;
            obj.LFontNameP = page.AddString(LFontName);
            obj.LFontNameS = LFontName.Length;
            obj.WFontNameP = page.AddString(WFontName);
            obj.WFontNameS = WFontName.Length;
            page.Objects.Add(obj);
            return true;
        }
        private int TextHeightOp(string Text, string LFontName,
            string WFontNamem, int RecWidth, int FontSize, int FontStyle,
            int Type1Font, int PrintStep)
        {
            TextObjectStruct textr = new TextObjectStruct();
            System.Drawing.Point extent = new System.Drawing.Point();
            textr.Text = Text;
            textr.LFontName = LFontName;
            textr.WFontName = WFontName;
            textr.FontSize = (short)FontSize;
            textr.FontRotation = 0;
            textr.FontStyle = (short)FontStyle;
            textr.FontColor = 0;
            textr.Type1Font = (PDFFontType)Type1Font;
            textr.CutText = false;
            textr.Alignment = 0;
            textr.WordWrap = true;
            textr.RightToLeft = false;
            textr.PrintStep = (PrintStepType)PrintStep;
            extent.Y = 0;
            extent.X = RecWidth;
            extent = FDriver.TextExtent(textr, extent);
            return extent.Y;
        }
        private Variant ParamInfoOp(string paramName, int index)
        {
            Param param;
            int i, ind;
            Variant aresult = "";
            ind = Params.IndexOf(paramName.ToUpper());
            if (ind < 0)
                throw new NamedException("Parameter not found:" + paramName, paramName);
            param = Params[ind];
            if ((param.ParamType == ParamType.Multiple) ||
             (param.ParamType == ParamType.List) || (param.ParamType == ParamType.SubsExpreList))
            {
                switch (index)
                {
                    case 0:
                        aresult = param.LastValue;
                        break;
                    case 1:
                        // Parameter value as multiple line string, real values
                        if (param.ParamType == ParamType.Multiple)
                        {
                            for (i = 0; i < param.Selected.Count; i++)
                            {
                                ind = System.Convert.ToInt32(param.Selected[i]);
                                if (param.Values.Count > ind)
                                {
                                    if (aresult.ToString().Length > 0)
                                        aresult = aresult + "\n" + param.Values[ind];
                                    else
                                        aresult = param.Values[ind];
                                }
                            }
                        }
                        else
                        {
                            aresult = param.ListValue;
                        }
                        break;
                    case 2:
                        // Parameter value as multiple line string, indexes selected
                        if (param.ParamType == ParamType.Multiple)
                        {
                            for (i = 0; i < param.Selected.Count; i++)
                            {
                                ind = System.Convert.ToInt32(param.Selected[i]);
                                if (aresult.ToString().Length > 0)
                                    aresult = aresult + (char)10 + ind.ToString();
                                else
                                    aresult = ind.ToString();
                            }
                        }
                        else
                        {
                            aresult = param.ListValue.ToString();
                        }
                        break;
                    case 3:
                        // Parameter value as multiple line string, user selection
                        if (param.ParamType == ParamType.Multiple)
                        {
                            for (i = 0; i < param.Selected.Count; i++)
                            {
                                ind = System.Convert.ToInt32(param.Selected[i]);
                                if (param.Items.Count > ind)
                                {
                                    if (aresult.ToString().Length > 0)
                                        aresult = aresult + (char)10 + param.Items[ind];
                                    else
                                        aresult = param.Items[ind];
                                }
                            }
                        }
                        else
                        //                            if (param.ParamType==ParamType.List)
                        //							    aresult=param.Items[param.IndexSelected];
                        //                            else
                        {
                            aresult = param.LastValue.ToString();
                        }
                        break;
                    case 4:
                        // Parameter value as multiple line string, possible values as user see
                        for (i = 0; i < param.Items.Count; i++)
                        {
                            if (aresult.ToString().Length > 0)
                                aresult = aresult + (char)10 + param.Items[i];
                            else
                                aresult = param.Items[i];
                        }
                        break;
                    case 5:
                        // Parameter value as multiple line string, possible values as real values
                        for (i = 0; i < param.Values.Count; i++)
                        {
                            if (aresult.ToString().Length > 0)
                                aresult = aresult + (char)10 + param.Values[i];
                            else
                                aresult = param.Values[i];
                        }
                        break;
                    case 6:
                        // Datasets related to the param
                        for (i = 0; i < param.Datasets.Count; i++)
                        {
                            if (aresult.ToString().Length > 0)
                                aresult = aresult + (char)10 + param.Datasets[i];
                            else
                                aresult = param.Datasets[i];
                        }
                        break;
                    case 7:
                        // Description
                        aresult = param.Description;
                        break;
                    case 8:
                        // Hint
                        aresult = param.Hint;
                        break;
                    case 9:
                        // ErrorMessage
                        aresult = param.ErrorMessage;
                        break;
                    case 10:
                        // Validation
                        aresult = param.Validation;
                        break;
                }
            }
            else
            {
                switch (index)
                {
                    case 6:
                        // Datasets related to the param
                        for (i = 0; i < param.Datasets.Count; i++)
                        {
                            if (aresult.ToString().Length > 0)
                                aresult = aresult + (char)10 + param.Datasets[i];
                            else
                                aresult = param.Datasets[i];
                        }
                        break;
                    case 7:
                        // Description
                        aresult = param.Description;
                        break;
                    case 8:
                        // Hint
                        aresult = param.Hint;
                        break;
                    case 9:
                        // ErrorMessage
                        aresult = param.ErrorMessage;
                        break;
                    case 10:
                        // Validation
                        aresult = param.Validation;
                        break;
                    default:
                        aresult = param.LastValue.AsString;
                        break;
                }
            }
            return aresult;
        }
        private bool ReOpenOp(string datasetName, string sql)
        {
            DataInfo adata;
            int index, i;
            index = DataInfo.IndexOf(datasetName);
            if (index < 0)
                throw new NamedException("No data info found:" + datasetName, datasetName);
            adata = DataInfo[index];
            adata.DisConnect();
            // Evaluates from evaluator all parameters
            for (i = 0; i < Params.Count; i++)
            {
                Params[i].LastValue = Evaluator.EvaluateText("M." + Params[i].Alias);
            }
            adata.SQLOverride = sql;
            adata.Connect();
            return true;
        }

        /// <summary>
        /// Generates the whole report into the given driver, from the first to the last page.
        /// </summary>
        /// <param name="Driver">Print driver that receives the generated document.</param>
        public void PrintAll(PrintOut Driver)
        {
            BeginPrint(Driver);
            try
            {
                Driver.NewDocument(FMetaFile);
                try
                {
                    RequestPage(int.MaxValue);
                }
                finally
                {
                    Driver.EndDocument(FMetaFile);
                }
            }
            finally
            {
                EndPrint();
            }
        }
        /// <summary>
        /// Evaluates the parameters that must be resolved before opening the dataset at the given index.
        /// </summary>
        /// <param name="index">Index of the dataset in the data info collection.</param>
        /// <param name="doeval">When true, parameter expressions are evaluated through the evaluator.</param>
        public void UpdateParamsBeforeOpen(int index, bool doeval)
        {
            int i, aindex;
            Param aparam;
            string paramname;
            for (i = 0; i < Params.Count; i++)
            {
                aparam = Params[i];
                aindex = aparam.Datasets.IndexOf(DataInfo[index].Alias);
                if (aindex >= 0)
                    if (aparam.ParamType == ParamType.ExpreB)
                    {
                        paramname = aparam.Alias;
                        if (aparam.Value.VarType != VariantType.Null)
                        {
                            if (doeval)
                            {
                                Evaluator.EvaluateText("M." + paramname + ":=(" + aparam.Value.AsString + ")");
                                aparam.LastValue = Evaluator.EvaluateText("M." + paramname);
                            }
                            else
                            {
                                aparam.LastValue = Evaluator.EvaluateText(aparam.Value.AsString);
                            }
                        }
                    }
            }
            for (i = 0; i < Params.Count; i++)
            {
                aparam = Params[i];
                aindex = aparam.Datasets.IndexOf(DataInfo[index].Alias);
                if (aindex >= 0)
                    if ((aparam.ParamType == ParamType.SubstExpre) || (aparam.ParamType == ParamType.SubsExpreList))
                    {
                        paramname = aparam.Alias;
                        if (aparam.Value.VarType != VariantType.Null)
                        {
                            if (doeval && ConvertedFromDelphi && (aparam.ParamType == ParamType.SubsExpreList))
                            {
                                // A report of the Delphi engine, as Delphi (TRpBaseReport.UpdateParamsBeforeOpen): the
                                // value chosen in the list is the text to substitute, a string is quoted before it is
                                // evaluated ('N' stays 'N'). A report of this engine evaluates the value itself, as it
                                // always did
                                string text = aparam.Value.AsString;
                                if (aparam.Value.VarType == VariantType.String)
                                    text = "'" + text.Replace("'", "''") + "'";
                                Evaluator.EvaluateText("M." + paramname + ":=(" + text + ")");
                                aparam.LastValue = Evaluator.EvaluateText("M." + paramname);
                            }
                            else if (doeval)
                            {
                                Variant oldvalue = aparam.LastValue;
                                Evaluator.EvaluateText("M." + paramname + ":=(" + aparam.Value.AsString + ")");
                                aparam.LastValue = oldvalue;
                            }
                            else
                            {
                                aparam.LastValue = Evaluator.EvaluateText(aparam.Value.AsString);
                            }
                        }
                    }
            }
        }
        /// <summary>
        /// Evaluates the parameters that must be resolved after opening the dataset at the given index.
        /// </summary>
        /// <param name="index">Index of the dataset in the data info collection.</param>
        /// <param name="doeval">When true, parameter expressions are evaluated through the evaluator.</param>
        protected void UpdateParamsAfterOpen(int index, bool doeval)
        {
            int i, aindex;
            Param aparam;
            string paramname;
            for (i = 0; i < Params.Count; i++)
            {
                aparam = Params[i];
                aindex = aparam.Datasets.IndexOf(DataInfo[index].Alias);
                if (aindex >= 0)
                    if (aparam.ParamType == ParamType.ExpreA)
                    {
                        paramname = aparam.Alias;
                        if (aparam.Value.VarType != VariantType.Null)
                        {
                            if (doeval)
                            {
                                Evaluator.EvaluateText("M." + paramname + ":=(" + aparam.Value.AsString + ")");
                                aparam.LastValue = Evaluator.EvaluateText("M." + paramname);
                            }
                            else
                            {
                                aparam.LastValue = Evaluator.EvaluateText(aparam.Value.AsString);
                            }
                        }
                    }
            }
        }
        /// <summary>
        /// Prepares the before open parameters for every dataset without evaluating expressions.
        /// </summary>
        protected void PrepareParamsBeforeOpen()
        {
            for (int i = 0; i < DataInfo.Count; i++)
                UpdateParamsBeforeOpen(i, false);
        }
        /// <summary>
        /// Prepares the after open parameters for every dataset and evaluates parameters that
        /// are not bound to any dataset.
        /// </summary>
        protected void PrepareParamsAfterOpen()
        {
            for (int i = 0; i < DataInfo.Count; i++)
                UpdateParamsAfterOpen(i, false);
            foreach (Param aparam in this.Params)
            {
                if (aparam.ParamType == ParamType.ExpreA)
                {
                    if (aparam.Datasets.Count == 0)
                    {
                        string paramname = aparam.Alias;
                        if (aparam.Value.VarType != VariantType.Null)
                        {
                            //if (doeval)
                            {
                                Evaluator.EvaluateText("M." + paramname + ":=(" + aparam.Value.AsString + ")");
                                aparam.LastValue = Evaluator.EvaluateText("M." + paramname);
                            }
                            //else
                            //{
                            //    aparam.LastValue = Evaluator.EvaluateText(aparam.Value.AsString);
                            //}
                        }
                    }
                }
            }
        }
        /// <summary>
        /// When PrintOnlyIfDataAvailable is set, aborts the report if none of the subreport
        /// datasets contain rows, throwing a no data to print exception.
        /// </summary>
        protected void CheckIfDataAvailable()
        {
            if (!PrintOnlyIfDataAvailable)
                return;
            bool dataavail = false;
            for (int i = 0; i < SubReports.Count; i++)
            {
                if (SubReports[i].Alias.Length > 0)
                {
                    int index = DataInfo.IndexOf(SubReports[i].Alias);
                    if (index >= 0)
                    {
                        DataInfo dinfo = DataInfo[index];
                        if (dinfo.Data.Active)
                        {
                            if (!dinfo.Data.Eof)
                            {
                                dataavail = true;
                                break;
                            }
                        }
                    }
                }
            }
            if (!dataavail)
            {
                AbortingThread = true;
                MetaFile.Empty = true;
                throw new NoDataToPrintException(Translator.TranslateStr(799));
            }

        }
        /// <summary>
        /// Disconnects every dataset and database connection used by the report.
        /// </summary>
        protected void DeActivateDatasets()
        {
            int i;
            for (i = 0; i < DataInfo.Count; i++)
            {
                DataInfo[i].DisConnect();
                DataInfo[i].DisConnectMem();
            }
            for (i = 0; i < DatabaseInfo.Count; i++)
            {
                DatabaseInfo[i].DisConnect();
            }
        }
        /// <summary>
        /// Determines whether the given subreport must be executed according to the
        /// ExecuteSubReportIndexes filter.
        /// </summary>
        /// <param name="nsubreport">Subreport to test.</param>
        /// <returns>True if the subreport must be executed.</returns>
        public bool SubreportMustBeExecuted(SubReport nsubreport)
        {
            if (ExecuteSubReportIndexes == null)
            {
                return true;
            }
            if (ExecuteSubReportIndexes.Count == 0)
            {
                return true;
            }
            foreach (int index in ExecuteSubReportIndexes)
            {
                if (index == SubReports.IndexOf(nsubreport))
                {
                    return true;
                }
            }
            return false;
        }
        /// <summary>
        /// Names of the data readers that have been used during the current report execution.
        /// </summary>
        public SortedList<string, string> UsedDataReaders = new SortedList<string, string>();
        /// <summary>
        /// Opens the datasets that must be active on report start, honoring the subreport
        /// execution filter, and validates that every subreport alias resolves to a dataset.
        /// </summary>
        protected void ActivateDatasets()
        {
            UsedDataReaders.Clear();

            try
            {
                int i;
                string alias;
                for (i = 0; i < DataInfo.Count; i++)
                {
                    DataInfo[i].SQLOverride = "";
                }
                for (i = 0; i < DataInfo.Count; i++)
                {
                    DataInfo dinfo = DataInfo[i];
                    dinfo.SQLOverride = "";
                    if (dinfo.OpenOnStart)
                    {
                        bool openDataset = true;
                        // Open only if the asociated subreport must be executed
                        if (ExecuteSubReportIndexes != null && ExecuteSubReportIndexes.Count > 0)
                        {
                            openDataset = false;
                            foreach (SubReport subrep in SubReports)
                            {
                                if (subrep.Alias == dinfo.Alias)
                                {
                                    if (SubreportMustBeExecuted(subrep))
                                    {
                                        openDataset = true;
                                    }
                                }
                            }
                        }
                        if (dinfo.DataReader == null && openDataset)
                        {
                            NotifyOpening(dinfo.Alias);
                            UpdateParamsBeforeOpen(i, true);
                            dinfo.Connect();
                        }
                    }
                }
                for (i = 0; i < SubReports.Count; i++)
                {
                    alias = SubReports[i].Alias;
                    if (SubreportMustBeExecuted(SubReports[i]))
                    {
                        if (alias.Length > 0)
                        {
                            int index = DataInfo.IndexOf(alias);
                            if (index < 0)
                                throw new NamedException("Data alias not found:" + alias, alias);
                        }
                    }
                }
            }
            catch
            {
                DeActivateDatasets();
                throw;
            }
        }
        /// <summary>
        /// Resets the report to a single empty subreport.
        /// </summary>
        public void CreateNew()
        {
            SubReports.Clear();
            AddSubReport();
        }
        /// <summary>
        /// Creates a new subreport with a detail section, adds it to the report and returns it.
        /// </summary>
        /// <returns>The newly created subreport.</returns>
        public SubReport AddSubReport()
        {
            SubReport subrep = new SubReport();
            subrep.Report = this;
            GenerateNewName(subrep);
            subrep.AddDetail();
            SubReports.Add(subrep);
            return subrep;
        }
        /// <summary>
        /// Removes a subreport together with its sections and disposes it.
        /// </summary>
        /// <param name="sub">Subreport to delete.</param>
        public void DeleteSubReport(SubReport sub)
        {
            UnlinkSubReport(sub, 0);
            SubReports.Remove(sub);

            // DeleteSection removes the section from the list: counting up skipped every other one
            while (sub.Sections.Count > 0)
                sub.DeleteSection(sub.Sections[0]);
            DeleteComponent(sub);
            sub.Dispose();
        }
        /// <summary>
        /// Generates the next page of the report. Returns true when the report has finished.
        /// </summary>
        /// <returns>True if there are no more pages to generate.</returns>
        abstract public bool PrintNextPage();


        /// <summary>
        /// Starts report printing on the given driver, clearing total page information unless
        /// the report is being composed.
        /// </summary>
        /// <param name="driver">Print driver that will receive the report.</param>
        virtual public void BeginPrint(PrintOut driver)
        {
            if (!FCompose)
            {
                FTotalPages.Clear();
            }
        }
        /// <summary>
        /// Applies the given page size details to a metafile page and, when required, queries
        /// the driver for the effective page dimensions.
        /// </summary>
        /// <param name="MetaFilepage">Metafile page whose size is being updated.</param>
        /// <param name="detail">Page size details to apply.</param>
        public void DoUpdatePageSize(MetaPage MetaFilepage, PageSizeDetail detail)
        {
            Point apagesize;
            // Sets page orientation and size
            MetaFilepage.PageDetail = new PageSizeDetail();
            MetaFilepage.PageDetail.PaperSource = detail.PaperSource;
            MetaFilepage.PageDetail.Duplex = detail.Duplex;
            MetaFilepage.PageDetail.ForcePaperName = detail.ForcePaperName;

            MetaFilepage.PageDetail.PhysicWidth = detail.PhysicWidth;
            MetaFilepage.PageDetail.PhysicHeight = detail.PhysicHeight;
            MetaFilepage.Orientation = CurrentOrientation;
            MetaFilepage.PageDetail.Index = detail.Index;
            MetaFilepage.PageDetail.Custom = detail.Custom;
            if (detail.Custom)
            {
                MetaFilepage.PageDetail.CustomWidth = detail.CustomWidth;
                MetaFilepage.PageDetail.CustomHeight = detail.CustomHeight;
            }
            if (!UpdatePageSize)
            {
                return;
            }
            MetaFilepage.UpdatedPageSize = true;
            // Sets and gets page size from the driver
            FDriver.SetOrientation(CurrentOrientation);
            if (PageSize != PageSizeType.Default)
            {
                apagesize = FDriver.SetPageSize(MetaFilepage.PageDetail);
            }
            else
            {
                int pageIndex;
                apagesize = FDriver.GetPageSize(out pageIndex);
                PageSizeIndex = pageIndex;
            }
            InternalPageWidth = apagesize.X;
            pagespacex = InternalPageWidth;
            InternalPageHeight = apagesize.Y;
        }

        class IdenSetLanguage : IdenFunctionReport
        {
            public IdenSetLanguage(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(1);
                Name = "SETLANGUAGE";
                FModel = "function SetLanguage(newlang:integer):integer";
            }
            protected override Variant GetValue()
            {
                Variant aresult = new Variant();
                if (!Params[0].IsInteger())
                {
                    throw new NamedException(Translator.TranslateStr(438), "SETLANGUAGE");
                }
                int avalue = Params[0];
                Report.NewLanguage(avalue);

                return aresult;
            }
        }
        abstract class IdenFunctionReport : IdenFunction
        {
            public BaseReport Report;
            public IdenFunctionReport(Evaluator eval, BaseReport rp)
                : base(eval)
            {
                Report = rp;
            }
        }
        class IdenEof : IdenFunctionReport
        {
            public IdenEof(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(1);
                Name = "EOF";
                FModel = "function Eof(alias:string):Boolean";
            }
            override protected Variant GetValue()
            {
                if (Params[0].VarType != VariantType.String)
                {
                    throw new NamedException(Translator.TranslateStr(438), Name);
                }
                bool aresult = true;
                string aliasname = Params[0];
                aliasname = aliasname.ToUpper();
                int index = Report.DataInfo.IndexOf(aliasname);
                if (index < 0)
                {
                    throw new NamedException(Translator.TranslateStr(283) + ":" + aliasname,
                        Name);
                }
                if (Report.DataInfo[index].Data.Active)
                    aresult = Report.DataInfo[index].Data.Eof;
                return aresult;
            }
        }
        class IdenReportVar : IdenFunctionReport
        {
            public string varname;
            public IdenReportVar(Evaluator eval, BaseReport rp, string aname)
                : base(eval, rp)
            {
                varname = aname;
            }
            override protected Variant GetValue()
            {
                Variant aresult = new Variant();
                switch (varname)
                {
                    case "PAGE":
                    case "PAGINA":
                        aresult = Report.PageNum + 1;
                        break;
                    case "PAGENUM":
                    case "NUMPAGINA":
                        aresult = Report.PageNumGroup + 1;
                        break;
                    case "FREE_SPACE_TWIPS":
                        aresult = Report.FreeSpace;
                        break;
                    case "CURRENTPOSX":
                        aresult = Report.pageposx;
                        break;
                    case "CURRENTPOSY":
                        aresult = Report.pageposy;
                        break;
                    case "FREE_SPACE_CMS":
                        aresult = Twips.TwipsToCms(Report.FreeSpace);
                        break;
                    case "FREE_SPACE_INCH":
                        aresult = Twips.TwipsToInch(Report.FreeSpace);
                        break;
                    case "CURRENTGROUP":
                        SubReport subrep;
                        if (Report.CurrentSubReportIndex >= Report.SubReports.Count)
                            subrep = Report.SubReports[Report.CurrentSubReportIndex - 1];
                        else
                            subrep = Report.SubReports[Report.CurrentSubReportIndex];
                        aresult = Twips.TwipsToInch(Report.FreeSpace);
                        if (subrep.LastRecord)
                            aresult = subrep.GroupCount;
                        else
                            aresult = subrep.CurrentGroupIndex;
                        break;
                    case "FIRSTSECTION":
                        aresult = !Report.PrintedSomething;
                        break;
                    case "PAGEWIDTH":
                        aresult = Report.InternalPageWidth;
                        break;
                    case "PAGEHEIGHT":
                        aresult = Report.InternalPageHeight;
                        break;
                    case "LANGUAGE":
                        aresult = Report.Language;
                        break;
                }
                return aresult;
            }

        }
        class IdenOrientationOp : IdenFunctionReport
        {
            public IdenOrientationOp(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(1);
                Name = "SETPAGEORIENTATION";
                FModel = "function SetPageOrientation(orientation:integer):integer";
            }
            protected override Variant GetValue()
            {
                Variant aresult = new Variant();
                if (!Params[0].IsInteger())
                {
                    throw new NamedException(Translator.TranslateStr(438), "SETPAGEORIENTATION");
                }
                int avalue = Params[0];
                Report.OrientationOp(avalue);
                PageSizeDetail pageDetail = Report.MetaFile.Pages[Report.MetaFile.Pages.CurrentCount - 1].PageDetail;
                Report.DoUpdatePageSize(Report.MetaFile.Pages[Report.MetaFile.Pages.CurrentCount - 1], pageDetail);

                return aresult;
            }
        }
        class IdenGraphicOp : IdenFunctionReport
        {
            public IdenGraphicOp(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(10);
                Name = "GRAPHICOP";
                FModel = "function GraphicOp(Top,Left,Width,Height:integer;\n" +
                    "DrawStyle:integer;BrushStyle:integer;BrushColor:integer;\n" +
                    "PenStyle:integer;PenWidth:integer; PenColor:integer):Boolean'";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < 4; i++)
                {
                    if (!Params[i].IsNumber())
                        throw new NamedException(Translator.TranslateStr(438), Name);
                }
                for (int i = 4; i < ParamCount; i++)
                {
                    if (!Params[i].IsInteger())
                        throw new NamedException(Translator.TranslateStr(438), Name);
                }
                return Report.GraphicOp(System.Convert.ToInt32((double)Params[0]), System.Convert.ToInt32((double)Params[1]),
                    System.Convert.ToInt32((double)Params[2]), System.Convert.ToInt32((double)Params[3]), (int)Params[4], (int)Params[5],
                    (int)Params[6], (int)Params[7], (int)Params[8], (int)Params[9]);
            }
        }
        class IdenGraphicClear : IdenFunctionReport
        {
            public IdenGraphicClear(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(1);
                Name = "GRAPHICCLEAR";
                FModel = "function GraphicClear(gr:string):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicClear(Params[0].ToString());
            }
        }
        class IdenGraphicNew : IdenFunctionReport
        {
            public IdenGraphicNew(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(5);
                Name = "GRAPHICNEW";
                FModel = "function GraphicClear(gr:string;newvalue:double;changeserie:boolean;valuecaption:string;seriecaption:string):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[1].IsNumber())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[2].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[3].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[4].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicNew(Params[0].ToString(), Params[1].AsDouble,
                    (bool)Params[2], Params[3].ToString(), Params[4].ToString());
            }
        }

        /*
         * 
         * constructor TIdenGraphicBounds.Create(AOwner:TComponent);
begin
 inherited Create(AOwner);
 FParamcount:=8;
 IdenName:='GraphicBounds';
 Help:=SRpGraphicBounds;
 model:='function '+'GraphicBounds'+'(Gr:string; autol,autoh:boolean; low,high:double;log:boolean; logbase:double; inverted:boolean):Boolean';
 aParams:=SRPPgraphicBounds;
end;


function TIdenGraphicBounds.GeTRpValue:TRpValue;
var
 iden:TRpIdentifier;
begin
 if Not VarIsString(Params[0]) then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Vartype(Params[1])<>varBoolean then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Vartype(Params[2])<>varBoolean then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Not VarIsNumber(Params[3]) then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Not VarIsNumber(Params[4]) then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Vartype(Params[5])<>varBoolean then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Not (VarIsNumber(Params[6])) then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 if Vartype(Params[7])<>varBoolean then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName);
 // Buscamos el identificador
 iden:=(evaluator As TRpEvaluator).SearchIdentifier(String(Params[0]));
 if iden=nil then
 begin
   Raise TRpNamedException.Create(SRpIdentifierexpected,
         IdenName+'-'+Params[0]);
 end;
 if Not (iden is TVariableGrap) then
   Raise TRpNamedException.Create(SRpEvalType,
         IdenName+'-'+Params[0]);

 Result:=True;
 (iden As TVariableGrap).OnBounds(Boolean(Params[1]),Boolean(Params[2]),
  double(Params[3]),double(Params[4]),Boolean(Params[5]),double(Params[6]),  Boolean(Params[7]));
end;

         * 
         */

        class IdenGraphicBounds : IdenFunctionReport
        {
            public IdenGraphicBounds(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(8);
                Name = "GRAPHICBOUNDS";
                FModel = "function (Gr:string; autol,autoh:boolean; low,high:double;log:boolean; logbase:double; inverted:boolean):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[1].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[2].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[3].IsNumber())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[4].IsNumber())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[5].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[6].IsNumber())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[7].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicBounds(Params[0].ToString(), (bool)Params[1],
                    (bool)Params[2], Params[3].AsDouble, Params[4].AsDouble, (bool)Params[5],
                    Params[6].AsDouble, (bool)Params[7]);
            }
        }
        class IdenGraphicNewXY : IdenFunctionReport
        {
            public IdenGraphicNewXY(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(6);
                Name = "GRAPHICNEWXY";
                FModel = "function GraphicClear(gr:string;xvalue,yvalue:double;changeserie:boolean;valuecaption:string;seriecaption:string):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[1].IsNumber())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[2].IsNumber())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[3].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[4].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[5].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicNewXY(Params[0].ToString(), Params[1].AsDouble,
                    Params[2].AsDouble, (bool)Params[3], Params[4].ToString(), Params[5].ToString());
            }
        }
        class IdenGraphicNewFunction : IdenFunctionReport
        {
            public IdenGraphicNewFunction(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(4);
                Name = "GRAPHICNEWFUNCTION";
                FModel = "function GraphicnewFunction(gr:string;functionName.string;functionParams:string;seriecaption:string):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[1].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[2].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[3].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicNewFunction(Params[0].ToString(), Params[1].ToString(),
                    Params[2].ToString(), Params[3].ToString());
            }
        }
        class IdenGraphicColor : IdenFunctionReport
        {
            public IdenGraphicColor(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(2);
                Name = "GRAPHICCOLOR";
                FModel = "function GraphicColor(gr:string;Color:integer):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[1].IsInteger())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicColor(Params[0].ToString(), Params[1].AsInteger);
            }
        }
        class IdenGraphicSerieColor : IdenFunctionReport
        {
            public IdenGraphicSerieColor(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(2);
                Name = "GRAPHICSERIECOLOR";
                FModel = "function GraphicSerieColor(gr:string;Color:integer):Boolean";
            }
            protected override Variant GetValue()
            {
                if (!Params[0].IsString())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                if (!Params[1].IsInteger())
                    throw new NamedException(Translator.TranslateStr(438), Name);
                return Report.GraphicSerieColor(Params[0].ToString(), Params[1].AsInteger);
            }
        }
        class IdenImageOp : IdenFunctionReport
        {
            public IdenImageOp(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(8);
                Name = "IMAGEOP";
                FModel = "function ImageOp(Top,Left,Width,Height:integer;\n" +
                    "DrawStyle,PixelsPerinch:integer;PreviewOnly:Boolean;\n" +
                    "Image:String):Boolean";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < 4; i++)
                {
                    if (!Params[i].IsNumber())
                        throw new NamedException(Translator.TranslateStr(438), "IMAGEOP");
                }
                for (int i = 4; i < 6; i++)
                {
                    if (!Params[i].IsInteger())
                        throw new NamedException(Translator.TranslateStr(438), "IMAGEOP");
                }
                if (!Params[6].IsBoolean())
                    throw new NamedException(Translator.TranslateStr(438), "IMAGEOP");
                if (!Params[7].IsString())
                    throw new NamedException(Translator.TranslateStr(438), "IMAGEOP");
                return Report.ImageOp((int)Params[0], (int)Params[1],
                    (int)Params[2], (int)Params[3], (int)Params[4], (int)Params[5],
                    (bool)Params[6], Params[7].AsString);
            }
        }
        class IdenTextOp : IdenFunctionReport
        {
            public IdenTextOp(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(19);
                Name = "TEXTOP";
                FModel = "function TextOp(Top,Left,Width,Height:integer;\n" +
                    "Text,LFontName,WFontName:WideString;\n" +
                    "FontSize,FontRotation,FontStyle,FontColor,Type1Font:integer;\n" +
                    "CutText:boolean;Alignment:integer;WordWrap,RightToLeft:Boolean;\n" +
                    "PrintStep,BackColor:integer;transparent:boolean)";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < ParamCount; i++)
                {
                    switch (i)
                    {
                        case 0:
                        case 1:
                        case 2:
                        case 3:
                            if (!Params[i].IsNumber())
                                throw new NamedException(Translator.TranslateStr(438), "TEXTOP");
                            break;
                        case 7:
                        case 8:
                        case 9:
                        case 10:
                        case 11:
                        case 13:
                        case 16:
                        case 17:
                            if (!Params[i].IsInteger())
                                throw new NamedException(Translator.TranslateStr(438), "TEXTOP");
                            break;
                        case 12:
                        case 14:
                        case 15:
                        case 18:
                            if (!Params[i].IsBoolean())
                                throw new NamedException(Translator.TranslateStr(438), "TEXTOP");
                            break;
                        case 4:
                        case 5:
                        case 6:
                            if (!Params[i].IsString())
                                throw new NamedException(Translator.TranslateStr(438), "TEXTOP");
                            break;
                    }
                }
                return Report.TextOp((int)Params[0], (int)Params[1],
                    (int)Params[2], (int)Params[3], Params[4].AsString, Params[5].AsString,
                    Params[6].AsString, (int)Params[7], (int)Params[8], (int)Params[9],
                    (int)Params[10], (PDFFontType)((int)Params[11]), (bool)Params[12],
                    (int)Params[13], (bool)Params[14], (bool)Params[15],
                    (PrintStepType)((int)Params[16]), (int)Params[17], (bool)Params[18]);
            }
        }
        class IdenBarcodeOp : IdenFunctionReport
        {
            public IdenBarcodeOp(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(12);
                Name = "BARCODEOP";
                FModel = "function BarcodeOp(Top,Left,Width,Height:integer;\n" +
                    "Expression,DisplayFormat:WideString;\n" +
                    "BarType,Modul:Integer; Ratio,Rotation:Currency;\n" +
                    "CalcChecksum:Boolean; BColor:Integer):Boolean";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < ParamCount; i++)
                {
                    switch (i)
                    {
                        case 0:
                        case 1:
                        case 2:
                        case 3:
                        case 8:
                        case 9:
                            if (!Params[i].IsNumber())
                                throw new NamedException(Translator.TranslateStr(438), "BARCODEOP");
                            break;
                        case 6:
                        case 7:
                        case 11:
                            if (!Params[i].IsInteger())
                                throw new NamedException(Translator.TranslateStr(438), "BARCODEOP");
                            break;
                        case 5:
                        case 4:
                            if (!Params[i].IsString())
                                throw new NamedException(Translator.TranslateStr(438), "BARCODEOP");
                            break;
                        case 10:
                            if (!Params[i].IsBoolean())
                                throw new NamedException(Translator.TranslateStr(438), "BARCODEOP");
                            break;
                    }
                }
                return Report.BarcodeOp((int)Params[0], (int)Params[1],
                    (int)Params[2], (int)Params[3], Params[4].AsString,
                    Params[5].AsString, (int)Params[6], (int)Params[7],
                    (double)Params[8], (double)Params[9], (bool)Params[10],
                    (int)Params[11]);
            }
        }
        class IdenPageOp : IdenFunctionReport
        {
            public IdenPageOp(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(7);
                Name = "SETPAGESOURCE";
                FModel = "function SetPageSource(QtIndex:integer;\n" +
                    "Custom:Boolean;CustomWidth,CustomHeight,PaperSource:integer;\n" +
                    "ForcePaperName:String;Duplex:integer):Boolean";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < ParamCount; i++)
                {
                    switch (i)
                    {
                        case 0:
                            if (!Params[i].IsNumber())
                                throw new NamedException(Translator.TranslateStr(438), "SETPAGESOURCE");
                            break;
                        case 2:
                        case 3:
                        case 4:
                        case 6:
                            if (!Params[i].IsInteger())
                                throw new NamedException(Translator.TranslateStr(438), "SETPAGESOURCE");
                            break;
                        case 5:
                            if (!Params[i].IsString())
                                throw new NamedException(Translator.TranslateStr(438), "SETPAGESOURCE");
                            break;
                        case 1:
                            if (!Params[i].IsBoolean())
                                throw new NamedException(Translator.TranslateStr(438), "SETPAGESOURCE");
                            break;
                    }
                }
                return Report.PageOp((int)Params[0], (bool)Params[1],
                    (int)Params[2], (int)Params[3], (int)Params[4],
                    Params[5].AsString, (int)Params[6]);
            }
        }
        class IdenParamInfo : IdenFunctionReport
        {
            public IdenParamInfo(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(2);
                Name = "PARAMLIST";
                FModel = "function ParamInfo(paramname:String;index:integer)";
            }
            protected override Variant GetValue()
            {
                Variant aresult = new Variant();
                if (!Params[1].IsInteger())
                {
                    throw new NamedException(Translator.TranslateStr(438), "PARAMLIST");
                }
                if (!Params[0].IsString())
                {
                    throw new NamedException(Translator.TranslateStr(438), "PARAMLIST");
                }
                int avalue = Params[1];
                aresult = Report.ParamInfoOp(Params[0].AsString, avalue);
                return aresult;
            }
        }
        class IdenTextHeight : IdenFunctionReport
        {
            public IdenTextHeight(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(8);
                Name = "TEXTHEIGHT";
                FModel = "function OnTextheight(Text,LFontName,WFontName:WideString;\n" +
                    "RectWidth,FontSize,FontStyle,Type1Font:integer;\n" +
                    "PrintStep:integer):integer";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < ParamCount; i++)
                {
                    switch (i)
                    {
                        case 3:
                        case 4:
                        case 5:
                        case 6:
                        case 7:
                            if (!Params[i].IsInteger())
                                throw new NamedException(Translator.TranslateStr(438), "TEXTHEIGHT");
                            break;
                        case 0:
                        case 1:
                        case 2:
                            if (!Params[i].IsString())
                                throw new NamedException(Translator.TranslateStr(438), "TEXTHEIGHT");
                            break;
                    }
                }
                return Report.TextHeightOp(Params[0].AsString, Params[1].AsString,
                    Params[2].AsString, (int)Params[3], (int)Params[4],
                    (int)Params[5], (int)Params[6], (int)Params[7]);
            }
        }
        class IdenReOpen : IdenFunctionReport
        {
            public IdenReOpen(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(2);
                Name = "REOPEN";
                FModel = "function ReOpen(dataset, sql:string):Boolean";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < ParamCount; i++)
                {
                    if (!Params[i].IsString())
                        throw new NamedException(Translator.TranslateStr(438), "TEXTHEIGHT");
                }
                return Report.ReOpenOp(Params[0].AsString, Params[1].AsString);
            }
        }
        class IdenGetValueFromSQL : IdenFunctionReport
        {
            public IdenGetValueFromSQL(Evaluator eval, BaseReport rp)
                : base(eval, rp)
            {
                SetParamCount(2);
                Name = "GETVALUEFROMSQL";
                FModel = "function GetValueFromSQL(connectionname, sql:string):Variant";
            }
            protected override Variant GetValue()
            {
                for (int i = 0; i < ParamCount; i++)
                {
                    if (!Params[i].IsString())
                        throw new NamedException(Translator.TranslateStr(438), "GETVALUEFROMSQL");
                }
                return Report.GetSQLValueOp(Params[0].AsString, Params[1].AsString);
            }
        }
        /// <summary>
        /// Registers report parameters, expression and chart identifiers and the built in
        /// report identifiers into the given evaluator.
        /// </summary>
        /// <param name="eval">Evaluator that receives the identifiers.</param>
        public void AddReportItemsToEvaluator(Evaluator eval)
        {
            int i;
            ReportItem acompo;
            for (i = 0; i < Params.Count; i++)
            {
                IdenVariableParam idenp = new IdenVariableParam(eval, Params[i]);
                eval.AddIden("M." + Params[i].Alias, idenp);
            }
            for (i = 0; i < Components.Count; i++)
            {
                acompo = Components[i];
                if (acompo is ExpressionItem)
                {
                    ExpressionItem eitem = (ExpressionItem)acompo;
                    if (eitem.Identifier.Length > 0)
                        eval.AddVariable(eitem.Identifier, eitem.IdenExpression);
                }
                else
                {
                    if (acompo is ChartItem)
                    {
                        ChartItem citem = (ChartItem)acompo;
                        if (citem.Identifier.Length > 0)
                            eval.AddVariable(citem.Identifier, citem.IdenChart);
                    }
                }
            }
            for (i = 0; i < EvalIdens.Count; i++)
            {
                string aname = EvalIdens.Keys[i];
                if (aname != "EOF")
                    eval.AddVariable(aname, EvalIdens[i]);
                else
                    eval.AddIden(aname, EvalIdens[i]);
            }

        }
        /// <summary>
        /// Evaluates every initial-expression parameter, turning it into a parameter of its
        /// result's type that holds the result: what a parameters form shows as the default. Call it
        /// before showing the parameters; <see cref="RestoreInitialValues"/> undoes it before saving.
        /// </summary>
        public void UpdateInitialValues()
        {
            InitEvaluator();
            AddReportItemsToEvaluator(Evaluator);
            foreach (Param p in Params)
                p.UpdateInitialValue();
        }

        /// <summary>
        /// Puts back the expression of every parameter that <see cref="UpdateInitialValues"/> evaluated,
        /// so a saved report keeps its initial expressions and not the values they gave.
        /// </summary>
        public void RestoreInitialValues()
        {
            foreach (Param p in Params)
                p.RestoreInitialValue();
        }

        /// <summary>
        /// Evaluates the validation expression of every parameter and returns the alias of the
        /// first parameter that fails validation, or an empty string when all are valid.
        /// </summary>
        /// <returns>Alias of the first invalid parameter, or an empty string if none fails.</returns>
        public string CheckParameters()
        {
            string aresult = "";
            InitEvaluator();
            AddReportItemsToEvaluator(Evaluator);
            // A validation reads the parameter as M.NAME, which is its LastValue. The values the user
            // just entered are in Value: copy them over first, as InitializeParams will before
            // printing, or the validation checks the previous run's values and never the new ones.
            // Expressions evaluated before opening (ExpreB) keep their last result, as in Delphi.
            foreach (Param p in Params)
            {
                p.UpdateInitialValue();
                if (p.ParamType != ParamType.ExpreB)
                    p.LastValue = p.ListValue;
            }
            foreach (Param p in Params)
            {
                string validation = p.Validation.Trim();
                string errormessage = p.ErrorMessage;
                if (validation.Length > 0)
                {
                    Variant evalresult = Evaluator.EvaluateText(validation);
                    if (!evalresult.IsNull)
                    {
                        if (evalresult.IsBoolean())
                        {
                            if (!evalresult)
                            {
                                aresult = p.Alias;
                                break;
                            }
                        }
                    }
                }
            }
            return aresult;
        }
        /// <summary>
        /// Create a new name for a report item
        /// </summary>
        /// <param name="ritem"></param>
        public void GenerateNewName(ReportItem ritem)
        {
            string newName = FindNewName(ritem);
            ritem.Name = newName;
        }
        /// <summary>
        /// Ensures all components have valid names. Generates names for components without one.
        /// Call this after loading a report template to ensure undo/redo works correctly.
        /// This is needed because in older versions, DataInfo, DatabaseInfo and Param did not have names.
        /// </summary>
        public void EnsureComponentNames()
        {
            // Ensure DatabaseInfo have names
            foreach (var dbInfo in DatabaseInfo)
            {
                if (string.IsNullOrEmpty(dbInfo.Name))
                {
                    GenerateNewName(dbInfo);
                }
            }

            // Ensure DataInfo have names
            foreach (var dataInfo in DataInfo)
            {
                if (string.IsNullOrEmpty(dataInfo.Name))
                {
                    GenerateNewName(dataInfo);
                }
            }

            // Ensure Params have names
            for (int i = 0; i < Params.Count; i++)
            {
                if (string.IsNullOrEmpty(Params[i].Name))
                {
                    GenerateNewName(Params[i]);
                }
            }

            // Ensure SubReports and their components have names
            foreach (var subReport in SubReports)
            {
                if (string.IsNullOrEmpty(subReport.Name))
                {
                    GenerateNewName(subReport);
                }

                foreach (var section in subReport.Sections)
                {
                    if (string.IsNullOrEmpty(section.Name))
                    {
                        GenerateNewName(section);
                    }

                    foreach (var component in section.Components)
                    {
                        if (string.IsNullOrEmpty(component.Name))
                        {
                            GenerateNewName(component);
                        }
                    }
                }
            }
        }
        /// <summary>
        /// Find  new name for a report item
        /// </summary>
        /// <param name="ritem"></param>
        public string FindNewName(ReportItem ritem)
        {
            string clname = ritem.ClassName;
            int i = 1;
            string nname = clname + i.ToString();
            while (Components.IndexOfKey(nname) >= 0)
            {
                i++;
                nname = clname + i.ToString();
            }
            return nname;
        }
        /// <summary>
        /// Obtain a list of available identifiers that can be used in a expression
        /// inside Evaluator class
        /// </summary>
        /// <returns></returns>
        public Strings GetReportVariables()
        {
            Strings aresult = new Strings();

            int i;
            ReportItem acompo;
            for (i = 0; i < Params.Count; i++)
            {
                aresult.Add("M." + Params[i].Alias);
            }
            for (i = 0; i < Components.Count; i++)
            {
                acompo = Components[i];
                if (acompo is ExpressionItem)
                {
                    ExpressionItem eitem = (ExpressionItem)acompo;
                    if (eitem.Identifier.Length > 0)
                        aresult.Add("M." + eitem.Identifier.ToUpper());
                }
                else
                {
                    if (acompo is ChartItem)
                    {
                        ChartItem citem = (ChartItem)acompo;
                        if (citem.Identifier.Length > 0)
                            aresult.Add("M." + citem.Identifier.ToUpper());
                    }
                }
            }
            for (i = 0; i < EvalIdens.Count; i++)
            {
                string aname = EvalIdens.Keys[i];
                if (aname != "EOF")
                    aresult.Add(aname);
                else
                    aresult.Add(aname);
            }
            return aresult;
        }
        /// <summary>
        /// Releases the metafile owned by the report.
        /// </summary>
        public override void Dispose()
        {
            if (MetaFile != null)
            {
                MetaFile.Dispose();
                MetaFile = null;
            }
        }
        /// <summary>
        /// Creates a new report item instance matching the given report class name.
        /// </summary>
        /// <param name="className">Report class name, for example TRPLABEL or TRPSHAPE.</param>
        /// <returns>A new report item of the requested class.</returns>
        public static ReportItem NewComponentByClassName(string className)
        {
            ReportItem newItem = null;

            switch (className)
            {
                case "TRPLABEL":
                    var label = new LabelItem();
                    label.AllStrings = new Strings();
                    newItem = label;
                    break;

                case "TRPEXPRESSION":
                    var expre = new ExpressionItem();
                    newItem = expre;
                    break;

                case "TRPSHAPE":
                    var shape = new ShapeItem();
                    newItem = shape;
                    break;

                case "TRPIMAGE":
                    var image = new ImageItem();
                    newItem = image;
                    break;

                case "TRPBARCODE":
                    var barcode = new BarcodeItem();
                    newItem = barcode;
                    break;

                case "TRPCHART":
                    var chart = new ChartItem();
                    newItem = chart;
                    break;

                case "TRPSECTION":
                    var section = new Section();
                    newItem = section;
                    break;

                case "TRPSUBREPORT":
                    var subreport = new SubReport();
                    newItem = subreport;
                    break;

                case "TRPPARAM":
                    var param = new Param();
                    newItem = param;
                    break;

                case "TRPDATAINFOITEM":
                    var dataInfo = new DataInfo();
                    newItem = dataInfo;
                    break;

                case "TRPDATABASEINFOITEM":
                    var databaseInfo = new DatabaseInfo();
                    newItem = databaseInfo;
                    break;

                default:
                    throw new Exception("Class not found: " + className);
            }

            return newItem;
        }
        /// <summary>
        /// Deletes a report item, dispatching to the specific delete method for its class and
        /// recording the operation in the given undo group.
        /// </summary>
        /// <param name="item">Report item to delete.</param>
        /// <param name="groupId">Undo group identifier, or zero to skip undo tracking.</param>
        public void DeleteItem(ReportItem item, int groupId)
        {
            switch (item.ClassName)
            {
                case "TRPDATAINFOITEM":
                    DeleteDataInfo((DataInfo)item, groupId);
                    break;

                case "TRPDATABASEINFOITEM":
                    DeleteDatabaseInfo((DatabaseInfo)item, groupId);
                    break;

                case "TRPSECTION":
                    var section = (Section)item;
                    if (section.SectionType == SectionType.Detail)
                    {
                        var subreport = GetParentSubReport(section);
                        if (subreport.DetailCount == 1)
                            return;
                    }
                    DeleteSection(section, groupId);
                    break;

                case "TRPPARAM":
                    DeleteParam((Param)item, groupId);
                    break;

                case "TRPSUBREPORT":
                    if (SubReports.Count <= 1)
                        return;
                    DeleteSubreport((SubReport)item, groupId);
                    break;

                default:
                    var printPosItem = (PrintPosItem)item;
                    var parentSec = GetParentSection(printPosItem);
                    int index = parentSec.Components.IndexOf(printPosItem);
                    DeleteComponentPrintPosItem(parentSec, printPosItem, index, groupId);
                    break;
            }
        }
        /// <summary>
        /// Returns the section that contains the given print position item.
        /// </summary>
        /// <param name="item">Item whose parent section is requested.</param>
        /// <returns>The section that owns the item.</returns>
        public Section GetParentSection(PrintPosItem item)
        {
            foreach (SubReport subreport in SubReports)
            {
                foreach (Section section in subreport.Sections)
                {
                    foreach (PrintPosItem sectionItem in section.Components)
                    {
                        if (sectionItem == item)
                        {
                            return section;
                        }
                    }
                }
            }
            throw new Exception("Component " + item.Name + " not found in report");
        }
        /// <summary>
        /// Returns the subreport that contains the given section.
        /// </summary>
        /// <param name="section">Section whose parent subreport is requested.</param>
        /// <returns>The subreport that owns the section.</returns>
        public SubReport GetParentSubReport(Section section)
        {
            foreach (SubReport subreport in SubReports)
            {
                foreach (Section sectionItem in subreport.Sections)
                {
                    if (sectionItem == section)
                    {
                        return subreport;
                    }
                }
            }
            throw new Exception("Section " + section.Name + " not found in report");
        }

        /// <summary>
        /// Removes a print position item from a section, recording its properties in the given
        /// undo group before deleting it.
        /// </summary>
        /// <param name="section">Section that contains the item.</param>
        /// <param name="compo">Print position item to delete.</param>
        /// <param name="index">Index of the item within the section components.</param>
        /// <param name="groupId">Undo group identifier, or zero to skip undo tracking.</param>
        public void DeleteComponentPrintPosItem(Section section, PrintPosItem compo, int index, int groupId)
        {
            if (groupId != 0)
            {
                // The real index: undo inserts the component back at its position (z-order)
                var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                {
                    ParentName = section.Name,
                    ComponentClass = compo.ClassName,
                    ComponentName = compo.Name,
                    OldItemIndex = index
                };

                AddPrintPosItemProperties(compo, op);
                switch (compo.ClassName)
                {
                    case "TRPEXPRESSION":
                        AddPrintItemTextProperties((PrintItemText)compo, op);
                        AddExpressionProperties((ExpressionItem)compo, op);
                        break;
                    case "TRPLABEL":
                        AddPrintItemTextProperties((PrintItemText)compo, op);
                        AddLabelProperties((LabelItem)compo, op);
                        break;
                    case "TRPSHAPE":
                        AddShapeProperties((ShapeItem)compo, op);
                        break;
                    case "TRPIMAGE":
                        AddImageProperties((ImageItem)compo, op);
                        break;
                    case "TRPCHART":
                        AddPrintItemTextProperties((PrintItemText)compo, op);
                        AddChartProperties((ChartItem)compo, op);
                        break;
                    case "TRPBARCODE":
                        AddBarcodeProperties((BarcodeItem)compo, op);
                        break;
                }
                UndoCue?.AddOperation(op, this);
            }
            DeleteComponent(compo);
            section.Components.RemoveAt(index);
        }

        private void DeleteSection(Section section, int groupId)
        {
            var subreport = GetParentSubReport(section);
            if (subreport == null)
                return;

            switch (section.SectionType)
            {
                case SectionType.Detail:
                case SectionType.PageFooter:
                case SectionType.PageHeader:
                    DeleteComponents(section, groupId);
                    int index = subreport.Sections.IndexOf(section);
                    if (index >= 0)
                    {
                        UnlinkSection(section);
                        DeleteComponent(section);
                        if (groupId != 0)
                        {
                            var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                            {
                                ComponentName = section.Name,
                                ParentName = subreport.Name,
                                ComponentClass = section.ClassName,
                                OldItemIndex = index
                            };
                            AddCommonSectionProperties(section, op);
                            UndoCue?.AddOperation(op, this);
                        }
                        subreport.Sections.RemoveAt(index);
                    }
                    break;

                case SectionType.GroupFooter:
                case SectionType.GroupHeader:
                    string groupName = section.GroupName;
                    var secToDelete = new List<Section>();
                    foreach (var sec in subreport.Sections)
                    {
                        if (sec.GroupName == groupName &&
                           (sec.SectionType == SectionType.GroupFooter || sec.SectionType == SectionType.GroupHeader))
                        {
                            secToDelete.Add(sec);
                        }
                    }
                    foreach (var sec in secToDelete)
                    {
                        DeleteComponents(sec, groupId);
                    }
                    foreach (var sec in secToDelete)
                    {
                        int idx = subreport.Sections.IndexOf(sec);
                        if (idx >= 0)
                        {
                            if (groupId != 0)
                            {
                                var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                                {
                                    ComponentName = sec.Name,
                                    ParentName = subreport.Name,
                                    ComponentClass = sec.ClassName,
                                    OldItemIndex = idx
                                };
                                AddCommonSectionProperties(sec, op);
                                UndoCue?.AddOperation(op, this);
                            }
                            UnlinkSection(sec);
                            DeleteComponent(sec);
                            subreport.Sections.RemoveAt(idx);
                        }
                    }
                    break;
            }
        }
        /// <summary>
        /// Removes every print position item from the given section.
        /// </summary>
        /// <param name="section">Section to empty.</param>
        /// <param name="groupId">Undo group identifier, or zero to skip undo tracking.</param>
        public void DeleteComponents(Section section, int groupId)
        {
            while (section.Components.Count > 0)
            {
                var compo = section.Components[0];
                DeleteComponentPrintPosItem(section, compo, 0, groupId);
            }
        }

        // The names of the subreports are compared without letter case: the reader leaves the name a section
        // has of its child in upper case, and the one of the subreport as it is written
        private static bool SameName(string name, string other)
        {
            return !string.IsNullOrEmpty(name) && string.Equals(name, other, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Prints(Section section, SubReport child)
        {
            return (section.ChildSubReport == child) || SameName(section.ChildSubReportName, child.Name);
        }

        private SubReport FindSubReport(string name)
        {
            foreach (SubReport subreport in SubReports)
            {
                if (SameName(name, subreport.Name))
                    return subreport;
            }
            return null;
        }

        // The parent of a child subreport: the section that prints it, of the ones that stay. Without any it is
        // a main subreport
        private void SetParent(SubReport child, Predicate<Section> stays)
        {
            foreach (SubReport subreport in SubReports)
            {
                foreach (Section section in subreport.Sections)
                {
                    if (stays(section) && Prints(section, child))
                    {
                        child.ParentSubReport = subreport;
                        child.ParentSection = section;
                        child.ParentSub = subreport.Name.ToUpper();
                        child.ParentSec = section.Name.ToUpper();
                        return;
                    }
                }
            }
            child.ParentSubReport = null;
            child.ParentSection = null;
            child.ParentSub = "";
            child.ParentSec = "";
        }

        /// <summary>
        /// Removes the links with a subreport that is going to be deleted: the sections that print it do not
        /// print any subreport, and the ones it prints become main subreports (unless another section prints
        /// them). A report saved with a link to a deleted subreport does not open.
        /// </summary>
        /// <param name="subreport">The subreport, still in the report.</param>
        /// <param name="groupId">Undo group identifier, or zero to skip undo tracking.</param>
        public void UnlinkSubReport(SubReport subreport, int groupId)
        {
            foreach (SubReport subrep in SubReports)
            {
                foreach (Section section in subrep.Sections)
                {
                    if (!Prints(section, subreport))
                        continue;
                    if (groupId != 0)
                    {
                        string name = section.ChildSubReportName.Length > 0 ? section.ChildSubReportName : subreport.Name.ToUpper();
                        // Without the section's name undo can not find it ("Item not found")
                        var operation = new ChangeObjectOperation(OperationType.Modify, groupId)
                        {
                            ComponentName = section.Name,
                            ComponentClass = section.ClassName
                        };
                        operation.AddProperty("childSubreportName", PropertyType.String, name, "");
                        UndoCue?.AddOperation(operation, this);
                    }
                    section.ChildSubReportName = "";
                    section.ChildSubReport = null;
                }
            }
            foreach (SubReport child in SubReports)
            {
                if ((child.ParentSubReport == subreport) || SameName(child.ParentSub, subreport.Name)
                    || ((child.ParentSection != null) && subreport.Sections.Contains(child.ParentSection)))
                    SetParent(child, section => !subreport.Sections.Contains(section));
            }
        }

        /// <summary>
        /// Removes the links with a section that is going to be deleted: the subreport it prints becomes a main one,
        /// unless another section prints it.
        /// </summary>
        /// <param name="section">The section, still in its subreport.</param>
        public void UnlinkSection(Section section)
        {
            foreach (SubReport child in SubReports)
            {
                if ((child.ParentSection == section) || SameName(child.ParentSec, section.Name))
                    SetParent(child, other => other != section);
            }
        }

        /// <summary>Removes a section with its items, and only that one, without undo tracking.</summary>
        internal void RemoveSection(Section section)
        {
            SubReport subreport = GetParentSubReport(section);
            DeleteComponents(section, 0);
            UnlinkSection(section);
            DeleteComponent(section);
            subreport.Sections.Remove(section);
        }

        /// <summary>The name of the child subreport each section has, for <see cref="RelinkSubReports"/>.</summary>
        internal Dictionary<Section, string> ChildSubReportNames()
        {
            var names = new Dictionary<Section, string>();
            foreach (SubReport subreport in SubReports)
            {
                foreach (Section section in subreport.Sections)
                    names[section] = section.ChildSubReportName;
            }
            return names;
        }

        /// <summary>
        /// After an undo or a redo, that change the names and create the subreports and the sections again: links each
        /// section to the subreport it prints and each child to its parent, with the objects that are in the report. A
        /// section without a name prints none.
        /// </summary>
        /// <param name="before">The names before the operations (<see cref="ChildSubReportNames"/>): a section they
        /// did not change keeps its subreport, whose name may be another one now.</param>
        internal void RelinkSubReports(Dictionary<Section, string> before)
        {
            var children = new List<SubReport>();
            foreach (SubReport subreport in SubReports)
            {
                foreach (Section section in subreport.Sections)
                {
                    SubReport child = section.ChildSubReport;
                    if (child != null)
                        children.Add(child);
                    string name;
                    if ((child != null) && SubReports.Contains(child) && before.TryGetValue(section, out name)
                        && (name == section.ChildSubReportName))
                    {
                        if (!SameName(name, child.Name))
                            section.ChildSubReportName = child.Name.ToUpper();
                        continue;
                    }
                    section.ChildSubReport = FindSubReport(section.ChildSubReportName);
                    if (section.ChildSubReport != null)
                        children.Add(section.ChildSubReport);
                }
            }
            foreach (SubReport child in SubReports)
            {
                bool linked = (child.ParentSubReport != null) && SubReports.Contains(child.ParentSubReport)
                    && child.ParentSubReport.Sections.Contains(child.ParentSection);
                if (linked && Prints(child.ParentSection, child))
                    continue;
                // One with a parent in the report that no section printed, before nor now, is left as its file has it
                bool lost = child.ParentSubReport != null ? !linked : (child.ParentSub.Length > 0) && (FindSubReport(child.ParentSub) == null);
                if (lost || children.Contains(child))
                    SetParent(child, section => true);
            }
        }

        private void DeleteSubreport(SubReport subreport, int groupId)
        {
            int index = SubReports.IndexOf(subreport);
            if (index < 0)
                return;

            UnlinkSubReport(subreport, groupId);

            while (subreport.Sections.Count > 0)
            {
                DeleteSection(subreport.Sections[0], groupId);
            }

            if (groupId != 0)
            {
                var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                {
                    ComponentName = subreport.Name,
                    ComponentClass = subreport.ClassName,
                    OldItemIndex = index
                };
                AddSubreportProperties(subreport, op);
                UndoCue.AddOperation(op, this);
            }

            DeleteComponent(subreport);
            SubReports.RemoveAt(index);
        }

        private void DeleteDataInfo(DataInfo dataInfo, int groupId)
        {
            int index = DataInfo.IndexOf(dataInfo);
            if (index < 0)
                return;

            // (igual a TS, limpiar alias, datasets y relaciones)
            // ...
            if (groupId != 0)
            {
                var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                {
                    ComponentClass = dataInfo.ClassName,
                    OldItemIndex = index,
                    ComponentName = dataInfo.Name
                };
                AddDataInfoProperties(dataInfo, op);
                UndoCue?.AddOperation(op, this);
            }
            DeleteComponent(dataInfo);
            DataInfo.RemoveAt(index);
        }

        private void DeleteDatabaseInfo(DatabaseInfo databaseInfo, int groupId)
        {
            int index = DatabaseInfo.IndexOf(databaseInfo);
            if (index < 0)
                return;

            // limpiar alias en dataInfo
            if (groupId != 0)
            {
                var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                {
                    ComponentClass = databaseInfo.ClassName,
                    OldItemIndex = index,
                    ComponentName = databaseInfo.Name
                };
                AddDatabaseInfoProperties(databaseInfo, op);
                UndoCue.AddOperation(op, this);
            }

            DeleteComponent(databaseInfo);
            DatabaseInfo.RemoveAt(index);
        }

        private void DeleteParam(Param param, int groupId)
        {
            int index = Params.IndexOf(param);
            if (index < 0)
                return;

            if (groupId != 0)
            {
                var op = new ChangeObjectOperation(OperationType.Remove, groupId)
                {
                    ComponentClass = param.ClassName,
                    OldItemIndex = index,
                    ComponentName = param.Name
                };
                AddParamProperties(param, op);
                UndoCue?.AddOperation(op, this);
            }
            DeleteComponent(param);
            Params.RemoveAt(index);
        }

        /// <summary>
        /// Removes a report item from the components index by its name.
        /// </summary>
        /// <param name="item">Report item to remove from the index.</param>
        public void DeleteComponent(ReportItem item)
        {
            // By the item: the key is its name in upper case, or as it is written in a report read from its JSON
            int index = Components.IndexOfValue(item);
            if (index >= 0)
                Components.RemoveAt(index);
        }
        private void AddDatabaseInfoProperties(DatabaseInfo item, ChangeObjectOperation op)
        {
            op.AddProperty("alias", PropertyType.String, null, item.Alias);
            op.AddProperty("connectionString", PropertyType.String, null, item.ConnectionString);
            op.AddProperty("dotNetDriver", PropertyType.Integer, null, item.DotNetDriver);
            op.AddProperty("driver", PropertyType.Integer, null, item.Driver);
            op.AddProperty("providerFactory", PropertyType.String, null, item.ProviderFactory);
            op.AddProperty("reportField", PropertyType.String, null, item.ReportField);
            op.AddProperty("reportGroupsTable", PropertyType.String, null, item.ReportGroupsTable);
            op.AddProperty("reportSearchField", PropertyType.String, null, item.ReportSearchField);
            op.AddProperty("reportTable", PropertyType.String, null, item.ReportTable);
            op.AddProperty("transIsolation", PropertyType.Integer, null, item.TransIsolation);
            op.AddProperty("configFile", PropertyType.String, null, item.ConfigFile);
            op.AddProperty("loadParams", PropertyType.Boolean, null, item.LoadParams);
        }

        private void AddParamProperties(Param item, ChangeObjectOperation op)
        {
            // Lists are copied: the live references would let later edits change the recorded values
            op.AddProperty("alias", PropertyType.String, null, item.Alias);
            op.AddProperty("allowNulls", PropertyType.String, null, item.AllowNulls);
            op.AddProperty("datasets", PropertyType.StringArray, null, CopyStrings(item.Datasets));
            op.AddProperty("descriptions", PropertyType.StringArray, null, item.Descriptions);
            op.AddProperty("errorMessages", PropertyType.StringArray, null, item.ErrorMessages);
            op.AddProperty("hints", PropertyType.StringArray, null, item.Hints);
            op.AddProperty("isReadOnly", PropertyType.Boolean, null, item.IsReadOnly);
            op.AddProperty("items", PropertyType.StringArray, null, CopyStrings(item.Items));
            op.AddProperty("lookupDataset", PropertyType.String, null, item.LookupDataset);
            op.AddProperty("neverVisible", PropertyType.Boolean, null, item.NeverVisible);
            op.AddProperty("paramType", PropertyType.Integer, null, item.ParamType);
            op.AddProperty("search", PropertyType.String, null, item.Search);
            op.AddProperty("searchDataset", PropertyType.String, null, item.SearchDataset);
            op.AddProperty("searchParam", PropertyType.String, null, item.SearchParam);
            op.AddProperty("selected", PropertyType.StringArray, null, CopyStrings(item.Selected));
            op.AddProperty("validation", PropertyType.String, null, item.Validation);
            op.AddProperty("value", PropertyType.Variant, null, item.Value);
            op.AddProperty("values", PropertyType.StringArray, null, CopyStrings(item.Values));
            op.AddProperty("visible", PropertyType.Boolean, null, item.Visible);
        }

        private static Strings CopyStrings(Strings value)
        {
            return value == null ? null : (Strings)value.Clone();
        }

        private void AddDataInfoProperties(DataInfo item, ChangeObjectOperation op)
        {
            op.AddProperty("alias", PropertyType.String, null, item.Alias);
            op.AddProperty("bDEFilter", PropertyType.String, null, item.BDEFilter);
            op.AddProperty("bDEFirstRange", PropertyType.String, null, item.BDEFirstRange);
            op.AddProperty("bDEIndexFields", PropertyType.String, null, item.BDEIndexFields);
            op.AddProperty("bDEIndexName", PropertyType.String, null, item.BDEIndexName);
            op.AddProperty("bDELastRange", PropertyType.String, null, item.BDELastRange);
            op.AddProperty("bDEMasterFields", PropertyType.String, null, item.BDEMasterFields);
            op.AddProperty("bDETable", PropertyType.String, null, item.BDETable);
            op.AddProperty("bDEType", PropertyType.Integer, null, item.BDEType);
            op.AddProperty("dataSource", PropertyType.String, null, item.DataSource);
            op.AddProperty("dataUnions", PropertyType.StringArray, null, CopyStrings(item.DataUnions));
            op.AddProperty("databaseAlias", PropertyType.String, null, item.DatabaseAlias);
            op.AddProperty("groupUnion", PropertyType.Boolean, null, item.GroupUnion);
            op.AddProperty("myBaseFields", PropertyType.String, null, item.MyBaseFields);
            op.AddProperty("myBaseFilename", PropertyType.String, null, item.MyBaseFilename);
            op.AddProperty("myBaseIndexFields", PropertyType.String, null, item.MyBaseIndexFields);
            op.AddProperty("myBaseMasterFields", PropertyType.String, null, item.MyBaseMasterFields);
            op.AddProperty("openOnStart", PropertyType.Boolean, null, item.OpenOnStart);
            op.AddProperty("parallelUnion", PropertyType.Boolean, null, item.ParallelUnion);
            op.AddProperty("sql", PropertyType.String, null, item.SQL);
            op.AddProperty("sqlExplanation", PropertyType.String, null, item.SQLExplanation);
            op.AddProperty("sqlExplanationError", PropertyType.String, null, item.SQLExplanationError);
            op.AddProperty("hubSchemaId", PropertyType.Integer, null, item.HubSchemaId);
            op.AddProperty("schemaName", PropertyType.String, null, item.SchemaName);
        }

        private void AddSubreportProperties(SubReport item, ChangeObjectOperation op)
        {
            op.AddProperty("alias", PropertyType.String, null, item.Alias);
            op.AddProperty("printOnlyIfDataAvailable", PropertyType.Boolean, null, item.PrintOnlyIfDataAvailable);
            op.AddProperty("reOpenOnPrint", PropertyType.Boolean, null, item.ReOpenOnPrint);
        }

        private void AddCommonSectionProperties(Section sec, ChangeObjectOperation op)
        {
            op.AddProperty("printCondition", PropertyType.String, null, sec.PrintCondition);
            op.AddProperty("alignBottom", PropertyType.Boolean, null, sec.AlignBottom);
            op.AddProperty("autoContract", PropertyType.Boolean, null, sec.AutoContract);
            op.AddProperty("autoExpand", PropertyType.Boolean, null, sec.AutoExpand);
            op.AddProperty("backExpression", PropertyType.String, null, sec.BackExpression);
            op.AddProperty("backStyle", PropertyType.Integer, null, sec.BackStyle);
            op.AddProperty("beginPageExpression", PropertyType.String, null, sec.BeginPageExpression);
            op.AddProperty("beginPage", PropertyType.Boolean, null, sec.BeginPage);
            op.AddProperty("childSubreportName", PropertyType.String, null, sec.ChildSubReportName);
            op.AddProperty("doAfterPrint", PropertyType.String, null, sec.DoAfterPrint);
            op.AddProperty("doBeforePrint", PropertyType.String, null, sec.DoBeforePrint);
            op.AddProperty("dpiRes", PropertyType.Integer, null, sec.dpires);
            op.AddProperty("drawStyle", PropertyType.Integer, null, sec.DrawStyle);
            op.AddProperty("forcePrint", PropertyType.Boolean, null, sec.ForcePrint);
            op.AddProperty("global", PropertyType.Boolean, null, sec.Global);
            op.AddProperty("height", PropertyType.Integer, null, sec.Height);
            op.AddProperty("width", PropertyType.Integer, null, sec.Width);
            op.AddProperty("horzDesp", PropertyType.Boolean, null, sec.HorzDesp);
            op.AddProperty("iniNumPage", PropertyType.Boolean, null, sec.IniNumPage);
            op.AddProperty("pageRepeat", PropertyType.Boolean, null, sec.PageRepeat);
            op.AddProperty("sectionType", PropertyType.Integer, null, sec.SectionType);
            op.AddProperty("sharedImage", PropertyType.Integer, null, sec.SharedImage);
            op.AddProperty("skipExpreH", PropertyType.String, null, sec.SkipExpreH);
            op.AddProperty("skipExpreV", PropertyType.String, null, sec.SkipExpreV);
            op.AddProperty("skipPage", PropertyType.Boolean, null, sec.SkipPage);
            op.AddProperty("skipRelativeH", PropertyType.Boolean, null, sec.SkipRelativeH);
            op.AddProperty("skipRelativeV", PropertyType.Boolean, null, sec.SkipRelativeV);
            op.AddProperty("skipToPageExpre", PropertyType.String, null, sec.SkipToPageExpre);
            op.AddProperty("skipType", PropertyType.Integer, null, sec.SkipType);
            op.AddProperty("streamBase64", PropertyType.String, null, sec.StreamBase64);
            op.AddProperty("subReportName", PropertyType.String, null, sec.SubReportName);
            op.AddProperty("streamFormat", PropertyType.Integer, null, sec.StreamFormat);
            op.AddProperty("vertDesp", PropertyType.Boolean, null, sec.VertDesp);
            op.AddProperty("groupName", PropertyType.String, null, sec.GroupName);
            op.AddProperty("changeExpression", PropertyType.String, null, sec.ChangeExpression);
            op.AddProperty("changeBool", PropertyType.Boolean, null, sec.ChangeBool);
            op.AddProperty("externalFilename", PropertyType.String, null, sec.ExternalFilename);
            op.AddProperty("externalConnection", PropertyType.String, null, sec.ExternalConnection);
            op.AddProperty("externalTable", PropertyType.String, null, sec.ExternalTable);
            op.AddProperty("externalField", PropertyType.String, null, sec.ExternalField);
            op.AddProperty("externalSearchField", PropertyType.String, null, sec.ExternalSearchField);
            op.AddProperty("externalSearchValue", PropertyType.String, null, sec.ExternalSearchValue);
            op.AddProperty("syncWidth", PropertyType.Boolean, null, sec.SyncWidth);
        }

        private void AddPrintPosItemProperties(PrintPosItem item, ChangeObjectOperation op)
        {
            op.AddProperty("align", PropertyType.Integer, null, item.Align);
            op.AddProperty("annotationExpression", PropertyType.String, null, item.AnnotationExpression);
            op.AddProperty("doAfterPrint", PropertyType.String, null, item.DoAfterPrint);
            op.AddProperty("doBeforePrint", PropertyType.String, null, item.DoBeforePrint);
            op.AddProperty("height", PropertyType.Integer, null, item.Height);
            op.AddProperty("posX", PropertyType.Integer, null, item.PosX);
            op.AddProperty("posY", PropertyType.Integer, null, item.PosY);
            op.AddProperty("printCondition", PropertyType.String, null, item.PrintCondition);
            op.AddProperty("width", PropertyType.Integer, null, item.Width);
        }

        private void AddPrintItemTextProperties(PrintItemText item, ChangeObjectOperation op)
        {
            op.AddProperty("alignment", PropertyType.Integer, null, item.Alignment);
            op.AddProperty("vAlignment", PropertyType.Integer, null, item.VAlignment);
            op.AddProperty("rightToLeft", PropertyType.Boolean, null, item.RightToLeft);
            // After rightToLeft, so it wins: every language and BidiFull, that rightToLeft can not express
            op.AddProperty("bidiModes", PropertyType.StringArray, null, CopyStrings(item.BidiModes));
            op.AddProperty("backColor", PropertyType.Integer, null, item.BackColor);
            op.AddProperty("cutText", PropertyType.Boolean, null, item.CutText);
            op.AddProperty("fontColor", PropertyType.Integer, null, item.FontColor);
            op.AddProperty("fontRotation", PropertyType.Integer, null, item.FontRotation);
            if (item.FontSizeHundredths == 0)
                op.AddProperty("fontSize", PropertyType.Integer, null, item.FontSize);
            else
                op.AddProperty("fontSize", PropertyType.Number, null, item.FontSizeDecimal);
            op.AddProperty("fontStyle", PropertyType.Integer, null, item.FontStyle);
            op.AddProperty("interLine", PropertyType.Integer, null, item.InterLine);
            op.AddProperty("lFontName", PropertyType.String, null, item.LFontName);
            op.AddProperty("wFontName", PropertyType.String, null, item.WFontName);
            op.AddProperty("multiPage", PropertyType.Boolean, null, item.MultiPage);
            op.AddProperty("printStep", PropertyType.Integer, null, item.PrintStep);
            op.AddProperty("singleLine", PropertyType.Boolean, null, item.SingleLine);
            op.AddProperty("transparent", PropertyType.Boolean, null, item.Transparent);
            op.AddProperty("wordBreak", PropertyType.Boolean, null, item.WordBreak);
            op.AddProperty("wordWrap", PropertyType.Boolean, null, item.WordWrap);
            op.AddProperty("isHtml", PropertyType.Boolean, null, item.IsHtml);
            op.AddProperty("type1Font", PropertyType.Integer, null, item.Type1Font);
        }

        private void AddLabelProperties(LabelItem item, ChangeObjectOperation op)
        {
            // Copia: guardar la referencia viva haría que ediciones posteriores
            // mutasen el valor registrado en la operación de deshacer.
            op.AddProperty("allStrings", PropertyType.StringArray, null, (Strings)item.AllStrings.Clone());
        }

        private void AddExpressionProperties(ExpressionItem item, ChangeObjectOperation op)
        {
            op.AddProperty("agIniValue", PropertyType.String, null, item.AgIniValue);
            op.AddProperty("agType", PropertyType.Integer, null, item.AgType);
            op.AddProperty("aggregate", PropertyType.Integer, null, item.Aggregate);
            op.AddProperty("dataType", PropertyType.Integer, null, item.DataType);
            op.AddProperty("displayFormat", PropertyType.String, null, item.DisplayFormat);
            op.AddProperty("expression", PropertyType.String, null, item.Expression);
            op.AddProperty("groupName", PropertyType.String, null, item.GroupName);
            op.AddProperty("identifier", PropertyType.String, null, item.Identifier);
            op.AddProperty("printOnlyOne", PropertyType.Boolean, null, item.PrintOnlyOne);
            op.AddProperty("printNulls", PropertyType.Boolean, null, item.PrintNulls);
            op.AddProperty("autoExpand", PropertyType.Boolean, null, item.AutoExpand);
            op.AddProperty("autoContract", PropertyType.Boolean, null, item.AutoContract);
            op.AddProperty("exportExpression", PropertyType.String, null, item.ExportExpression);
            op.AddProperty("exportDisplayFormat", PropertyType.String, null, item.ExportDisplayFormat);
            op.AddProperty("exportLine", PropertyType.Integer, null, item.ExportLine);
            op.AddProperty("exportPosition", PropertyType.Integer, null, item.ExportPosition);
            op.AddProperty("exportSize", PropertyType.Integer, null, item.ExportSize);
            op.AddProperty("exportDoNewLine", PropertyType.Boolean, null, item.ExportDoNewLine);
        }

        private void AddShapeProperties(ShapeItem item, ChangeObjectOperation op)
        {
            op.AddProperty("brushColor", PropertyType.Integer, null, item.BrushColor);
            op.AddProperty("brushStyle", PropertyType.Integer, null, item.BrushStyle);
            op.AddProperty("penColor", PropertyType.Integer, null, item.PenColor);
            op.AddProperty("penStyle", PropertyType.Integer, null, item.PenStyle);
            op.AddProperty("penWidth", PropertyType.Integer, null, item.PenWidth);
            op.AddProperty("shape", PropertyType.Integer, null, item.Shape);
        }

        private void AddImageProperties(ImageItem item, ChangeObjectOperation op)
        {
            op.AddProperty("copyMode", PropertyType.Integer, null, item.CopyMode);
            op.AddProperty("dpiRes", PropertyType.Integer, null, item.dpires);
            op.AddProperty("drawStyle", PropertyType.Integer, null, item.DrawStyle);
            op.AddProperty("rotation", PropertyType.Integer, null, item.Rotation);
            op.AddProperty("sharedImage", PropertyType.Integer, null, item.SharedImage);
            op.AddProperty("streamBase64", PropertyType.String, null, item.StreamBase64);
            op.AddProperty("expression", PropertyType.String, null, item.Expression);
        }

        private void AddChartProperties(ChartItem item, ChangeObjectOperation op)
        {
            op.AddProperty("autorange", PropertyType.Integer, null, item.AutoRange);
            op.AddProperty("axisYFinal", PropertyType.Number, null, item.AxisYFinal);
            op.AddProperty("axisYInitial", PropertyType.Number, null, item.AxisYInitial);
            op.AddProperty("captionExpression", PropertyType.String, null, item.CaptionExpression);
            op.AddProperty("changeSerieBool", PropertyType.Boolean, null, item.ChangeSerieBool);
            op.AddProperty("changeSerieExpression", PropertyType.String, null, item.ChangeSerieExpression);
            op.AddProperty("chartStyle", PropertyType.Integer, null, item.ChartStyle);
            op.AddProperty("clearExpression", PropertyType.String, null, item.ClearExpression);
            op.AddProperty("clearExpressionBool", PropertyType.Boolean, null, item.ClearExpressionBool);
            op.AddProperty("colorExpression", PropertyType.String, null, item.ColorExpression);
            op.AddProperty("driver", PropertyType.Integer, null, item.Driver);
            op.AddProperty("elevation", PropertyType.Number, null, item.Elevation);
            op.AddProperty("getValueCondition", PropertyType.String, null, item.GetValueCondition);
            op.AddProperty("horzFontRotation", PropertyType.Integer, null, item.HorzFontRotation);
            op.AddProperty("horzFontSize", PropertyType.Integer, null, item.HorzFontSize);
            op.AddProperty("horzOffset", PropertyType.Number, null, item.HorzOffset);
            op.AddProperty("identifier", PropertyType.String, null, item.Identifier);
            op.AddProperty("markStyle", PropertyType.Integer, null, item.MarkStyle);
            op.AddProperty("multiBar", PropertyType.Integer, null, item.MultiBar);
            op.AddProperty("orthogonal", PropertyType.Boolean, null, item.Orthogonal);
            op.AddProperty("perspective", PropertyType.Number, null, item.Perspective);
            op.AddProperty("resolution", PropertyType.Integer, null, item.Resolution);
            op.AddProperty("rotation", PropertyType.Integer, null, item.Rotation);
            op.AddProperty("serieCaption", PropertyType.String, null, item.SerieCaption);
            op.AddProperty("serieColorExpression", PropertyType.String, null, item.SerieColorExpression);
            op.AddProperty("showHint", PropertyType.Boolean, null, item.ShowHint);
            op.AddProperty("showLegend", PropertyType.Boolean, null, item.ShowLegend);
            op.AddProperty("tilt", PropertyType.Number, null, item.Tilt);
            op.AddProperty("valueExpression", PropertyType.String, null, item.ValueExpression);
            op.AddProperty("valueXExpression", PropertyType.String, null, item.ValueXExpression);
            op.AddProperty("vertFontRotation", PropertyType.Integer, null, item.VertFontRotation);
            op.AddProperty("vertFontSize", PropertyType.Integer, null, item.VertFontSize);
            op.AddProperty("vertOffset", PropertyType.Number, null, item.VertOffset);
            op.AddProperty("view3d", PropertyType.Boolean, null, item.View3d);
            op.AddProperty("view3dWalls", PropertyType.Boolean, null, item.View3dWalls);
            op.AddProperty("zoom", PropertyType.Integer, null, item.Zoom);
            // The only series data saved with the report
            op.AddProperty("seriesColorsText", PropertyType.String, null, item.SeriesColorsText);
        }

        private void AddBarcodeProperties(BarcodeItem item, ChangeObjectOperation op)
        {
            op.AddProperty("bColor", PropertyType.Integer, null, item.BColor);
            op.AddProperty("barType", PropertyType.Integer, null, item.BarType);
            op.AddProperty("checksum", PropertyType.Boolean, null, item.Checksum);
            op.AddProperty("eccLevel", PropertyType.Integer, null, item.ECCLevel);
            op.AddProperty("expression", PropertyType.String, null, item.Expression);
            op.AddProperty("modul", PropertyType.Integer, null, item.Modul);
            op.AddProperty("numColumns", PropertyType.Integer, null, item.NumColumns);
            op.AddProperty("numRows", PropertyType.Integer, null, item.NumRows);
            op.AddProperty("ratio", PropertyType.Number, null, item.Ratio);
            op.AddProperty("truncated", PropertyType.Boolean, null, item.Truncated);
            op.AddProperty("displayFormat", PropertyType.String, null, item.DisplayFormat);
            op.AddProperty("rotation", PropertyType.Integer, null, item.Rotation);
            op.AddProperty("backColor", PropertyType.Integer, null, item.BackColor);
            op.AddProperty("transparent", PropertyType.Boolean, null, item.Transparent);
        }
        /// <summary>
        /// Removes duplicate datasets and connections and rebinds every section to its parent
        /// subreport and child subreport references.
        /// </summary>
        public void UpdateReferences()
        {
            {
                // Remove duplicate datasets
                SortedList<string, DataInfo> Duplicates = new SortedList<string, DataInfo>();
                int i = 0;
                while (i < DataInfo.Count)
                {
                    DataInfo ninfo = DataInfo[i];
                    if (Duplicates.ContainsKey(ninfo.Alias))
                    {
                        DataInfo.RemoveAt(i);
                    }
                    else
                    {
                        Duplicates.Add(ninfo.Alias, ninfo);
                        i++;
                    }
                }
            }
            {
                // Remove duplicate connections
                SortedList<string, DatabaseInfo> DuplicatesDb = new SortedList<string, DatabaseInfo>();
                int i = 0;
                while (i < DatabaseInfo.Count)
                {
                    DatabaseInfo ninfo = DatabaseInfo[i];
                    if (DuplicatesDb.ContainsKey(ninfo.Alias))
                    {
                        DatabaseInfo.RemoveAt(i);
                    }
                    else
                    {
                        DuplicatesDb.Add(ninfo.Alias, ninfo);
                        i++;
                    }
                }
            }
            foreach (SubReport subrep in SubReports)
            {
                foreach (Section sec in subrep.Sections)
                {
                    sec.SubReport = subrep;
                    if (sec.ChildSubReportName.Length > 0)
                    {
                        if (!Components.ContainsKey(sec.ChildSubReportName))
                        {
                            foreach (string key in Components.Keys)
                            {
                                if (SameName(key, sec.ChildSubReportName))
                                {
                                    sec.ChildSubReport = Components[key] as SubReport;
                                }
                            }
                        }
                        else
                            sec.ChildSubReport = Components[sec.ChildSubReportName] as SubReport;
                        // The links the JSON does not carry, as the XML reader sets them (the parent
                        // subreport is what makes a subreport a child when the report runs)
                        if (sec.ChildSubReport != null)
                        {
                            sec.ChildSubReport.ParentSubReport = subrep;
                            sec.ChildSubReport.ParentSection = sec;
                        }
                    }
                }
            }
        }
    }

}