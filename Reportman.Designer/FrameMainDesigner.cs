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

using Reportman.Drawing;
using Reportman.Drawing.Forms;
using Reportman.Reporting;
using Reportman.Reporting.Forms;
using Reportman.Reporting.Templates;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Windows.Forms;


namespace Reportman.Designer
{
    /// <summary>
    /// Main WinForms designer control hosting the full report-authoring surface:
    /// toolbar, structure/data/fields tabs, the section design canvas, the object
    /// inspector, undo/redo, recent files and the optional AI copilot chat panel.
    /// </summary>
    public partial class FrameMainDesigner : UserControl
    {
        /// <summary>
        /// Event arguments for a save request, letting the host report back whether
        /// the report was actually saved via the <c>Saved</c> flag.
        /// </summary>
        public class SaveReportArgs
        {
            /// <summary>
            /// Set by the host to true when the report was actually saved, or false
            /// when the save was cancelled or did not complete.
            /// </summary>
            public bool Saved;
        }
        /// <summary>
        /// When true, the report is converted to the managed (.Net) engine before it
        /// is executed or previewed.
        /// </summary>
        public bool ConvertToDotNetOnExecute;
        /// <summary>
        /// Event arguments for an exit request, allowing the host to cancel the exit
        /// or to suppress removal of the designer control from its parent.
        /// </summary>
        public class ExitReportArgs
        {
            /// <summary>
            /// When true (the default), the designer control is removed from its
            /// parent once the exit request completes.
            /// </summary>
            public bool RemoveControl = true;
            /// <summary>
            /// Set by the host to true to cancel the exit and keep the designer open.
            /// </summary>
            public bool Cancelled = false;
        }
        /// <summary>
        /// Event arguments for a preview request, carrying the laid-out report
        /// metafile that the host should display.
        /// </summary>
        public class PreviewReportArgs
        {
            /// <summary>
            /// Initializes a new instance carrying the laid-out report metafile to preview.
            /// </summary>
            /// <param name="meta">The rendered report metafile the host should display.</param>
            public PreviewReportArgs(MetaFile meta)
            {
                MetaFile = meta;
            }
            /// <summary>
            /// The laid-out report metafile the host should display.
            /// </summary>
            public MetaFile MetaFile;
        }
        /// <summary>
        /// Callback raised when the user requests a save, letting the host perform
        /// custom save logic and report the outcome through <see cref="SaveReportArgs"/>.
        /// </summary>
        public delegate void SaveReportEvent(object sender, SaveReportArgs args);
        /// <summary>
        /// Callback raised when the user requests to exit the designer, letting the
        /// host cancel or control disposal through <see cref="ExitReportArgs"/>.
        /// </summary>
        public delegate void ExitReportEventHandler(object sender, ExitReportArgs args);
        /// <summary>
        /// Callback raised when the user requests a preview, supplying the report
        /// metafile to render through <see cref="PreviewReportArgs"/>.
        /// </summary>
        public delegate void PreviewReportEvent(object sender, PreviewReportArgs args);
        private const string LibraryEntrySeparator = "->";
        private const int RecentFileCaptionWidth = 40;
        private const int DefaultAIChatPanelWidth = 350;
        private const string PreferencesSectionName = "Preferences";
        private const string ShowAIChatPreferenceKey = "ShowAIChat";
        private const string ShowWelcomePreferenceKey = "ShowWelcome";
        private const string DocumentationUrl = "https://reportman.es/docnet/";
        private ToolStripDropDownButton bhelp;
        private string CurrentFilename = "";
        ReportLibrarySelection CurrentReportSelection = null;

