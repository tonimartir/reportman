using Reportman.Drawing;
using SharpDX;
using SharpDX.Direct2D1;
using SharpDX.DirectWrite;
using SharpDX.Mathematics.Interop;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Reportman.Drawing.Windows
{

    /// <summary>
    /// Holds the positioned glyphs that share a single text baseline, from left to right,
    /// and the reading direction of the line.
    /// </summary>
    public class TGlyphLine
    {
        /// <summary>
        /// The baseline Y position of the line.
        /// </summary>
        public float BaselineY;
        /// <summary>
        /// List of glyph positions on this line.
        /// </summary>
        public List<TGlyphPos> Glyphs = new List<TGlyphPos>();
        /// <summary>
        /// Indicates if the line text layout is Right-to-Left.
        /// </summary>
        public bool IsRTL;
        // The left edge of each run and how many glyphs it has, from left to right
        private readonly List<KeyValuePair<float, int>> _runs = new List<KeyValuePair<float, int>>();

        /// <summary>
        /// Initializes a new instance of the <see cref="TGlyphLine"/> class with a baseline and RTL flag.
        /// </summary>
        /// <param name="baselineY">The baseline Y-coordinate.</param>
        /// <param name="isRTL">True if Right-To-Left layout.</param>
        public TGlyphLine(float baselineY, bool isRTL)
        {
            BaselineY = baselineY;
            IsRTL = isRTL;
        }

        /// <summary>
        /// Adds a run BY ITS POSITION, NOT IN THE ORDER IT COMES. DirectWrite gives the runs of a line in
        /// reading order: of an Arabic phrase inside an English text split in several runs (some words in
        /// bold, or in a fallback font), the first word is the one on the right. Added one after another,
        /// the words of the phrase came out in the opposite order.
        /// </summary>
        /// <param name="left">The left edge of the run.</param>
        /// <param name="glyphs">The glyphs of the run, from left to right.</param>
        internal void AddRun(float left, List<TGlyphPos> glyphs)
        {
            // Of the sum of the widths of the glyphs of a run, in DIPs
            const float TOLERANCE = 0.05f;
            int index = 0;
            int i = 0;
            // A run without width goes after the one in its place in a left to right line
            while (i < _runs.Count && (_runs[i].Key < left - TOLERANCE || (!IsRTL && _runs[i].Key <= left + TOLERANCE)))
                index += _runs[i++].Value;
            _runs.Insert(i, new KeyValuePair<float, int>(left, glyphs.Count));
            Glyphs.InsertRange(index, glyphs);
        }
    }

    /// <summary>
    /// Cache that maps a DirectWrite font face native pointer to its resolved font
    /// family name, avoiding repeated name-table lookups.
    /// </summary>
    public class TFontFaceCache : Dictionary<IntPtr, string> { }

    /// <summary>
    /// Custom DirectWrite text renderer that does not draw, but instead captures glyph
    /// indices, advances, offsets and per-run formatting into glyph and line lists for
    /// measuring text extents and feeding the metafile.
    /// </summary>
    public class TTextExtentRenderer : TextRendererBase
    {
        private const float DIP_TO_TWIPS_FACTOR = 15.0f;

        private string _originalText;
        private int TextLength;
        /// <summary>
        /// The font face reference.
        /// </summary>
        public FontFace _fontFace;
        private TFontFaceCache _fontFamilyCache = new TFontFaceCache();
        private List<HtmlFormatRun> _htmlRuns;
        private readonly Dictionary<IntPtr, uint> _faceKeys = new Dictionary<IntPtr, uint>();
        /// <summary>
        /// The key of the face (<see cref="FontUtils.GetFaceKey"/>) that GDI selects for a family and a
        /// style, bold (1) and italic (2).
        /// </summary>
        internal Func<string, int, uint> GdiFaceKey;
        /// <summary>
        /// The style the text was asked for with: bold (1) and italic (2).
        /// </summary>
        internal int RequestedStyle;
        private bool _paragraphIsRTL;
        private bool _paragraphDirectionDetected = false;

        /// <summary>
        /// Gets the captured list of glyph positions.
        /// </summary>
        public List<TGlyphPos> GlyphPositions { get; } = new List<TGlyphPos>();
        /// <summary>
        /// Gets the list of lines containing positioned glyphs.
        /// </summary>
        public List<TGlyphLine> Lines { get; } = new List<TGlyphLine>();

        /// <summary>
        /// Initializes a new instance of the <see cref="TTextExtentRenderer"/> class with original text and optional HTML runs.
        /// </summary>
        /// <param name="originalText">The raw string to render.</param>
        /// <param name="htmlRuns">Optional HTML format run definitions.</param>
        public TTextExtentRenderer(string originalText, List<HtmlFormatRun> htmlRuns = null)
        {
            _originalText = originalText;
            TextLength = originalText.Length;
            _htmlRuns = htmlRuns;
        }

        private TGlyphLine GetLineByBaseline(float baselineY)
        {
            foreach (var line in Lines)
            {
                if (Math.Abs(line.BaselineY - baselineY) < 0.01f)
                    return line;
            }

            var newLine = new TGlyphLine(baselineY, _paragraphIsRTL);
            Lines.Add(newLine);
            return newLine;
        }

        private string GetFontFamily(FontFace fontFace)
        {
            if (fontFace == null) return string.Empty;

            IntPtr ptr = fontFace.NativePointer;
            if (_fontFamilyCache.TryGetValue(ptr, out string cached))
                return cached;

            string familyName = FontUtils.GetFontFamilyFromFontFace(fontFace);
            _fontFamilyCache[ptr] = familyName;
            return familyName;
        }

        /// <summary>
        /// THE STYLE THAT GIVES THE FACE OF A GLYPH. DirectWrite takes the letters a font does not have
        /// from another one, and the PDF and GDI ask for it again by its name with the style of the text,
        /// which can be another font: Arial Italic has no Arabic, Arial does, and its glyphs were drawn
        /// with Arial Italic, as other letters (as rpinfoprovgdi.pas SetGlyphFace).
        /// </summary>
        /// <param name="pos">The glyph.</param>
        /// <param name="faceKey">The key of the face DirectWrite took for it.</param>
        private void SetGlyphFace(ref TGlyphPos pos, uint faceKey)
        {
            if (GdiFaceKey == null || faceKey == 0 || string.IsNullOrEmpty(pos.FontFamily))
                return;
            int style = (RequestedStyle | (pos.Bold ? 1 : 0) | (pos.Italic ? 2 : 0)) & 3;
            foreach (int faceStyle in TGlyphPos.FaceStyles[style])
            {
                if (GdiFaceKey(pos.FontFamily, faceStyle) != faceKey)
                    continue;
                if (faceStyle != style)
                {
                    pos.FaceStyle = faceStyle;
                    pos.HasFaceStyle = true;
                }
                return;
            }
        }

        /// <summary>
        /// Callback method to draw a glyph run, capturing details about fonts, layout direction, and styling.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <param name="baselineOriginX">The baseline X origin.</param>
        /// <param name="baselineOriginY">The baseline Y origin.</param>
        /// <param name="measuringMode">The measuring mode.</param>
        /// <param name="glyphRun">The glyph run details.</param>
        /// <param name="glyphRunDescription">The glyph run description.</param>
        /// <param name="clientDrawingEffect">The drawing effect.</param>
        /// <returns>Result of the operation.</returns>
        public override Result DrawGlyphRun(
            object clientDrawingContext,
            float baselineOriginX,
            float baselineOriginY,
            MeasuringMode measuringMode,
            GlyphRun glyphRun,
            GlyphRunDescription glyphRunDescription,
            ComObject clientDrawingEffect)
        {
            bool runIsRTL = (glyphRun.BidiLevel % 2) == 1;

            // Detect paragraph direction from the first run
            if (!_paragraphDirectionDetected)
            {
                _paragraphIsRTL = runIsRTL;
                _paragraphDirectionDetected = true;
            }

            var line = GetLineByBaseline(baselineOriginY);

            var glyphList = new List<TGlyphPos>();
            int glyphCount = glyphRun.Indices.Length;
            int clusterIndexCount = glyphRunDescription.Text.Length;
            var clusterDic = new  SortedList<int, int>();

            // Leer ClusterMap desde IntPtr
            ushort[] clusterMap = new ushort[clusterIndexCount];
            // if (glyphRunDescription.ClusterMap != IntPtr.Zero && count > 0)
                Utilities.Read(glyphRunDescription.ClusterMap, clusterMap, 0, clusterIndexCount);
            //Marshal.Copy(glyphRunDescription.ClusterMap, (short[])(object)clusterMap, 0, count);
            for (int i = 0;i<clusterIndexCount;i++)
            {
                var firstGlyph = clusterMap[i];
                if (!clusterDic.ContainsKey(firstGlyph))
                    clusterDic.Add(firstGlyph, i);
            }
            int currentCluster = 0;
            IntPtr facePointer = glyphRun.FontFace.NativePointer;
            if (!_faceKeys.TryGetValue(facePointer, out uint faceKey))
            {
                faceKey = FontUtils.GetFaceKey(glyphRun.FontFace);
                _faceKeys[facePointer] = faceKey;
            }
            for (int i = 0; i < glyphCount; i++)
            {
                if (clusterDic.ContainsKey(i))
                {
                    currentCluster = clusterDic[i];
                }
                int textIndex = glyphRunDescription.TextPosition + currentCluster;
                var pos = new TGlyphPos
                {
                    GlyphIndex = glyphRun.Indices[i],
                    XAdvance = glyphRun.Advances != null ? (int)Math.Round(glyphRun.Advances[i] * DIP_TO_TWIPS_FACTOR) : 0,
                    YAdvance = 0,
                    Cluster = currentCluster,
                    LineCluster = textIndex
                };
                if (pos.LineCluster>=TextLength)
                {
                    throw new Exception("Cluster out of range");
                }
                else
                {
                    if (pos.LineCluster == TextLength)
                    {
                        pos.CharCode = (char)0;
                    } else
                    {
                        pos.CharCode = _originalText[pos.LineCluster];
                    }
                }

                if (glyphRun.Offsets != null)
                {
                    var off = glyphRun.Offsets[i];
                    // advanceOffset goes in the reading direction: to the left only in RTL runs
                    // (12-10-2026, as RpDirectWriteRenderer.pas). Negated for every run, the marks
                    // of LTR runs (combining accents, Devanagari) moved to the wrong side.
                    pos.XOffset = (int)Math.Round((runIsRTL ? -off.AdvanceOffset : off.AdvanceOffset) * DIP_TO_TWIPS_FACTOR);
                    pos.YOffset = (int)Math.Round(off.AscenderOffset * DIP_TO_TWIPS_FACTOR);
                }
                if (_fontFace != glyphRun.FontFace)
                {
                    pos.FontFamily = GetFontFamily(glyphRun.FontFace);
                }

                if (_htmlRuns != null && _htmlRuns.Count > 0)
                {
                    int currentLength = 0;
                    foreach (var run in _htmlRuns)
                    {
                        currentLength += run.Text.Length;
                        if (pos.LineCluster < currentLength)
                        {
                            pos.Bold = run.Bold;
                            pos.Italic = run.Italic;
                            pos.Underline = run.Underline;
                            pos.StrikeOut = run.StrikeOut;
                            if (string.IsNullOrEmpty(pos.FontFamily) || _fontFace == glyphRun.FontFace)
                                pos.FontFamily = run.FontFamily;
                            pos.HasFontSize = run.HasFontSize;
                            pos.FontSize = run.FontSize;
                            pos.Color = run.Color;
                            pos.HasColor = run.HasColor;
                            pos.BackColor = run.BackColor;
                            pos.HasBackColor = run.HasBackColor;
                            break;
                        }
                    }
                }

                SetGlyphFace(ref pos, faceKey);
                glyphList.Add(pos);
                GlyphPositions.Add(pos);
            }

            // The origin of a right to left run is its right edge
            float left = baselineOriginX;
            if (runIsRTL)
            {
                glyphList.Reverse();
                if (glyphRun.Advances != null)
                    foreach (float advance in glyphRun.Advances)
                        left -= advance;
            }
            line.AddRun(left, glyphList);

            return Result.Ok;
        }


        /// <summary>
        /// Callback method to draw an underline. Captured but no operation performed.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <param name="baselineOriginX">The baseline X origin.</param>
        /// <param name="baselineOriginY">The baseline Y origin.</param>
        /// <param name="underline">The underline structure details.</param>
        /// <param name="clientDrawingEffect">The drawing effect.</param>
        /// <returns>Result of the operation.</returns>
        public override Result DrawUnderline(object clientDrawingContext, float baselineOriginX, float baselineOriginY,
            ref Underline underline, ComObject clientDrawingEffect)
        {
            return Result.Ok;
        }

        /// <summary>
        /// Callback method to draw a strikethrough. Captured but no operation performed.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <param name="baselineOriginX">The baseline X origin.</param>
        /// <param name="baselineOriginY">The baseline Y origin.</param>
        /// <param name="strikethrough">The strikethrough structure details.</param>
        /// <param name="clientDrawingEffect">The drawing effect.</param>
        /// <returns>Result of the operation.</returns>
        public override Result DrawStrikethrough(object clientDrawingContext, float baselineOriginX, float baselineOriginY,
            ref Strikethrough strikethrough, ComObject clientDrawingEffect)
        {
            return Result.Ok;
        }

        /// <summary>
        /// Callback method to draw an inline object. Captured but no operation performed.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <param name="originX">The X origin.</param>
        /// <param name="originY">The Y origin.</param>
        /// <param name="inlineObject">The inline object reference.</param>
        /// <param name="isSideways">Whether the object is sideways.</param>
        /// <param name="isRightToLeft">Whether the object layout is RTL.</param>
        /// <param name="clientDrawingEffect">The drawing effect.</param>
        /// <returns>Result of the operation.</returns>
        public override Result DrawInlineObject(object clientDrawingContext, float originX, float originY,
            InlineObject inlineObject, bool isSideways, bool isRightToLeft, ComObject clientDrawingEffect)
        {
            return Result.Ok;
        }

        /// <summary>
        /// Checks if pixel snapping is disabled.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <returns>False by default.</returns>
        public override bool IsPixelSnappingDisabled(object clientDrawingContext)
        {
            return false;
        }

        /// <summary>
        /// Retrieves the current transform matrix.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <returns>An identity transform matrix.</returns>
        public override RawMatrix3x2 GetCurrentTransform(object clientDrawingContext)
        {
            return new RawMatrix3x2 { M11 = 1f, M22 = 1f };
        }

        /// <summary>
        /// Gets the pixels per DIP setting.
        /// </summary>
        /// <param name="clientDrawingContext">The drawing context.</param>
        /// <returns>Always 1.0f.</returns>
        public override float GetPixelsPerDip(object clientDrawingContext)
        {
            return 1f;
        }
    }

    /// <summary>
    /// Helper methods for reading raw OpenType font tables, in particular extracting the
    /// font family name (name ID 1) directly from a DirectWrite font face's 'name' table.
    /// </summary>
    public static class FontUtils
    {
        private const uint NAME_TABLE_TAG = 0x656D616E; // 'eman' en little endian invertido
        private const uint HEAD_TABLE_TAG = 0x64616568; // 'head'

        /// <summary>
        /// Identifies the font file of a face: two faces of a family (Arial and Arial Italic) have
        /// different keys, and the instances of a variable font the same one, whose glyphs are the same.
        /// </summary>
        /// <param name="fontFace">The DirectWrite FontFace.</param>
        /// <returns>The key, 0 when the font has no head table.</returns>
        public static uint GetFaceKey(FontFace fontFace)
        {
            if (fontFace == null)
                return 0;
            if (!fontFace.TryGetFontTable((int)HEAD_TABLE_TAG, out var tableData, out IntPtr tableContext) || tableData.Pointer == IntPtr.Zero)
                return 0;
            try
            {
                // FNV-1a of the table, which has the checksum of the whole font
                byte[] head = new byte[tableData.Size];
                Marshal.Copy(tableData.Pointer, head, 0, head.Length);
                uint hash = 2166136261;
                unchecked
                {
                    foreach (byte b in head)
                        hash = (hash ^ b) * 16777619;
                    hash = (hash ^ (uint)(fontFace.Index & 0xFF)) * 16777619;
                }
                return hash;
            }
            finally
            {
                fontFace.ReleaseFontTable(tableContext);
            }
        }

        private static ushort SwapWord(ushort value) => (ushort)(((value & 0xFF) << 8) | (value >> 8));

        private static void SwapUTF16Bytes(IntPtr ptr, int lengthInBytes)
        {
            for (int i = 0; i < lengthInBytes; i += 2)
            {
                byte b0 = Marshal.ReadByte(ptr, i);
                byte b1 = Marshal.ReadByte(ptr, i + 1);
                Marshal.WriteByte(ptr, i, b1);
                Marshal.WriteByte(ptr, i + 1, b0);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NameTableHeader
        {
            public ushort formatSelector;
            public ushort count;
            public ushort stringOffset;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NameRecord
        {
            public ushort platformID;
            public ushort encodingID;
            public ushort languageID;
            public ushort nameID;
            public ushort length;
            public ushort offset;
        }

        /// <summary>
        /// Retrieves the font family name directly from the 'name' table of the specified DirectWrite font face.
        /// </summary>
        /// <param name="fontFace">The DirectWrite FontFace to extract the family name from.</param>
        /// <returns>The resolved font family name, or an empty string if not found.</returns>
        public static string GetFontFamilyFromFontFace(FontFace fontFace)
        {
            if (fontFace == null)
                return string.Empty;

            if (!fontFace.TryGetFontTable((int)NAME_TABLE_TAG, out var tableData, out IntPtr tableContext) || tableData.Pointer == IntPtr.Zero)
                return string.Empty;

            try
            {
                int tableSize = tableData.Size;
                if (tableSize < Marshal.SizeOf<NameTableHeader>())
                    return string.Empty;

                // Leer header
                NameTableHeader header = Marshal.PtrToStructure<NameTableHeader>(tableData.Pointer);
                ushort recordCount = SwapWord(header.count);
                ushort stringOffset = SwapWord(header.stringOffset);

                IntPtr recordsBasePtr = IntPtr.Add(tableData.Pointer, Marshal.SizeOf<NameTableHeader>());

                for (int i = 0; i < recordCount; i++)
                {
                    IntPtr currentRecordPtr = IntPtr.Add(recordsBasePtr, i * Marshal.SizeOf<NameRecord>());
                    if (currentRecordPtr.ToInt64() + Marshal.SizeOf<NameRecord>() > tableData.Pointer.ToInt64() + tableSize)
                        break;

                    NameRecord record = Marshal.PtrToStructure<NameRecord>(currentRecordPtr);

                    if (SwapWord(record.nameID) != 1)
                        continue; // Solo NameID = 1 (Font Family)

                    ushort platformID = SwapWord(record.platformID);
                    ushort encodingID = SwapWord(record.encodingID);

                    if (!(platformID == 0 || (platformID == 3 && (encodingID == 1 || encodingID == 10))))
                        continue; // Solo Unicode/Windows Unicode

                    ushort lengthInBytes = SwapWord(record.length);
                    ushort offset = SwapWord(record.offset);
                    IntPtr strPtr = IntPtr.Add(tableData.Pointer, stringOffset + offset);

                    if (strPtr.ToInt64() + lengthInBytes > tableData.Pointer.ToInt64() + tableSize)
                        continue;

                    // Copiar y swap
                    byte[] buffer = new byte[lengthInBytes];
                    Marshal.Copy(strPtr, buffer, 0, lengthInBytes);

                    GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    try
                    {
                        SwapUTF16Bytes(handle.AddrOfPinnedObject(), lengthInBytes);
                        return Marshal.PtrToStringUni(handle.AddrOfPinnedObject(), lengthInBytes / 2);
                    }
                    finally
                    {
                        handle.Free();
                    }
                }
            }
            finally
            {
                fontFace.ReleaseFontTable(tableContext);
            }

            return string.Empty;
        }
    }
}