        private Report FReport;
        private SubReport CurrentSubReport;
        DesignerInterface CurrentInterface;
        PrintOutReportWinForms nprintdriver;
        private SortedList<SelectedItemPalette, ToolStripButton> PaletteButtons;
        private List<ToolStripItem> EditButtons;
        private List<ToolStripItem> SelectedButtons;
        private List<ToolStripItem> TwoSelectedButtons;
        private List<ToolStripItem> ThreeSelectedButtons;
        private AIChatPanelControl FAIChatControl;
        // The report whose datasets last chose the copilot's schema
        private Report FAIChatSchemaReport;
        private Splitter FAIChatSplitter;
        private int FAIChatPanelWidth = DefaultAIChatPanelWidth;
        /// <summary>
        /// Controls which save/open toolbar actions the designer exposes: full
        /// open-and-save, save-only (no open/new), or self-managed saving where the
        /// standard save drop-down is suppressed.
        /// </summary>
        public enum EditModeType
        {
            /// <summary>
            /// Full editing: both the open/new and save toolbar actions are available.
            /// </summary>
            OpenSave,
            /// <summary>
            /// Save-only mode: the open and new-report actions are hidden.
            /// </summary>
            Save,
            /// <summary>
            /// Self-managed saving: open/new are hidden and the standard save
            /// drop-down is suppressed so the host performs the save itself.
            /// </summary>
            SelfSave
        }
        EditModeType FEditMode;
        /// <summary>
        /// Gets or sets the editing mode, controlling whether the open/new and save
        /// toolbar actions are exposed. See <see cref="EditModeType"/>.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public EditModeType EditMode
        {
            get
            {
                return FEditMode;
            }
            set
            {
                FEditMode = value;
                switch (EditMode)
                {
                    case EditModeType.OpenSave:
                        bopen.Visible = true;
                        bnew.Visible = true;
                        break;
                    case EditModeType.Save:
                        bopen.Visible = false;
                        bnew.Visible = false;
                        break;
                    case EditModeType.SelfSave:
                        bopen.Visible = false;
                        bnew.Visible = false;
                        bsave.DropDownItems.Clear();
                        break;
                }
            }
        }
        /// <summary>
        /// Gets or sets whether the print toolbar button and its surrounding
        /// separators are visible.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public bool ShowPrintOption
        {
            get
            {
                return bprint.Visible;
            }
            set
            {
                bprint.Visible = value;
                bsep1.Visible = value;
                bsep2.Visible = value;
            }
        }
        /// <summary>
        /// Gets or sets whether the exit toolbar button is visible.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public bool ShowExitOption
        {
            get
            {
                return bexit.Visible;
            }
            set
            {
                bexit.Visible = value;
            }
        }
        /// <summary>
        /// Gets or sets whether the preview toolbar button is visible.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public bool ShowPreviewOption
        {
            get
            {
                return bpreview.Visible;
            }
            set
            {
                bpreview.Visible = value;
            }
        }
        /// <summary>
        /// Gets or sets whether the export toolbar button is visible.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public bool ShowExportOption
        {
            get
            {
                return bexport.Visible;
            }
            set
            {
                bexport.Visible = value;
            }
        }
        /// <summary>
        /// Gets or sets whether the save toolbar button is visible.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public bool ShowSaveOption
        {
            get
            {
                return bsave.Visible;
            }
            set
            {
                bsave.Visible = value;
            }
        }
        /// <summary>
        /// Optional handler invoked when the user requests to exit the designer.
        /// When null the control simply removes itself from its parent.
        /// </summary>
        public ExitReportEventHandler OnExitClick;
        /// <summary>
        /// Optional handler invoked when the user requests a save, letting the host
        /// perform its own save logic. When null the built-in save is used.
        /// </summary>
        public SaveReportEvent OnSaveClick;
        /// <summary>
        /// Optional handler invoked when the user requests a preview. When null the
        /// built-in preview window is shown.
        /// </summary>
        public PreviewReportEvent OnPreviewClick;
        ReportLibraryConfigCollection libs = new ReportLibraryConfigCollection();
        string configFilenameLibs = ReportLibraryConfig.GetConfigFilename();
        private readonly DelphiRecentFiles recentFiles = new DelphiRecentFiles();
        private ToolStripItem[] openMenuBaseItems;
        /// <summary>
        /// Initializes the designer control, building the toolbar, tabs, AI chat
        /// panel and undo/redo wiring and applying the translated captions.
        /// </summary>
        public FrameMainDesigner()
        {
            InitializeComponent();
            // The password of a connection of this computer this Windows user cannot decipher is asked here
            LocalConnectionPassword.Install();

            // AI Copilot Chat Integration
            FAIChatControl = new AIChatPanelControl { Dock = DockStyle.Right, Width = DefaultAIChatPanelWidth };
            FAIChatControl.ReportDocumentProvider = SaveReportAsXmlForAI;
            // The copies of the report the copilot loads from the document (its SQL check, the local
            // schema editor) open their connections as the report does: a relative SQLite database
            // (the samples) is next to the report file, not in the current folder
            FAIChatControl.PrepareReportConnections = copy =>
            {
                if (FReport != null)
                    copy.ReportFolder = FReport.ReportFolder;
            };
            FAIChatControl.ApplyModifiedReportDocument = ApplyModifiedReportDocumentFromAI;
            FAIChatSplitter = new Splitter { Dock = DockStyle.Right, Width = 5 };
            panelcontent.Controls.Add(FAIChatSplitter);
            panelcontent.Controls.Add(FAIChatControl);
            FAIChatControl.SendToBack();
            FAIChatSplitter.SendToBack();
            LoadAIChatPanelPreference();

            libs.LoadFromFile(configFilenameLibs);


            frameproperties.Initialize(this);
            frameproperties.inspector.OnPropertyChange += new PropertyChanged(PropChange);

            frameproperties.inspector.Structure = fstructure;
            frameproperties.inspector.SubReportEdit = subreportedit;

            fstructure.Init(fdatadef);
            fstructure.OnReportChange += new EventHandler(StructureChange);
            fstructure.OnSelectionChange += new EventHandler(StructureSelectionChange);

            fdatadef.OnSelectionChange += new EventHandler(DataSelectionChange);
            fdatadef.OnReportChange += new EventHandler(DataDefChange);
            fdatadef.LocalSchemasChanged += (s, e) => NotifyLocalSchemasChanged();

            subreportedit.AfterInsert += new EventHandler(AfterInsertDesign);
            subreportedit.AfterSelect += new EventHandler(AfterSelectDesign);
            EditButtons = new List<ToolStripItem>
            {
                bsave,
                bprint,
                bexecute,
                bexpression,
                bzoomplus,
                dropdownzoom,
                bzoomminus,
                bgrid,
                barrow,
                blabel,
                bexpression,
                bimage,
                bshape,
                bchart,
                bbarcode,
                bpaste,
                bpagesetup,
                bpreview,
                bEdit,
                bundo,
                bredo
            };

            SelectedButtons = new List<ToolStripItem>
            {
                bdelete,
                bcut,
                bcopy,
                bmoveleft,      // MoveControls Left
                bmoveright,     // MoveControls Right
                bmoveup,        // MoveControls Up
                bmovedown       // MoveControls Down
            };

            TwoSelectedButtons = new List<ToolStripItem>
            {
                balignbottom,
                baligntop,
                balignright,
                balignleft
            };

            ThreeSelectedButtons = new List<ToolStripItem>
            {
                bverticalgap,
                bhorizontalgap
            };

            PaletteButtons = new SortedList<SelectedItemPalette, ToolStripButton>
            {
                { SelectedItemPalette.Arrow, barrow },
                { SelectedItemPalette.Label, blabel },
                { SelectedItemPalette.Expression, bexpression },
                { SelectedItemPalette.Shape, bshape },
                { SelectedItemPalette.Image, bimage },
                { SelectedItemPalette.Chart, bchart },
                { SelectedItemPalette.Barcode, bbarcode }
            };
            FReport = null;
            bexport.Text = Translator.TranslateStr(704);
            bnew.Text = Translator.TranslateStr(40);
            mnewblank.Text = Translator.TranslateStr(1952);
            mnewgrouped.Text = Translator.TranslateStr(1953);
            mnewgroupeddesign.Text = Translator.TranslateStr(1954);
            bopen.Text = Translator.TranslateStr(42);
            bsave.Text = Translator.TranslateStr(46);
            bpreview.Text = Translator.TranslateStr(54);
            bexecute.Text = Translator.TranslateStr(779);
            madobepdf.Text = Translator.TranslateStr(701);
            mpdffile2.Text = Translator.TranslateStr(702);
            mmetafile.Text = Translator.TranslateStr(703);
            mmetafile2.Text = Translator.TranslateStr(1397);
            mtextfile.Text = Translator.TranslateStr(1049);
            mhtmlfile.Text = Translator.TranslateStr(1221);
            mhtml2.Text = Translator.TranslateStr(1438);
            mtextfile2.Text = Translator.TranslateStr(1260);
            msvgfile.Text = Translator.TranslateStr(1257);
            mimagefile.Text = Translator.TranslateStr(1110);
            openreportdialog.Title = Translator.TranslateStr(43);
            openreportdialog.Filter = Translator.TranslateStr(704) + '|' + "*.rep";
            tabstruc.Text = Translator.TranslateStr(1151);
            tabdata.Text = Translator.TranslateStr(131);
            tabfields.Text = Translator.TranslateStr(1150);
            msave.Text = Translator.TranslateStr(46);
            msave.ToolTipText = Translator.TranslateStr(47);
            msaveas.Text = Translator.TranslateStr(48);
            msaveas.ToolTipText = Translator.TranslateStr(49);
            msavetolibrary.Text = Translator.TranslateStr(1136);
            msavetolibrary.ToolTipText = Translator.TranslateStr(1139);
            msetuplib.Text = Translator.TranslateStr(1134);
            msetuplib.ToolTipText = Translator.TranslateStr(1137);
            msetuplib2.Text = msetuplib.Text;
            msetuplib2.ToolTipText = msetuplib2.ToolTipText;
            mopenfromlib.Text = Translator.TranslateStr(1135);
            mopenfromlib.ToolTipText = Translator.TranslateStr(1138);
            mopen.Text = Translator.TranslateStr(42);
            mopen.ToolTipText = Translator.TranslateStr(43);
            openMenuBaseItems = new ToolStripItem[] { mopen, mopenfromlib, msetuplib };
            recentFiles.Load();
            RefreshOpenMenu();
            bpagesetup.Text = Translator.TranslateStr(50);
            bpagesetup.ToolTipText = Translator.TranslateStr(51);
            bprint.Text = Translator.TranslateStr(52);
            bprint.ToolTipText = Translator.TranslateStr(53);
            bgrid.Text = Translator.TranslateStr(7);
            bgrid.ToolTipText = Translator.TranslateStr(8);
            bcut.Text = Translator.TranslateStr(9);
            bcopy.Text = Translator.TranslateStr(10);
            bpaste.Text = Translator.TranslateStr(11);

            barrow.Text = Translator.TranslateStr(81);

            blabel.Text = Translator.TranslateStr(1203);
            bexpression.Text = Translator.TranslateStr(1204);
            bshape.Text = Translator.TranslateStr(1206);
            bimage.Text = Translator.TranslateStr(1205);
            bbarcode.Text = Translator.TranslateStr(1209);
            bchart.Text = Translator.TranslateStr(1950);


            blabel.ToolTipText = Translator.TranslateStr(82);
            bexpression.ToolTipText = Translator.TranslateStr(83);
            bshape.ToolTipText = Translator.TranslateStr(84);
            bimage.ToolTipText = Translator.TranslateStr(85);
            bbarcode.ToolTipText = Translator.TranslateStr(86);
            bchart.ToolTipText = Translator.TranslateStr(87);

            balignleft.Text = Translator.TranslateStr(23);
            balignbottom.Text = Translator.TranslateStr(29);
            balignright.Text = Translator.TranslateStr(25);
            baligntop.Text = Translator.TranslateStr(27);
            bhorizontalgap.Text = Translator.TranslateStr(36);
            bverticalgap.Text = Translator.TranslateStr(38);



            bdelete.Text = Translator.TranslateStr(150);
            bdelete.ToolTipText = Translator.TranslateStr(1106);

            mseleccionar.Text = Translator.TranslateStr(21);
            mseleccionartodo.Text = Translator.TranslateStr(19);
            mseleccionartodoslostextos.Text = Translator.TranslateStr(117);
            mseleccionartodoslostextos.ToolTipText = Translator.TranslateStr(118);
            mseleccionartodo.ToolTipText = Translator.TranslateStr(20);



            DisableMenus();

            tabudocue.Text = Translator.TranslateStr(1483);
            label1.Text = Translator.TranslateStr(1951);
            label2.Text = Translator.TranslateStr(1487);
            bundo.Text = "↩ " + Translator.TranslateStr(1481);
            bundo.ToolTipText = Translator.TranslateStr(1481) + " (Ctrl+Z)";
            bredo.Text = "↪ " + Translator.TranslateStr(1482);
            bredo.ToolTipText = Translator.TranslateStr(1482) + " (Ctrl+Y)";
            // Zoom+ / Zoom- with the hints of the preview's zoom buttons
            bzoomplus.Text = Translator.TranslateStr(236);
            bzoomplus.ToolTipText = Translator.TranslateStr(237);
            bzoomminus.Text = Translator.TranslateStr(234);
            bzoomminus.ToolTipText = Translator.TranslateStr(235);
            // Image only buttons: the text is their tooltip
            bmoveleft.Text = Translator.TranslateStr(24);
            bmoveright.Text = Translator.TranslateStr(26);
            bmoveup.Text = Translator.TranslateStr(28);
            bmovedown.Text = Translator.TranslateStr(30);
            bEdit.Text = Translator.TranslateStr(3);
            majustar1_5.Text = Translator.TranslateStr(1059);
            mcsv.Text = Translator.TranslateStr(1259);
            bhideRight.Text = Translator.TranslateStr(1956);
            bchatIA.Text = Translator.TranslateStr(1550);
            bchatIA.ToolTipText = Translator.TranslateStr(1551);
            bexit.Text = Translator.TranslateStr(44);
            BuildHelpMenu();
            fundocue.OnUndoRedo += UndoCue_OnUndoRedo;
        }

        // Help, before the exit button: the sample reports (the welcome window) and the documentation
        private void BuildHelpMenu()
        {
            bhelp = new ToolStripDropDownButton
            {
                Name = "bhelp",
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Text = Translator.TranslateStr(6)
            };
            ToolStripMenuItem msamples = new ToolStripMenuItem(Translator.TranslateStr(2012));
            msamples.ToolTipText = Translator.TranslateStr(2013);
            msamples.Click += (sender, e) => ShowWelcome(false);
            ToolStripMenuItem mdocumentation = new ToolStripMenuItem(Translator.TranslateStr(60));
            mdocumentation.ToolTipText = Translator.TranslateStr(61);
            mdocumentation.Click += (sender, e) => OpenDocumentation();
            bhelp.DropDownItems.Add(msamples);
            bhelp.DropDownItems.Add(new ToolStripSeparator());
            bhelp.DropDownItems.Add(mdocumentation);
            TopBarSecondary.Items.Insert(TopBarSecondary.Items.IndexOf(bexit), bhelp);
        }

        private void OpenDocumentation()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DocumentationUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), ex.Message, Translator.TranslateStr(60), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// Shows the welcome window with the sample reports and does what the user chooses there:
        /// open a sample, create a report or open one. At startup it is shown only when the user has
        /// not hidden it ([Preferences] ShowWelcome of repmand.ini, shared with the Delphi designer).
        /// </summary>
        /// <param name="atStartup">True when called at startup, which honours the preference.</param>
        public void ShowWelcome(bool atStartup)
        {
            string configFilename = DelphiRecentFiles.GetConfigFilename();
            IniFile inif = new IniFile(configFilename);
            bool showAtStartup = inif.ReadBool(PreferencesSectionName, ShowWelcomePreferenceKey, true);
            if (atStartup && !showAtStartup)
                return;
            WelcomeAction action;
            string samplePath;
            string samplePrompt;
            using (WelcomeForm form = new WelcomeForm())
            {
                form.ShowAtStartup = showAtStartup;
                form.ShowDialog(FindForm());
                action = form.DialogResult == DialogResult.OK ? form.Action : WelcomeAction.None;
                samplePath = form.SamplePath;
                samplePrompt = form.SamplePrompt;
                if (form.ShowAtStartup != showAtStartup)
                {
                    inif.WriteBool(PreferencesSectionName, ShowWelcomePreferenceKey, form.ShowAtStartup);
                    inif.SaveToFile(configFilename);
                }
            }
            try
            {
                switch (action)
                {
                    case WelcomeAction.OpenSample:
                        OpenSample(samplePath, samplePrompt);
                        break;
                    case WelcomeAction.NewReport:
                        ButtonNewBlankClick(this, EventArgs.Empty);
                        break;
                    case WelcomeAction.OpenReport:
                        ButtonOpenClick(this, EventArgs.Empty);
                        break;
                }
            }
            catch (Exception ex)
            {
                ShowExecutionError(ex);
            }
        }

        /// <summary>
        /// Opens a sample report and leaves in the input box of the copilot, not sent, the request the
        /// sample suggests (<see cref="SampleReportInfo.Prompt"/>): a change of its dataset and of the
        /// report that works, for a first try of the AI. Nothing is prefilled when it has none.
        /// </summary>
        /// <param name="samplePath">The report file (the working copy of the sample).</param>
        /// <param name="prompt">The request to the copilot, in English; empty for none.</param>
        public void OpenSample(string samplePath, string prompt)
        {
            OpenFile(samplePath);
            if (!string.IsNullOrWhiteSpace(prompt) && FAIChatControl != null)
                FAIChatControl.PromptText = prompt.Trim();
        }

        /// <summary>The object inspector of the properties frame (the self-tests).</summary>
        internal ObjectInspector PropertyInspector
        {
            get { return frameproperties.inspector as ObjectInspector; }
        }

        /// <summary>The report the last preview printed, null before the first one (the self-tests).</summary>
        internal Report PreviewedReport
        {
            get { return nprintdriver != null ? nprintdriver.Report : null; }
        }

        /// <summary>The text of the input box of the copilot (the self-tests).</summary>
        internal string AIChatPromptText
        {
            get { return FAIChatControl != null ? FAIChatControl.PromptText : ""; }
        }

        private void ApplyAIChatPanelVisibility()
        {
            bool showAIChat = bchatIA.Checked;

            if (!showAIChat)
            {
                if (FAIChatControl != null && FAIChatControl.Visible && FAIChatControl.Width > 0)
                {
                    FAIChatPanelWidth = FAIChatControl.Width;
                }
            }

            if (FAIChatControl != null)
            {
                if (showAIChat && FAIChatPanelWidth > 0)
                {
                    FAIChatControl.Width = FAIChatPanelWidth;
                }

                FAIChatControl.Visible = showAIChat;
            }

            if (FAIChatSplitter != null)
            {
                FAIChatSplitter.Visible = showAIChat;
            }

            panelcontent.PerformLayout();

            if (showAIChat && FAIChatControl != null)
            {
                FAIChatControl.PerformLayout();
                FAIChatControl.Invalidate();
            }
        }

        private void LoadAIChatPanelPreference()
        {
            IniFile inif = new IniFile(DelphiRecentFiles.GetConfigFilename());
            bchatIA.Checked = inif.ReadBool(PreferencesSectionName,
                ShowAIChatPreferenceKey, true);
            ApplyAIChatPanelVisibility();
        }

        private void SaveAIChatPanelPreference()
        {
            string configFilename = DelphiRecentFiles.GetConfigFilename();
            IniFile inif = new IniFile(configFilename);
            inif.WriteBool(PreferencesSectionName, ShowAIChatPreferenceKey,
                bchatIA.Checked);
            inif.SaveToFile(configFilename);
        }

        private string SaveReportAsXmlForAI()
        {
            if (FReport == null)
                return "";

            using (var stream = new System.IO.MemoryStream())
            {
                FReport.SaveToStream(stream, StreamVersion.V2);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private void ApplyModifiedReportDocumentFromAI(string modifiedReportDocument)
        {
            if (FReport == null || string.IsNullOrWhiteSpace(modifiedReportDocument))
                return;

            using (var stream = new System.IO.MemoryStream(Encoding.UTF8.GetBytes(modifiedReportDocument)))
            {
                FReport.LoadFromStream(stream);
            }

            FReport.Modified = true;
            Report = FReport;
            FReport.Modified = true;
        }
        /// <summary>
        /// The node of a connection, dataset or parameter of the data tab shows its alias again (renamed outside the
        /// tree, as the connection editor does when it chooses a connection of this computer).
        /// </summary>
        internal void RefreshDataItem(ReportItem item)
        {
            if (item == null)
                return;
            fdatadef.UpdateItemText(item);
            if (FReport != null)
                FReport.Modified = true;
        }
        /// <summary>
        /// Gets or sets the report currently open in the designer. Assigning a report
        /// rebuilds the structure, data and fields views and enables the editing menus.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Browsable(false)]
        public Report Report
        {
            get
            {
                return FReport;
            }
            set
            {
                DisableMenus();
                FReport = value;
                if (FReport.UndoCue == null)
                    FReport.UndoCue = new UndoCue();
                FixReport(FReport);
                fstructure.Report = FReport;
                fdatadef.Report = FReport;
                ffields.Report = FReport;
                fundocue.Report = FReport;
                CurrentSubReport = FReport.SubReports[0];
                subreportedit.SetSubReport(FReport, CurrentSubReport);
                if (FReport == null)
                    return;
                InitializeAIChatSchemaSelection();
                EnableMenus();
            }
        }

        private void ResolveInitialAIChatSchemaContext(out long hubDatabaseId,
            out long hubSchemaId, out string schemaApiKey)
        {
            hubDatabaseId = 0;
            hubSchemaId = 0;
            schemaApiKey = "";

            bool hasPersistedSchema = false;
            if (FReport == null)
                return;

            if (FReport.DataInfo.Count > 0)
            {
                DataInfo dataInfo = FReport.DataInfo[0];
                if (dataInfo != null && dataInfo.HubSchemaId > 0)
                {
                    hasPersistedSchema = true;
                    hubSchemaId = dataInfo.HubSchemaId;

                    DatabaseInfo databaseInfo = FReport.DatabaseInfo[dataInfo.DatabaseAlias];
                    if (databaseInfo != null)
                    {
                        databaseInfo.ResolveHttpAgentConnectionParamsFromConfig();
                        if (databaseInfo.Driver == DriverType.HttpAgent)
                        {
                            hubDatabaseId = databaseInfo.HttpAgentHubDatabaseId;
                            schemaApiKey = (databaseInfo.HttpAgentApiKey ?? "").Trim();
                            if (hubDatabaseId > 0)
                                return;
                        }
                    }
                }
            }

            for (int index = 0; index < FReport.DatabaseInfo.Count; index++)
            {
                DatabaseInfo databaseInfo = FReport.DatabaseInfo[index];
                if (databaseInfo == null)
                    continue;

                databaseInfo.ResolveHttpAgentConnectionParamsFromConfig();
                if (databaseInfo.Driver != DriverType.HttpAgent)
                    continue;

                hubDatabaseId = databaseInfo.HttpAgentHubDatabaseId;
                schemaApiKey = (databaseInfo.HttpAgentApiKey ?? "").Trim();
                if (hubDatabaseId > 0)
                {
                    if (!hasPersistedSchema)
                        hubSchemaId = 0;
                    return;
                }
            }
        }

        private void InitializeAIChatSchemaSelection()
        {
            if (FAIChatControl == null)
                return;

            ResolveInitialAIChatSchemaContext(out long hubDatabaseId,
                out long hubSchemaId, out string schemaApiKey);
            // The report's direct connections: the copilot can work with their local schema and run
            // the SQL it writes with them. Without a Hub schema of the report, that is the default.
            List<string> directAliases = ResolveDirectConnectionAliases(out string preferredDirectAlias,
                out Dictionary<string, long> agentHubDatabaseIds);
            bool preferLocal = hubDatabaseId == 0 && hubSchemaId == 0;
            // A report just opened selects the subschema its datasets were made with (DataInfo.SchemaName);
            // the same report assigned again (the copilot changed it) keeps the current choice.
            string reportSubschema = null;
            if (!ReferenceEquals(FReport, FAIChatSchemaReport))
            {
                FAIChatSchemaReport = FReport;
                reportSubschema = ResolveDatasetSchemaName(preferredDirectAlias, out bool fromFirstDataset);
                // The first dataset was made with a local subschema: that is the report's schema
                if (fromFirstDataset)
                    preferLocal = true;
            }
            FAIChatControl.SetDirectConnections(directAliases, preferredDirectAlias, preferLocal, reportSubschema, agentHubDatabaseIds);
            FAIChatControl.SetHubContext(hubDatabaseId, hubSchemaId, schemaApiKey);
        }

        /// <summary>
        /// The local schema file of a connection was saved outside the copilot (the gear of the data
        /// definitions, the SQL editor): the copilot lists its subschemas again.
        /// </summary>
        internal void NotifyLocalSchemasChanged()
        {
            InitializeAIChatSchemaSelection();
        }

        /// <summary>
        /// Shows in the undo list a step recorded outside the inspector and the editors of this frame (the
        /// schema the SQL editor writes in its dataset).
        /// </summary>
        internal void RefreshUndoList()
        {
            fundocue.RefreshList();
        }

        /// <summary>
        /// The subschema of the first dataset of the direct connection <paramref name="alias"/> that says
        /// with which one it was made (<see cref="DataInfo.SchemaName"/>), or "" when none does.
        /// </summary>
        /// <param name="alias">The direct connection.</param>
        /// <param name="fromFirstDataset">True when it is the report's first dataset that says it.</param>
        private string ResolveDatasetSchemaName(string alias, out bool fromFirstDataset)
        {
            fromFirstDataset = false;
            if (FReport == null || string.IsNullOrEmpty(alias))
                return "";
            for (int index = 0; index < FReport.DataInfo.Count; index++)
            {
                DataInfo dataInfo = FReport.DataInfo[index];
                if (dataInfo == null || string.IsNullOrWhiteSpace(dataInfo.SchemaName) ||
                    !string.Equals(dataInfo.DatabaseAlias, alias, StringComparison.OrdinalIgnoreCase))
                    continue;
                fromFirstDataset = index == 0;
                return dataInfo.SchemaName.Trim();
            }
            return "";
        }

        /// <summary>
        /// The aliases of the report's connections that can have local schemas: every one but the in-memory ones
        /// (a Reportman AI Agent connection too: its catalog is read through the API), the Agent ones in
        /// <paramref name="agentHubDatabaseIds"/> with their Hub database; and the one of the first dataset when it
        /// uses one of them (else the first of them).
        /// </summary>
        private List<string> ResolveDirectConnectionAliases(out string preferredAlias, out Dictionary<string, long> agentHubDatabaseIds)
        {
            var aliases = new List<string>();
            preferredAlias = "";
            agentHubDatabaseIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (FReport == null)
                return aliases;
            for (int index = 0; index < FReport.DatabaseInfo.Count; index++)
            {
                DatabaseInfo databaseInfo = FReport.DatabaseInfo[index];
                if (databaseInfo == null || string.IsNullOrWhiteSpace(databaseInfo.Alias))
                    continue;
                databaseInfo.ResolveHttpAgentConnectionParamsFromConfig();
                if (databaseInfo.Driver == DriverType.Mybase)
                    continue;
                if (databaseInfo.Driver == DriverType.HttpAgent)
                    agentHubDatabaseIds[databaseInfo.Alias] = databaseInfo.HttpAgentHubDatabaseId;
                aliases.Add(databaseInfo.Alias);
            }
            if (FReport.DataInfo.Count > 0)
            {
                string used = FReport.DataInfo[0].DatabaseAlias ?? "";
                if (aliases.Exists(a => string.Equals(a, used, StringComparison.OrdinalIgnoreCase)))
                    preferredAlias = used;
            }
            if (preferredAlias.Length == 0 && aliases.Count > 0)
                preferredAlias = aliases[0];
            return aliases;
        }
        private static void FixReport(Report xreport)
        {
            foreach (ReportItem nitem in xreport.Components)
            {
                foreach (ReportItem xitem in xreport.Components)
                {
                    if (xitem != nitem)
                    {
                        if (xitem.Name == nitem.Name)
                            xreport.GenerateNewName(xitem);
                    }
                }
            }
        }
        /// <summary>
        /// Clears the modified flag on the current report, marking it as saved.
        /// </summary>
        public void SetSaved()
        {
            if (FReport != null)
            {
                FReport.Modified = false;
            }
        }
        /// <summary>
        /// Enables the editing toolbar buttons and shows the design content panel.
        /// </summary>
        public void EnableMenus()
        {
            foreach (ToolStripItem aitem in EditButtons)
            {
                aitem.Enabled = true;
            }

            panelcontent.Visible = true;
        }
        /// <summary>
        /// Disables all editing, selection and alignment toolbar buttons and hides
        /// the design content panel.
        /// </summary>
        public void DisableMenus()
        {
            foreach (ToolStripItem aitem in EditButtons)
            {
                aitem.Enabled = false;
            }
            foreach (ToolStripItem aitem in SelectedButtons)
            {
                aitem.Enabled = false;
            }
            foreach (ToolStripItem aitem in TwoSelectedButtons)
            {
                aitem.Enabled = false;
            }
            foreach (ToolStripItem aitem in ThreeSelectedButtons)
            {
                aitem.Enabled = false;
            }



            panelcontent.Visible = false;
        }
        private void OpenNewReport(Report report)
        {
            report.UndoCue = report.UndoCue ?? new UndoCue();
            Report = report;
            CurrentFilename = "";
            CurrentReportSelection = null;
            SetSaved();
        }

        private void ButtonNewBlankClick(object sender, EventArgs e)
        {
            if (!CheckSave())
                return;
            // New report connection wizard (Agent / Direct / no connection).
            Report report = ReportTemplateFactory.CreateBlankReport();
            if (NewReportWizard.Run(report, FindForm()) == DialogResult.Cancel)
                return;
            OpenNewReport(report);
        }

        private void ButtonNewGroupedClick(object sender, EventArgs e)
        {
            if (!CheckSave())
                return;
            OpenNewReport(ReportTemplateFactory.CreateGroupedReport());
        }

        private void ButtonNewGroupedDesignClick(object sender, EventArgs e)
        {
            if (!CheckSave())
                return;
            OpenNewReport(ReportTemplateFactory.CreateGroupedReportUsingDesignForDesigner());
        }
        /// <summary>
        /// Returns true when a report is open and has unsaved modifications.
        /// </summary>
        public bool ReportChanged()
        {
            return FReport != null && FReport.Modified;
        }
        /// <summary>
        /// Prompts the user to save pending changes when the report is modified.
        /// Returns true to continue (changes saved or discarded) or false if the
        /// user cancelled.
        /// </summary>
        public bool CheckSave()
        {
            // A property still being edited in the inspector is a change too
            FinishEdit();
            if (!ReportChanged())
                return true;
            else
            {
                DialogResult nresult = MessageBox.Show(this.FindForm(), Translator.TranslateStr(498), Translator.TranslateStr(729), MessageBoxButtons.YesNoCancel);
                switch (nresult)
                {
                    case DialogResult.Yes:
                        return SaveChanges();
                    case DialogResult.No:
                        return true;
                    case DialogResult.Cancel:
                        return false;
                }
                return SaveChanges();
            }
        }
        /// <summary>
        /// Opens the report stored in the given file, optionally prompting to save
        /// pending changes first.
        /// </summary>
        /// <param name="filename">Path of the report (.rep) file to open.</param>
        /// <param name="check">When true, prompts to save any pending changes before opening.</param>
        public void Open(string filename, bool check)
        {
            if (check)
            {
                if (!CheckSave())
                    return;
            }
            OpenReportFileInternal(filename, true);

        }
        private void ButtonOpenClick(object sender, EventArgs e)
        {
            if (!CheckSave())
                return;
            if (openreportdialog.ShowDialog() != DialogResult.OK)
                return;
            Open(openreportdialog.FileName, false);
        }

        /// <summary>
        /// Opens a modal designer window loaded with the given report file, for
        /// standalone testing of the designer control.
        /// </summary>
        /// <param name="filename">Path of the report to load, or an empty string for a new report.</param>
        public static void Test(string filename)
        {
            FrameMainDesigner fm = new FrameMainDesigner();
            Form nform = new Form();
            fm.Parent = nform;
            fm.Dock = DockStyle.Fill;
            Report rp = new Report();
            if (filename.Length > 0)
                rp.LoadFromFile(filename);
            rp.CreateNew();
            FixReport(rp);
            fm.Report = rp;
            nform.ShowDialog();
        }
        /// <summary>
        /// Prompts to save pending changes and then opens the given report file.
        /// </summary>
        /// <param name="nfilename">Path of the report (.rep) file to open.</param>
        public void OpenFile(string nfilename)
        {
            if (!CheckSave())
                return;
            OpenReportFileInternal(nfilename, true);
        }
        /// <summary>
        /// Renders the current report and displays it in the print/preview window.
        /// </summary>
        /// <param name="preview">When true, shows a print preview; when false, prints directly.</param>
        /// <returns>True once the report has been rendered.</returns>
        public bool PrintReport(bool preview)
        {
            Reportman.Reporting.Report ReportToPrint = Report;
            if (ConvertToDotNetOnExecute)
            {
                ReportToPrint = new Report();
                using (System.IO.MemoryStream mstream = new System.IO.MemoryStream())
                {
                    Report.SaveToStream(mstream, StreamVersion.V2);
                    mstream.Seek(0, System.IO.SeekOrigin.Begin);
                    ReportToPrint.LoadFromStream(mstream);
                    ReportToPrint.ConvertToDotNet();
                    ReportToPrint.ReportFolder = Report.ReportFolder;
                    foreach (DatabaseInfo bdInfo in Report.DatabaseInfo)
                    {
                        if (bdInfo.Connection != null)
                            ReportToPrint.DatabaseInfo[bdInfo.Alias].Connection = bdInfo.Connection;
                    }
                }
            }
            ReportToPrint.MetaFile.Clear();
            if (nprintdriver == null)
            {
                nprintdriver = new PrintOutReportWinForms(ReportToPrint);
            }
            if (Report != nprintdriver.Report)
            {
                nprintdriver.Dispose();
                nprintdriver = new PrintOutReportWinForms(ReportToPrint);
            }
            //PrintOutReportWinForms nprintdriver = new PrintOutReportWinForms(Report);
            nprintdriver.Preview = preview;
            nprintdriver.WindowMode = PreviewWindowMode.Window;
            nprintdriver.PreviewWindow.Parent = Parent;
            nprintdriver.PreviewWindow.Dock = DockStyle.Fill;
            nprintdriver.ShowEmptyReportMessage = true;
            nprintdriver.ShowProgress = true;
            try
            {
                nprintdriver.Print(ReportToPrint.MetaFile);
                if (nprintdriver.Stopped)
                {
                    nprintdriver.PreviewWindow.SendToBack();
                    return false;
                }
                nprintdriver.PreviewWindow.BringToFront();
            }
            catch
            {
                nprintdriver.PreviewWindow.SendToBack();
                throw;
            }
            return true;
        }
        private void ButtonPreviewClick(object sender, EventArgs e)
        {
            try
            {
                Report.MetaFile.Clear();
                if (OnPreviewClick != null)
                {
                    OnPreviewClick(this, new PreviewReportArgs(Report.MetaFile));
                    return;
                }
                PrintReport(true);
            }
            catch (Exception ex)
            {
                ShowExecutionError(ex);
            }
            /*        previewmetafile = new PreviewMetaFile();
                    SetReportEvents();
                    previewmetafile.OptimizeWMF = OptimizeWMF;
                    previewmetafile.MetaFile = meta;
                    previewmetafile.SetDriver(this);
                    previewwindow.ShowInTaskbar = ShowInTaskbar;
                    previewwindow.PreviewReport(previewmetafile);

                    PreviewWindow.BringToFront();
                    try
                    {
                      PreviewWindow.PreviewReport(Report.MetaFile);
                    }
                    catch
                    {
                      PreviewWindow.SendToBack();
                      throw;
                    }*/
        }


        private void MenuScale100Click(object sender, EventArgs e)
        {
            ToolStripMenuItem mitem = (ToolStripMenuItem)sender;
            double DrawScale = 1.0;
            string ntext = mitem.Text.Substring(0, mitem.Text.Length - 1);
            DrawScale = System.Convert.ToDouble(ntext);
            DrawScale = DrawScale / 100.0;
            subreportedit.DrawScale = DrawScale;
            dropdownzoom.Text = mitem.Text;
        }

        private void ButtonGridClick(object sender, EventArgs e)
        {
            if (GridOptions.AlterGridOptions(Report))
            {
                subreportedit.Redraw();
            }
        }
        private void ButtonArrowClick(object sender, EventArgs e)
        {
            SelectedItemPalette nselitem = (SelectedItemPalette)System.Convert.ToInt32(((ToolStripButton)sender).Tag.ToString());
            foreach (SelectedItemPalette nkey in PaletteButtons.Keys)
            {
                PaletteButtons[nkey].Checked = (nkey == nselitem);
            }
            subreportedit.SelectedPalette = nselitem;
        }
        private void AfterInsertDesign(object sender, EventArgs e)
        {
            ButtonArrowClick(barrow, null);
        }
        private void AfterSelectDesign(object sender, EventArgs e)
        {
            // for band selection clear all items
            int selectedcount = 0;
            if (subreportedit.SelectedItems.Count == 1)
            {
                if (subreportedit.SelectedItems.Values[0] is PrintPosItem)
                    selectedcount = 1;
            }
            else
                selectedcount = subreportedit.SelectedItems.Count;
            switch (selectedcount)
            {
                case 0:
                    foreach (ToolStripItem nitem in SelectedButtons)
                    {
                        nitem.Enabled = false;
                    }
                    foreach (ToolStripItem nitem in TwoSelectedButtons)
                    {
                        nitem.Enabled = false;
                    }
                    foreach (ToolStripItem nitem in ThreeSelectedButtons)
                    {
                        nitem.Enabled = false;
                    }
                    break;
                case 1:
                    foreach (ToolStripItem nitem in SelectedButtons)
                    {
                        nitem.Enabled = true;
                    }
                    foreach (ToolStripItem nitem in TwoSelectedButtons)
                    {
                        nitem.Enabled = false;
                    }
                    foreach (ToolStripItem nitem in ThreeSelectedButtons)
                    {
                        nitem.Enabled = false;
                    }
                    // Set Object inspector object                    
                    break;
                case 2:
                    foreach (ToolStripItem nitem in SelectedButtons)
                    {
                        nitem.Enabled = true;
                    }
                    foreach (ToolStripItem nitem in TwoSelectedButtons)
                    {
                        nitem.Enabled = true;
                    }
                    foreach (ToolStripItem nitem in ThreeSelectedButtons)
                    {
                        nitem.Enabled = false;
                    }
                    break;
                default:
                    foreach (ToolStripItem nitem in SelectedButtons)
                    {
                        nitem.Enabled = true;
                    }
                    foreach (ToolStripItem nitem in TwoSelectedButtons)
                    {
                        nitem.Enabled = true;
                    }
                    foreach (ToolStripItem nitem in ThreeSelectedButtons)
                    {
                        nitem.Enabled = true;
                    }
                    break;
            }
            SortedList<int, ReportItem> lselec = new SortedList<int, ReportItem>();
            foreach (int key in subreportedit.SelectedItems.Keys)
                lselec.Add(key, subreportedit.SelectedItems[key]);
            if (lselec.Count == 0)
            {
                if (PControl.SelectedIndex == 0)
                {
                    if (fstructure.FindSelectedNode().Tag is ReportItem)
                        lselec.Add(1, (ReportItem)fstructure.FindSelectedNode().Tag);
                }
                else if (PControl.SelectedIndex == 1)
                {
                    TreeNode nnode = fdatadef.FindSelectedNode();
                    if (nnode != null)
                        if (fdatadef.FindSelectedNode().Tag is ReportItem)
                        {
                            lselec.Add(1, (ReportItem)fdatadef.FindSelectedNode().Tag);
                        }
                }
            }
            if (lselec.Count > 0)
            {
                CurrentInterface = DesignerInterface.GetFromOject(lselec, frameproperties.inspector);
                frameproperties.SetObject(CurrentInterface);
                subreportedit.parentcontrol.Focus();        // For MoveControls - Set the focus to the parent control for the keyboard events to fire for moving controls from keyboard
            }
        }
        private void StructureChange(object sender, EventArgs args)
        {
            if (FReport.SubReports.IndexOf(CurrentSubReport) < 0)
            {
                CurrentSubReport = FReport.SubReports[0];
            }
            subreportedit.SetSubReport(FReport, CurrentSubReport);
            // Sections and subreports moved or deleted in the structure are undo steps
            fundocue.RefreshList();
        }
        private void DataDefChange(object sender, EventArgs args)
        {
            // Connections, datasets and parameters moved or deleted are undo steps
            fundocue.RefreshList();
        }
        private void StructureSelectionChange(object sender, EventArgs args)
        {
            SubReport nsubreport = fstructure.FindSelectedSubReport();
            if (subreportedit.SubReport != nsubreport)
                subreportedit.SetSubReport(FReport, nsubreport);
            if ((fstructure.FindSelectedNode().Tag is Section))
            {
                Section sec = (Section)fstructure.FindSelectedNode().Tag;
                subreportedit.ClearSelection();
                subreportedit.SelectedItems.Add(sec.SelectionIndex, sec);
                subreportedit.SelectedSection = sec;
                AfterSelectDesign(this, null);
                subreportedit.parentcontrol.Invalidate();
            }
            else
              if ((fstructure.FindSelectedNode().Tag is ReportItem))
            {
                ReportItem sub = (ReportItem)fstructure.FindSelectedNode().Tag;
                subreportedit.ClearSelection();
                AfterSelectDesign(this, null);
            }
        }
        private void DataSelectionChange(object sender, EventArgs args)
        {
            TreeNode nnode = fdatadef.FindSelectedNode();
            if (nnode == null)
                return;
            if ((nnode.Tag is ReportItem))
            {
                ReportItem sub = (ReportItem)nnode.Tag;
                subreportedit.ClearSelection();
                AfterSelectDesign(this, null);
            }
        }

        private void ButtonCopyClick(object sender, EventArgs e)
        {
            // Copy
            if (subreportedit.SelectedItems.Count == 0)
            {
                MessageBox.Show(Translator.TranslateStr(1955));
                return;
            }
            if (!(subreportedit.SelectedItems.Values[0] is PrintPosItem))
            {
                MessageBox.Show(Translator.TranslateStr(1955));
                return;
            }
            List<PrintPosItem> nlist = new List<PrintPosItem>();
            foreach (BandInfo nband in subreportedit.SelectedItemsBands.Values)
            {
                Section nsec = nband.Section;
                if (nsec != null)
                {
                    foreach (PrintPosItem nitem in nsec.Components)
                    {
                        int index = subreportedit.SelectedItems.IndexOfKey(nitem.SelectionIndex);
                        if (index >= 0)
                        {
                            nlist.Add(nitem);
                        }
                    }
                }
            }
            string nresult = ReportWriter.WriteComponents(nlist);
            Clipboard.SetText(nresult);
        }

        private void ButtonPasteClick(object sender, EventArgs e)
        {
            // Paste
            if (subreportedit.SelectedSection == null)
            {
                MessageBox.Show(Translator.TranslateStr(533));
                return;
            }
            if (!Clipboard.ContainsText())
            {
                MessageBox.Show(Translator.TranslateStr(272));
                return;
            }
            string ntext = Clipboard.GetText().Trim();
            if (ntext.Length < 10)
            {
                MessageBox.Show(Translator.TranslateStr(272));
                return;
            }
            if (ntext.Substring(0, 8) != "<SECTION")
            {
                MessageBox.Show(Translator.TranslateStr(272));
                return;
            }
            Section sec = subreportedit.SelectedSection;
            Report nreport = new Report();
            {
                ReportReader rreader = new ReportReader(nreport);
                {
                    List<PrintPosItem> nlist = rreader.ReadFromString(ntext);
                    foreach (PrintPosItem xitem in nlist)
                    {
                        // Validate name
                        if (FReport.Components.IndexOfKey(xitem.Name) >= 0)
                        {
                            FReport.GenerateNewName(xitem);
                        }
                        FReport.Components.Add(xitem.Name, xitem);
                        sec.Components.Add(xitem);
                        xitem.Section = sec;
                    }
                    // Generate undo Add operations for pasted items
                    if (FReport?.UndoCue != null)
                    {
                        int groupId = FReport.UndoCue.GetGroupId();
                        foreach (PrintPosItem xitem in nlist)
                        {
                            var op = new ChangeObjectOperation(OperationType.Add, groupId);
                            op.ComponentName = xitem.Name;
                            op.ComponentClass = xitem.ClassName;
                            op.ParentName = sec.Name;
                            op.OldItemIndex = sec.Components.IndexOf(xitem);
                            AddAllPropertiesToOperation(xitem, op);
                            FReport.UndoCue.AddOperation(op, FReport);
                        }
                    }
                    subreportedit.Redraw();
                    // Select recently added items
                    subreportedit.ClearSelection();
                    foreach (PrintPosItem xitem in nlist)
                    {
                        subreportedit.SelectedItems.Add(xitem.SelectionIndex, xitem);
                    }
                }
            }
            BandInfo nband = subreportedit.BandsList[sec.SelectionIndex];
            subreportedit.SelectedItemsBands.Add(sec.SelectionIndex, nband);
            subreportedit.SelectPosItem();
            AfterSelectDesign(this, null);
            subreportedit.parentcontrol.Invalidate();
            fundocue.RefreshList();
        }

        private void ButtonDeleteClick(object sender, EventArgs e)
        {
            int groupId = FReport?.UndoCue != null ? FReport.UndoCue.GetGroupId() : 0;
            foreach (PrintItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem is PrintPosItem)
                {
                    PrintPosItem positem = (PrintPosItem)nitem;
                    if (FReport?.UndoCue != null && groupId > 0)
                    {
                        var op = new ChangeObjectOperation(OperationType.Remove, groupId);
                        op.ComponentName = positem.Name;
                        op.ComponentClass = positem.ClassName;
                        if (positem.Section != null)
                            op.ParentName = positem.Section.Name;
                        op.OldItemIndex = positem.Section != null ? positem.Section.Components.IndexOf(positem) : 0;
                        AddAllPropertiesToOperation(positem, op);
                        FReport.UndoCue.AddOperation(op, FReport);
                    }
                    positem.Section.Components.Remove(positem);
                    FReport.RemoveComponent(positem);
                }
            }
            subreportedit.ClearSelection();
            foreach (BandInfo ninfo in subreportedit.SelectedItemsBands.Values)
                subreportedit.ReDrawBand(ninfo);
            AfterSelectDesign(this, null);
            subreportedit.parentcontrol.Invalidate();
            fundocue.RefreshList();
        }

        private void ButtonCutClick(object sender, EventArgs e)
        {
            ButtonCopyClick(this, null);
            ButtonDeleteClick(this, null);
        }

        // MoveControls 
        #region "Move Selected Controls"        
        private void ButtonMoveLeftClick(object sender, EventArgs e)
        {
            subreportedit.MoveControlsLeft();
        }
        private void ButtonMoveRightClick(object sender, EventArgs e)
        {
            subreportedit.MoveControlsRight();
        }
        private void ButtonMoveUpClick(object sender, EventArgs e)
        {
            subreportedit.MoveControlsUp();
        }
        private void ButtonMoveDownClick(object sender, EventArgs e)
        {
            subreportedit.MoveControlsDown();
        }
        #endregion

        private void ButtonAlignLeftClick(object sender, EventArgs e)
        {
            //
            int minx = int.MaxValue;
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem.PosX < minx)
                    minx = nitem.PosX;
            }
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                nitem.PosX = minx;
            }
            foreach (BandInfo binfo in subreportedit.SelectedItemsBands.Values)
            {
                subreportedit.ReDrawBand(binfo);
            }
            subreportedit.parentcontrol.Invalidate();
        }

        private void ButtonAlignRightClick(object sender, EventArgs e)
        {
            //
            int maxx = int.MinValue;
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem.PosX + nitem.Width > maxx)
                    maxx = nitem.PosX + nitem.Width;
            }
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                nitem.PosX = maxx - nitem.Width;
            }
            foreach (BandInfo binfo in subreportedit.SelectedItemsBands.Values)
            {
                subreportedit.ReDrawBand(binfo);
            }
            subreportedit.parentcontrol.Invalidate();
        }

        private void ButtonAlignTopClick(object sender, EventArgs e)
        {
            //
            int minx = int.MaxValue;
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem.PosY < minx)
                    minx = nitem.PosY;
            }
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                nitem.PosY = minx;
            }
            foreach (BandInfo binfo in subreportedit.SelectedItemsBands.Values)
            {
                subreportedit.ReDrawBand(binfo);
            }
            subreportedit.parentcontrol.Invalidate();
        }

        private void ButtonAlignBottomClick(object sender, EventArgs e)
        {
            //
            int maxx = int.MinValue;
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem.PosY + nitem.Height > maxx)
                    maxx = nitem.PosY + nitem.Height;
            }
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                nitem.PosY = maxx - nitem.Height;
            }
            foreach (BandInfo binfo in subreportedit.SelectedItemsBands.Values)
            {
                subreportedit.ReDrawBand(binfo);
            }
            subreportedit.parentcontrol.Invalidate();
        }

        private void ButtonHorizontalGapClick(object sender, EventArgs e)
        {
            //
            int maxx = int.MinValue;
            int minx = int.MaxValue;
            PrintPosItem firstitem = null;
            PrintPosItem lastitem = null;
            int totalwidth = 0;
            int itemcount = 0;
            SortedList<int, PrintPosItem> sorteditems = new SortedList<int, PrintPosItem>();
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem.PosX + nitem.Width > maxx)
                {
                    maxx = nitem.PosX + nitem.Width;
                    lastitem = nitem;
                }
                if (nitem.PosX < minx)
                {
                    minx = nitem.PosX;
                    firstitem = nitem;
                }
                totalwidth = totalwidth + nitem.Width;
                itemcount++;
            }
            if (firstitem == null)
                return;
            if (lastitem == null)
                return;
            if (firstitem == lastitem)
                return;
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if ((nitem != firstitem) && (nitem != lastitem))
                {
                    sorteditems.Add(nitem.PosX, nitem);
                }
            }
            // Calculate free distance
            int firstpos = firstitem.PosX + firstitem.Width;
            int lastpos = lastitem.PosX;
            int freespace = lastpos - firstpos;
            foreach (PrintPosItem nitem in sorteditems.Values)
            {
                freespace = freespace - nitem.Width;
            }
            int dif = freespace / (itemcount - 1);
            foreach (PrintPosItem nitem in sorteditems.Values)
            {
                nitem.PosX = firstpos + dif;
                firstpos = nitem.PosX + nitem.Width;
            }
            foreach (BandInfo binfo in subreportedit.SelectedItemsBands.Values)
            {
                subreportedit.ReDrawBand(binfo);
            }
            subreportedit.parentcontrol.Invalidate();
        }

        private void ButgtonVerticalGapClick(object sender, EventArgs e)
        {
            //
            int maxx = int.MinValue;
            int minx = int.MaxValue;
            PrintPosItem firstitem = null;
            PrintPosItem lastitem = null;
            int totalwidth = 0;
            int itemcount = 0;
            SortedList<int, PrintPosItem> sorteditems = new SortedList<int, PrintPosItem>();
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if (nitem.PosY + nitem.Height > maxx)
                {
                    maxx = nitem.PosY + nitem.Height;
                    lastitem = nitem;
                }
                if (nitem.PosY < minx)
                {
                    minx = nitem.PosY;
                    firstitem = nitem;
                }
                totalwidth = totalwidth + nitem.Height;
                itemcount++;
            }
            if (firstitem == null)
                return;
            if (lastitem == null)
                return;
            if (firstitem == lastitem)
                return;
            foreach (PrintPosItem nitem in subreportedit.SelectedItems.Values)
            {
                if ((nitem != firstitem) && (nitem != lastitem))
                {
                    sorteditems.Add(nitem.PosY, nitem);
                }
            }
            // Calculate free distance
            int firstpos = firstitem.PosY + firstitem.Height;
            int lastpos = lastitem.PosY;
            int freespace = lastpos - firstpos;
            foreach (PrintPosItem nitem in sorteditems.Values)
            {
                freespace = freespace - nitem.Height;
            }
            int dif = freespace / (itemcount - 1);
            foreach (PrintPosItem nitem in sorteditems.Values)
            {
                nitem.PosY = firstpos + dif;
                firstpos = nitem.PosY + nitem.Height;
            }
            foreach (BandInfo binfo in subreportedit.SelectedItemsBands.Values)
            {
                subreportedit.ReDrawBand(binfo);
            }
            subreportedit.parentcontrol.Invalidate();
        }

        private void ButtonPageSetupClick(object sender, EventArgs e)
        {
            // The definition before and after the dialog: only a real change marks the report modified
            string before = SaveReportAsXmlForAI();
            if (!PageSetup.ShowPageSetup(FReport, true, FindForm()))
                return;
            if (!string.Equals(before, SaveReportAsXmlForAI(), StringComparison.Ordinal))
            {
                FReport.Modified = true;
                subreportedit.Redraw();
            }
        }
        /// <summary>
        /// Reserved hook for reporting unsaved changes; currently always returns false.
        /// </summary>
        public bool HasChanges()
        {
            return false;
        }
        private void ButtonExitClick(object sender, EventArgs e)
        {
            // Ask for saving changes
            if (OnExitClick != null)
            {
                ExitReportArgs args = new ExitReportArgs();
                OnExitClick(this, args);
                if (!args.Cancelled)
                {
                    if (args.RemoveControl)
                        Parent.Controls.Remove(this);
                }
            }
            else
            {
                if (!CheckSave())
                    return;
                Parent.Controls.Remove(this);
            }
        }
        private void PropChange(string propertyName, object propertyValue)
        {
            if (CurrentInterface == null)
                return;

            if (CurrentInterface.SelectionList.Count == 0)
                return;
            if (CurrentInterface.SelectionList.Values[0] is PrintItem)
            {
                foreach (ReportItem aitem in CurrentInterface.SelectionList.Values)
                {
                    if (aitem is Section)
                    {
                        subreportedit.Redraw();
                    }
                    else
                    {
                        subreportedit.ReDrawBand(subreportedit.BandsList[((PrintPosItem)aitem).Section.SelectionIndex]);
                    }
                }
                subreportedit.parentcontrol.Invalidate();
                subreportedit.SelectPosItem();
            }
            fundocue.RefreshList();
        }

        private void ButtonUndoClick(object sender, EventArgs e)
        {
            PerformUndo();
        }
        private void ButtonRedoClick(object sender, EventArgs e)
        {
            PerformRedo();
        }
        private void PerformUndo()
        {
            if (FReport?.UndoCue == null) return;
            if (FReport.UndoCue.UndoOperations.Count == 0) return;
            try
            {
                FReport.UndoCue.Undo(FReport);
            }
            finally
            {
                // Also after a failure: the operations already undone changed the report
                RefreshAfterUndoRedo();
            }
        }
        private void PerformRedo()
        {
            if (FReport?.UndoCue == null) return;
            if (FReport.UndoCue.RedoOperations.Count == 0) return;
            try
            {
                FReport.UndoCue.Redo(FReport);
            }
            finally
            {
                // Also after a failure: the operations already redone changed the report
                RefreshAfterUndoRedo();
            }
        }
        private void RefreshAfterUndoRedo()
        {
            // Save the currently selected object before refresh
            ReportItem selectedItem = null;
            if (CurrentInterface != null && CurrentInterface.SelectionList.Count > 0)
            {
                selectedItem = CurrentInterface.SelectionList.Values[0];
            }

            fstructure.Report = FReport;
            fdatadef.Report = FReport;
            ffields.Report = FReport;
            if (FReport.SubReports.IndexOf(CurrentSubReport) < 0)
                CurrentSubReport = FReport.SubReports[0];
            subreportedit.SetSubReport(FReport, CurrentSubReport);
            fundocue.RefreshList();
            subreportedit.ClearSelection();

            // Re-select the previously selected item if it still exists
            if (selectedItem != null)
            {
                // Try to find and re-select the item
                if (selectedItem is DatabaseInfo || selectedItem is DataInfo || selectedItem is Param)
                {
                    fdatadef.SelectItem(selectedItem);
                }
                else if (selectedItem is Section || selectedItem is SubReport)
                {
                    fstructure.SelectItem(selectedItem, false);
                }
            }

            AfterSelectDesign(this, null);
            subreportedit.parentcontrol.Invalidate();
        }
        private void UndoCue_OnUndoRedo(object sender, EventArgs e)
        {
            RefreshAfterUndoRedo();
        }
        /// <summary>
        /// Handles the Ctrl+Z and Ctrl+Y shortcuts to trigger undo and redo while a
        /// report is open, delegating all other keys to the base implementation.
        /// </summary>
        /// <param name="msg">A reference to the Windows message to process.</param>
        /// <param name="keyData">The key combination to evaluate.</param>
        /// <returns>True if the key was handled here; otherwise the base result.</returns>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (FReport != null)
            {
                if (keyData == (Keys.Control | Keys.Z))
                {
                    PerformUndo();
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Y))
                {
                    PerformRedo();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void FinishEdit()
        {
            frameproperties.inspector.FinishEdit();
        }
        private bool SaveChanges()
        {
            if (FReport == null)
                throw new Exception("Report Not readed");
            if (OnSaveClick != null)
            {
                SaveReportArgs args = new SaveReportArgs();
                OnSaveClick(this, args);
                if (args.Saved)
                {
                    SetSaved();
                }
                return args.Saved;
            }
            if ((CurrentFilename.Length == 0) && (CurrentReportSelection == null))
            {
                SaveFileDialog ndiag = new SaveFileDialog();
                ndiag.Filter = Translator.TranslateStr(704) + "|" + "*.rep";
                if (ndiag.ShowDialog() != DialogResult.OK)
                    return false;
                string nfilename = ndiag.FileName;
                FReport.SaveToFile(nfilename);
                FReport.ReportFolder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(nfilename));
                CurrentFilename = nfilename;
                SetSaved();
                AddRecentEntry(CurrentFilename);
            }
            else
            {
                if (CurrentFilename.Length > 0)
                {
                    FReport.SaveToFile(CurrentFilename);
                    SetSaved();
                    AddRecentEntry(CurrentFilename);
                }
                else
                {
                    CurrentReportSelection.Save(FReport);
                    SetSaved();
                }
            }
            return true;
        }


        // Export: a copy of the report in a file, the designer goes on editing the current one
        private void ButtonExportClick(object sender, EventArgs e)
        {
            FinishEdit();
            using (SaveFileDialog savedialog = new SaveFileDialog())
            {
                savedialog.Filter = Translator.TranslateStr(704) + "|*.rep";
                savedialog.Title = "";
                if (savedialog.ShowDialog(this.FindForm()) == DialogResult.OK)
                {
                    Report.SaveToFile(savedialog.FileName);
                    AddRecentEntry(savedialog.FileName);
                }
            }
        }

        private void ButtonSaveAsClick(object sender, EventArgs e)
        {
            SaveAs();
        }

        /// <summary>
        /// Saves the report in a file chosen by the user, which becomes the report's file: the next
        /// Save writes it, and it leaves the library entry the report was opened from.
        /// Returns false if the user cancelled.
        /// </summary>
        private bool SaveAs()
        {
            if (FReport == null)
                return false;
            FinishEdit();
            using (SaveFileDialog savedialog = new SaveFileDialog())
            {
                savedialog.Filter = Translator.TranslateStr(704) + "|*.rep";
                savedialog.Title = Translator.TranslateStr(48);
                if (CurrentFilename.Length > 0)
                    savedialog.FileName = CurrentFilename;
                else if (CurrentReportSelection != null && !string.IsNullOrEmpty(CurrentReportSelection.ReportName) &&
                    CurrentReportSelection.ReportName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0)
                    savedialog.FileName = CurrentReportSelection.ReportName;
                if (savedialog.ShowDialog(this.FindForm()) != DialogResult.OK)
                    return false;
                FReport.SaveToFile(savedialog.FileName);
                FReport.ReportFolder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(savedialog.FileName));
                CurrentFilename = savedialog.FileName;
                CurrentReportSelection = null;
                SetSaved();
                AddRecentEntry(CurrentFilename);
            }
            return true;
        }

        private void ButtonSaveClick(object sender, EventArgs e)
        {
            FinishEdit();
            SaveChanges();
        }

        private void ButtonPrintClick(object sender, EventArgs e)
        {
            try
            {
                PrintReport(false);
            }
            catch (Exception ex)
            {
                ShowExecutionError(ex);
            }
        }

        // Inspector caption (translation key) of the properties the engine names in its errors
        private static readonly Dictionary<string, int> ErrorPropertyCaptions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "Expression", 571 },
            { "PrintCondition", 614 },
            { "BeforePrint", 613 },
            { "AfterPrint", 612 },
            { "AgIniValue", 303 },
            { "AnnotationExpression", 1480 },
            { "BeginPageExpression", 618 },
            { "SkipToPage", 927 },
            { "SkipExpreH", 922 },
            { "SkipExpreV", 923 },
            { "ClearExpression", 966 },
            { "ChangeSerieExpression", 714 },
            { "GetValueCondition", 717 },
            { "SerieCaption", 1331 },
            { "Value", 194 }
        };

        /// <summary>
        /// Shows an error of the preview or the print in a standard message box (Ctrl+C copies its
        /// text), without the stack trace. When the engine names the component that failed, it is
        /// selected first, with its property in the object inspector.
        /// </summary>
        private void ShowExecutionError(Exception ex)
        {
            ReportItem item;
            string itemName;
            string propertyName;
            Exception error = FindReportError(ex, out item, out itemName, out propertyName);
            if (FReport != null && (item != null || !string.IsNullOrEmpty(itemName)))
            {
                try
                {
                    SelectReportItem(item != null ? FindDesignerItem(item) : FindDesignerItem(itemName), propertyName);
                }
                catch
                {
                    // Selecting is a help: the message is shown anyway
                }
            }
            MessageBox.Show(FindForm(), error.Message, Translator.TranslateStr(730), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // The engine's error (ReportException or ReportNamedException) in the chain of an exception, with
        // the item and the property it names; else the innermost wrapped exception
        private static Exception FindReportError(Exception ex, out ReportItem item, out string itemName, out string propertyName)
        {
            item = null;
            itemName = "";
            propertyName = "";
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                ReportException reportError = current as ReportException;
                if (reportError != null)
                {
                    item = reportError.Item;
                    propertyName = reportError.PropertyName ?? "";
                    return reportError;
                }
                ReportNamedException namedError = current as ReportNamedException;
                if (namedError != null)
                {
                    itemName = namedError.ItemName ?? "";
                    propertyName = namedError.PropertyName ?? "";
                    return namedError;
                }
            }
            Exception shown = ex;
            while ((shown is System.Reflection.TargetInvocationException || shown is AggregateException) && shown.InnerException != null)
                shown = shown.InnerException;
            return shown;
        }

        // The designer's own instance of an item: errors of a converted copy of the report
        // (ConvertToDotNetOnExecute) name items of the copy
        private ReportItem FindDesignerItem(ReportItem item)
        {
            if (item == null)
                return null;
            if (item.Report == FReport)
                return item;
            return FindDesignerItem(item.Name);
        }

        private ReportItem FindDesignerItem(string name)
        {
            if (FReport == null || string.IsNullOrEmpty(name))
                return null;
            ReportItem found;
            if (FReport.Components.TryGetValue(name, out found) || FReport.Components.TryGetValue(name.ToUpper(), out found))
                return found;
            foreach (KeyValuePair<string, ReportItem> pair in FReport.Components)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                    return pair.Value;
            }
            return null;
        }

        /// <summary>
        /// Selects an item of the report in the designer as the user would: a component (with its
        /// section and subreport) or a section in the design surface, a subreport in the structure, a
        /// connection, a dataset or a parameter in the data tab; then the property, when given and
        /// shown by the object inspector.
        /// </summary>
        private void SelectReportItem(ReportItem item, string propertyName)
        {
            if (FReport == null || item == null)
                return;
            PrintPosItem posItem = item as PrintPosItem;
            if (posItem != null || item is Section || item is SubReport)
            {
                ReportItem structureItem = posItem != null ? posItem.Section : item;
                if (structureItem == null)
                    return;
                PControl.SelectedTab = tabstruc;
                // Selecting the node that is already selected raises no event
                if (fstructure.FindSelectedNode().Tag == structureItem)
                    StructureSelectionChange(this, EventArgs.Empty);
                else
                    fstructure.SelectItem(structureItem, false);
                if (posItem != null)
                {
                    SubReport subreport = posItem.Section.SubReport;
                    if (subreport != null && subreportedit.SubReport != subreport)
                        subreportedit.SetSubReport(FReport, subreport);
                    subreportedit.SelectPrintItem(posItem);
                    subreportedit.parentcontrol.Invalidate();
                }
            }
            else if (item is DataInfo || item is DatabaseInfo || item is Param)
            {
                PControl.SelectedTab = tabdata;
                TreeNode selected = fdatadef.FindSelectedNode();
                if (selected != null && selected.Tag == item)
                    DataSelectionChange(this, EventArgs.Empty);
                else
                    fdatadef.SelectItem(item);
            }
            else
                return;
            int caption;
            if (!string.IsNullOrEmpty(propertyName) && ErrorPropertyCaptions.TryGetValue(propertyName, out caption))
                frameproperties.inspector.SelectProperty(Translator.TranslateStr(caption));
        }

        private int GetCurrentZoomIndex()
        {
            for (int i = 0; i < dropdownzoom.DropDownItems.Count; i++)
            {
                if (dropdownzoom.Text == dropdownzoom.DropDownItems[i].Text)
                    return i;

            }
            return -1;
        }
        private void ButtonZoomPlusClick(object sender, EventArgs e)
        {
            int index = GetCurrentZoomIndex();
            if (index < 0)
                return;
            index++;
            if (dropdownzoom.DropDownItems.Count > index)
                dropdownzoom.DropDownItems[index].PerformClick();
        }

        private void ButtonZoomMinusClick(object sender, EventArgs e)
        {
            int index = GetCurrentZoomIndex();

            index--;
            if (index >= 0)
                dropdownzoom.DropDownItems[index].PerformClick();
        }

        private void ButtonHideRightClick(object sender, EventArgs e)
        {
            bhideRight.Checked = !bhideRight.Checked;
            splitter1.Visible = !bhideRight.Checked;
            panelprops.Visible = !bhideRight.Checked;
        }

        private void ButtonAIChatClick(object sender, EventArgs e)
        {
            ApplyAIChatPanelVisibility();
            SaveAIChatPanelPreference();
        }

        private void ButtonSetupLibClick(object sender, EventArgs e)
        {
            LibraryConfigForm.ShowConfig(this.FindForm());
        }

        private void ButtonOpenFromLibClick(object sender, EventArgs e)
        {
            if (!CheckSave())
            {
                return;
            }

            libs.LoadFromFile(configFilenameLibs);
            ReportLibrarySelection selection = OpenFromLibraryForm.SelectReportFromLibraries(libs, OpenFromLibrary.SelectionModeType.SelectionEdit, this.FindForm());
            if (selection == null)
            {
                return;
            }
            OpenReportLibrarySelection(selection, true);
        }

        private void OpenReportFileInternal(string filename, bool updateRecentFiles)
        {
            Report nrep = new Report();
            using (System.IO.MemoryStream memstream = StreamUtil.FileToMemoryStream(filename))
            {
                memstream.Seek(0, System.IO.SeekOrigin.Begin);
                nrep.LoadFromStream(memstream);
            }
            nrep.ConvertToDotNet();
            FixReport(nrep);
            // A relative SQLite database of the report is looked for in its folder
            nrep.ReportFolder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(filename));
            Report = nrep;
            CurrentFilename = filename;
            CurrentReportSelection = null;
            SetSaved();

            if (updateRecentFiles)
            {
                AddRecentEntry(filename);
            }
        }

        private void OpenReportLibrarySelection(ReportLibrarySelection selection, bool updateRecentFiles)
        {
            Report nrep = new Report();
            System.IO.MemoryStream memstream = selection.Stream;
            memstream.Seek(0, System.IO.SeekOrigin.Begin);
            nrep.LoadFromStream(memstream);
            nrep.ConvertToDotNet();
            FixReport(nrep);
            Report = nrep;
            CurrentFilename = string.Empty;
            SetSaved();
            CurrentReportSelection = selection;

            if (updateRecentFiles)
            {
                AddRecentEntry(BuildLibraryEntry(selection));
            }
        }

        private void AddRecentEntry(string value)
        {
            recentFiles.UseString(value);
            recentFiles.Save();
            RefreshOpenMenu();
        }

        private void RefreshOpenMenu()
        {
            bopen.DropDownItems.Clear();
            bopen.DropDownItems.AddRange(openMenuBaseItems);

            bool hasRecentEntries = false;
            for (int index = 0; index < recentFiles.Entries.Count; index++)
            {
                if (!string.IsNullOrEmpty(recentFiles.Entries[index]))
                {
                    hasRecentEntries = true;
                    break;
                }
            }

            if (!hasRecentEntries)
            {
                return;
            }

            bopen.DropDownItems.Add(new ToolStripSeparator());
            for (int index = 0; index < recentFiles.Entries.Count; index++)
            {
                string entry = recentFiles.Entries[index];
                if (string.IsNullOrEmpty(entry))
                {
                    continue;
                }

                ToolStripMenuItem menuItem = new ToolStripMenuItem();
                menuItem.Text = DelphiRecentFiles.ShortenForDisplay(entry, RecentFileCaptionWidth);
                menuItem.Tag = entry;
                menuItem.Click += RecentFileClick;
                bopen.DropDownItems.Add(menuItem);
            }
        }

        private void RecentFileClick(object sender, EventArgs e)
        {
            string entry = (sender as ToolStripItem)?.Tag as string;
            if (string.IsNullOrWhiteSpace(entry))
            {
                return;
            }

            if (entry.Contains(LibraryEntrySeparator))
            {
                OpenRecentLibraryEntry(entry);
                return;
            }

            Open(entry, true);
        }

        private void OpenRecentLibraryEntry(string entry)
        {
            if (!CheckSave())
            {
                return;
            }

            string[] parts = entry.Split(new[] { LibraryEntrySeparator }, 2, StringSplitOptions.None);
            if (parts.Length != 2)
            {
                return;
            }

            libs.LoadFromFile(configFilenameLibs);
            ReportLibraryConfig config = null;
            foreach (ReportLibraryConfig item in libs)
            {
                if (string.Equals(item.Alias, parts[0], StringComparison.OrdinalIgnoreCase))
                {
                    config = item;
                    break;
                }
            }
            if (config == null)
            {
                throw new Exception("Can not find library alias: " + parts[0]);
            }

            ReportLibrarySelection selection = new ReportLibrarySelection();
            selection.ReportLibrary = config;
            selection.ReportName = parts[1];
            selection.Stream = config.ReadReport(parts[1]);
            OpenReportLibrarySelection(selection, true);
        }

        private static string BuildLibraryEntry(ReportLibrarySelection selection)
        {
            return selection.ReportLibrary.Alias + LibraryEntrySeparator + selection.ReportName;
        }

        private void majustar1_5_Click(object sender, EventArgs e)
        {
            // Modified only if a margin or a section height changed
            string before = SaveReportAsXmlForAI();
            Report.AlignSectionsTo(6);
            if (!string.Equals(before, SaveReportAsXmlForAI(), StringComparison.Ordinal))
                Report.Modified = true;
            subreportedit.Redraw();
        }

        private void mseleccionartodoslostextos_Click(object sender, EventArgs e)
        {
            subreportedit.SelectAll(true);
        }

        private void mseleccionartodo_Click(object sender, EventArgs e)
        {
            subreportedit.SelectAll(false);
        }

        /// <summary>
        /// Adds all public properties/fields of a ReportItem to a ChangeObjectOperation.
        /// Compatible with the TypeScript addComponentProperties pattern.
        /// </summary>
        internal static void AddAllPropertiesToOperation(ReportItem item, ChangeObjectOperation op)
        {
            foreach (UndoMember member in GetUndoMembers(item.GetType()))
            {
                object val;
                // Skip members that can't be read
                if (member.TryRead(item, out val))
                    op.AddProperty(member.Name, GetPropertyTypeForType(member.MemberType), val, val);
            }
        }

        /// <summary>
        /// A public read/write property or public field of a report item recorded by undo operations.
        /// </summary>
        private sealed class UndoMember
        {
            internal string Name;
            internal System.Type MemberType;
            internal System.Reflection.PropertyInfo Property;
            internal System.Reflection.FieldInfo Field;

            /// <summary>
            /// The font size: recorded as FontSize, an integer as always or a number if it has decimals.
            /// </summary>
            internal bool IsFontSize;

            /// <summary>
            /// Reads the member of an item. Lists of strings are copied, so later edits of the
            /// item do not change the value read. Returns false if it can not be read.
            /// </summary>
            internal bool TryRead(ReportItem item, out object value)
            {
                try
                {
                    value = Property != null ? Property.GetValue(item) : Field.GetValue(item);
                }
                catch
                {
                    value = null;
                    return false;
                }
                Strings strings = value as Strings;
                if (strings != null)
                    value = strings.Clone();
                if (IsFontSize)
                {
                    double size = (double)value;
                    if (size == Math.Floor(size))
                        value = (short)size;
                }
                return true;
            }
        }

        private static List<UndoMember> GetUndoMembers(System.Type type)
        {
            var members = new List<UndoMember>();
            foreach (var pi in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (!pi.CanRead || !pi.CanWrite) continue;
                if (pi.GetIndexParameters().Length > 0) continue;
                if (!IsSerializableType(pi.PropertyType)) continue;
                // The whole size with its decimals, not each one of its parts
                if ((pi.Name == "FontSize" || pi.Name == "FontSizeHundredths") && type.GetProperty("FontSizeDecimal") != null) continue;
                if (pi.Name == "FontSizeDecimal")
                {
                    members.Add(new UndoMember() { Name = "FontSize", MemberType = pi.PropertyType, Property = pi, IsFontSize = true });
                    continue;
                }
                members.Add(new UndoMember() { Name = pi.Name, MemberType = pi.PropertyType, Property = pi });
            }
            foreach (var fi in type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (!IsSerializableType(fi.FieldType)) continue;
                members.Add(new UndoMember() { Name = fi.Name, MemberType = fi.FieldType, Field = fi });
            }
            return members;
        }

        /// <summary>
        /// Model state of a report item captured before an edit (see <see cref="CaptureUndoState"/>).
        /// </summary>
        internal sealed class UndoItemState
        {
            /// <summary>The captured item.</summary>
            internal ReportItem Item;
            /// <summary>Name of the item when it was captured.</summary>
            internal string Name;
            /// <summary>Value of every member recorded by undo operations, by member name.</summary>
            internal Dictionary<string, object> Values;
        }

        /// <summary>
        /// Captures the model values of every member of an item that undo operations record, to
        /// record later (<see cref="AddUndoChanges"/>) the ones an edit changed.
        /// </summary>
        internal static UndoItemState CaptureUndoState(ReportItem item)
        {
            var state = new UndoItemState()
            {
                Item = item,
                Name = item.Name,
                Values = new Dictionary<string, object>(StringComparer.Ordinal)
            };
            foreach (UndoMember member in GetUndoMembers(item.GetType()))
            {
                object value;
                if (member.TryRead(item, out value))
                    state.Values[member.Name] = value;
            }
            return state;
        }

        /// <summary>
        /// Records in the undo cue of the report the members of the item changed since
        /// <paramref name="state"/> was captured, with their model values (and types) before and
        /// after the change, never the text or units shown by the inspector. A changed name is
        /// recorded as a rename. The operations go to group <paramref name="groupId"/>, a new group
        /// (returned in it) when it is zero or less. Returns true if something was recorded.
        /// </summary>
        internal static bool AddUndoChanges(BaseReport report, UndoItemState state, ref int groupId)
        {
            if (report == null || report.UndoCue == null || state == null)
                return false;
            ReportItem item = state.Item;
            bool recorded = false;
            if (!string.Equals(item.Name, state.Name, StringComparison.Ordinal))
            {
                if (groupId <= 0)
                    groupId = report.UndoCue.GetGroupId();
                var rename = new ChangeObjectOperation(OperationType.Rename, groupId);
                rename.ComponentName = item.Name;
                rename.ComponentClass = item.ClassName;
                rename.OldParentName = state.Name;
                report.UndoCue.AddOperation(rename, report);
                recorded = true;
            }
            ChangeObjectOperation op = null;
            foreach (UndoMember member in GetUndoMembers(item.GetType()))
            {
                // A new name is a rename, recorded above
                if (member.Name == "Name")
                    continue;
                object oldValue;
                object newValue;
                if (!state.Values.TryGetValue(member.Name, out oldValue))
                    continue;
                if (!member.TryRead(item, out newValue))
                    continue;
                if (SameUndoValue(oldValue, newValue))
                    continue;
                if (op == null)
                {
                    if (groupId <= 0)
                        groupId = report.UndoCue.GetGroupId();
                    op = new ChangeObjectOperation(OperationType.Modify, groupId);
                    op.ComponentName = item.Name;
                    op.ComponentClass = item.ClassName;
                }
                System.Type membertype = member.IsFontSize && oldValue is short && newValue is short ? typeof(short) : member.MemberType;
                op.AddProperty(member.Name, GetPropertyTypeForType(membertype), oldValue, newValue);
            }
            if (op != null)
            {
                report.UndoCue.AddOperation(op, report);
                recorded = true;
            }
            return recorded;
        }

        private static bool SameUndoValue(object a, object b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            Strings stringsA = a as Strings;
            Strings stringsB = b as Strings;
            if (stringsA != null || stringsB != null)
                return stringsA != null && stringsB != null && string.Equals(stringsA.Text, stringsB.Text, StringComparison.Ordinal);
            byte[] bytesA = a as byte[];
            byte[] bytesB = b as byte[];
            if (bytesA != null || bytesB != null)
                return bytesA != null && bytesB != null && System.Linq.Enumerable.SequenceEqual(bytesA, bytesB);
            if (a is Variant && b is Variant)
            {
                Variant variantA = (Variant)a;
                Variant variantB = (Variant)b;
                if (variantA.VarType != variantB.VarType)
                    return false;
                try
                {
                    return variantA.Equals(variantB);
                }
                catch
                {
                    return string.Equals(variantA.ToString(), variantB.ToString(), StringComparison.Ordinal);
                }
            }
            return a.Equals(b);
        }

        internal static bool IsSerializableType(System.Type t)
        {
            // Lists of strings (label texts in every language, parameter lists...)
            if (t == typeof(Strings))
                return true;
            if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte))
                return true;
            if (t == typeof(double) || t == typeof(float) || t == typeof(decimal))
                return true;
            if (t == typeof(string))
                return true;
            if (t == typeof(bool))
                return true;
            if (t == typeof(DateTime))
                return true;
            if (t == typeof(byte[]))
                return true;
            if (t == typeof(Variant))
                return true;
            if (t.IsEnum)
                return true;
            return false;
        }

        internal static PropertyType GetPropertyTypeForType(System.Type t)
        {
            if (t == typeof(Strings))
                return PropertyType.StringArray;
            if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte))
                return PropertyType.Integer;
            if (t == typeof(double) || t == typeof(float) || t == typeof(decimal))
                return PropertyType.Number;
            if (t == typeof(string))
                return PropertyType.String;
            if (t == typeof(bool))
                return PropertyType.Boolean;
            if (t == typeof(DateTime))
                return PropertyType.Date;
            if (t == typeof(byte[]))
                return PropertyType.Binary;
            if (t == typeof(Variant))
                return PropertyType.Variant;
            if (t.IsEnum)
                return PropertyType.Integer;
            return PropertyType.String;
        }
    }
}
