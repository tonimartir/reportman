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

using Reportman.Drawing.Windows;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Reportman.Drawing
{

    class FontInfoGDI : FontInfoProvider, IDisposable
    {
        const int TTF_PRECISION = 1000;
        private Bitmap FBitmap;
        private Graphics gr;
        private static object tflag = 2;
        private SortedList Fonts;
        private Font font;
        private FontFamily family;
        private FontStyle fontstyle;
        private float dpix;
        private string currentfont;
        public static SortedList<string, SortedList<ulong, int>> KerningsCache;
        public static SortedList<string, SortedList<char, GlyphInfo>> WidthsCache;

        private IntPtr hDC;
        public FontInfoGDI()
        {
            currentfont = "";
            FBitmap = new Bitmap(100, 100, PixelFormat.Format32bppArgb);
            // FBitmap.SetResolution(600f, 600f);
            dpix = FBitmap.HorizontalResolution;
            gr = Graphics.FromImage(FBitmap);
            hDC = gr.GetHdc();
            Fonts = new SortedList();
        }
        public override MemoryStream GetFontStream(TTFontData data)
        {
            //    return new MemoryStream(data.FontData.Data);
            Dictionary<int, int[]> glyps = new Dictionary<int, int[]>();
            foreach (var info in data.glyphsInfo.Values)
            {
                double width = info.Width;
                int gl = info.Glyph;
                char xchar = info.Char;
                glyps[gl] = new int[] { gl, (int)Math.Round(width), (int)xchar };
            }
            foreach (char xchar in data.Glyphs.Keys)
            {
                int gl = data.Glyphs[xchar];
                if (!data.glyphsInfo.ContainsKey(gl))
                {
                    double width = data.Widths[xchar];
                    if (!glyps.ContainsKey(gl))
                        glyps[gl] = new int[] { gl, (int)Math.Round(width), (int)xchar };
                }
            }
            TrueTypeFontSubSet subset = new TrueTypeFontSubSet(
                data.PostcriptName, data.FontData.Data,
                glyps, data.FontData.DirectoryOffset);
            byte[] nresult = subset.Execute();
            data.FontProgramIsSubset = subset.Subsetted;

            return new MemoryStream(nresult);
        }

        public void SelectFont(PDFFont pdffont)
        {
            string fontname = "";
            if (pdffont.Italic)
                fontname = fontname + "I";
            else
                fontname = fontname + "i";
            if (pdffont.Bold)
                fontname = fontname + "B";
            else
                fontname = fontname + "b";
            fontname = fontname + "_____" + pdffont.WFontName;
            if (currentfont == fontname)
                return;
            currentfont = fontname;
            int index = Fonts.IndexOfKey(fontname);
            if (index >= 0)
                font = (Font)Fonts[fontname];
            else
            {
                fontstyle = System.Drawing.FontStyle.Regular;
                if (pdffont.Italic)
                    fontstyle = fontstyle | System.Drawing.FontStyle.Italic;
                if (pdffont.Bold)
                    fontstyle = fontstyle | System.Drawing.FontStyle.Bold;

                Font afont = new Font(pdffont.WFontName, TTF_PRECISION, fontstyle, System.Drawing.GraphicsUnit.Point);
                family = afont.FontFamily;
                Fonts.Add(fontname, afont);
                font = afont;
            }
        }
        public void Dispose()
        {
            gr.ReleaseHdc();

        }
        [DllImport("gdi32.dll")]
        static extern uint GetFontData(IntPtr hdc, uint dwTable, uint dwOffset,
           [Out] byte[] lpvBuffer, uint cbData);

        public void ReadFontData(TTFontData fontData)
        {
            Monitor.Enter(tflag);
            try
            {
                string nfam = fontData.FontFamily.ToUpper();
                if (fontData.IsBold)
                    nfam = nfam + "__b__";
                if (fontData.IsItalic)
                    nfam = nfam + "__i__";
                if (TTFontData.FontDatas == null)
                    TTFontData.FontDatas = new SortedList<string, AdvFontData>();
                if (TTFontData.FontDatas.IndexOfKey(nfam) >= 0)
                {
                    fontData.FontData = TTFontData.FontDatas[nfam];
                }
                else
                {
                    uint directoryOffset = 0;
                    byte[] fontCollectionBuffer = new byte[4];
                    uint dwTable = 0x66637474;
                    uint asize = GetFontData(hDC, 0x66637474, 0,
                        fontCollectionBuffer, 4);
                    string header = System.Text.ASCIIEncoding.ASCII.GetString(fontCollectionBuffer);
                    if (header != "ttcf")
                    {
                        dwTable = 0;
                    }
                    asize = GetFontData(hDC, dwTable, 0,
                        null, 0);
                    // uint asize = GetFontData(hDC, 0, 0,
                    //     null, 0);
                    //if ((asizeFull - asize)>0)
                    //{
                    //    directoryOffset = asizeFull - asize;
                    //}
                    if (asize > 0)
                    {
                        // Gets the raw data of the font
                        byte[] abyte = new byte[asize];
                        fontData.FontData = new AdvFontData();
                        fontData.FontData.DirectoryOffset = directoryOffset;
                        uint aresult = GetFontData(hDC, dwTable, 0, abyte, asize);
                        //if GDI_ERROR=GetFontData(adc,0,0,data.FontData.Memory,asize) then
                        //    RaiseLastOSError;
                        fontData.FontData.Data = abyte;
                        TTFontData.FontDatas.Add(nfam, fontData.FontData);
                    }
                }
            }
            finally
            {
                Monitor.Exit(tflag);
            }
        }
        public override void FillFontData(PDFFont pdfFont, TTFontData fontData)
        {
            SelectFont(pdfFont);
            // The family GDI+ selected, as rpinfoprovgdi.pas (otmpFamilyName), not the name the
            // report asks for: a name it does not know, such as "[FontFamily: Name=Arial]" saved by
            // the old designer, selects another family (Microsoft Sans Serif), and its program is
            // the one embedded
            fontData.PostcriptName = font.FontFamily.Name.Replace(" ", "");
            if (pdfFont.Bold)
            {
                if (pdfFont.Italic)
                {
                    fontData.PostcriptName = fontData.PostcriptName + ",BoldItalic";
                    // Part of the key of the font program (ReadFontData): without it, the bold and the
                    // bold italic of a family shared the program of the first one of them asked for
                    fontData.IsItalic = true;
                }
                else
                {
                    fontData.PostcriptName = fontData.PostcriptName + ",Bold";
                }
                fontData.IsBold = true;
            }
            else
            {
                if (pdfFont.Italic)
                {
                    fontData.PostcriptName = fontData.PostcriptName + ",Italic";
                    fontData.IsItalic = true;
                }
            }
            fontData.FontFamily = pdfFont.WFontName;
            fontData.Type1 = false;
            fontData.IsUnicode = true;
            fontData.FontStretch = "/Normal";
            fontData.Encoding = "WinAnsiEncoding";
            fontData.HaveKerning = false;
            fontData.EmHeight = family.GetEmHeight(fontstyle);
            fontData.LineSpacing = (int)Math.Round(1000.0 * family.GetLineSpacing(fontstyle) / fontData.EmHeight);
            fontData.Ascent = (int)Math.Round(1000.0 * family.GetCellAscent(fontstyle) / fontData.EmHeight);
            fontData.Descent = -(int)Math.Round(1000.0 * family.GetCellDescent(fontstyle) / fontData.EmHeight);
            fontData.Leading = fontData.LineSpacing - fontData.Ascent + fontData.Descent;



            //double multipli=(double)1.0*72/(double)dpix*(double)0.72);
            //data.FontWeight:=potm^.otmTextMetrics.tmWeight;
            //dataData.FontBBox.Left = Math.Round(data.FontBBox.Left*multipli);
            //fontData.FontBBox.Right = Round(data.FontBBox.Right*multipli);
            //data.FontBBox.Bottom:=Round(data.FontBBox.Bottom*multipli);
            //data.FontBBox.Top:=Round(data.FontBBox.Top*multipli);

            Font ft = (Font)font.Clone();
            IntPtr hFt = ft.ToHfont();
            SelectObject(hDC, hFt);
            if (fontData.Embedded)
            {
                ReadFontData(fontData);
            }
            // Assign widths list
            Monitor.Enter(tflag);
            try
            {
                if (WidthsCache == null)
                    WidthsCache = new SortedList<string, SortedList<char, GlyphInfo>>();
                if (WidthsCache.IndexOfKey(fontData.PostcriptName) < 0)
                {
                    SortedList<char, GlyphInfo> nlist = new SortedList<char, GlyphInfo>();
                    WidthsCache.Add(fontData.PostcriptName, nlist);
                    fontData.CacheWidths = nlist;
                }
                else
                    fontData.CacheWidths = WidthsCache[fontData.PostcriptName];
            }
            finally
            {
                Monitor.Exit(tflag);
            }



            GcpFlags nflags = GetFontLanguageInfo(hDC);
            fontData.HaveKerning = (nflags & GcpFlags.UseKerning) > 0;
            if (fontData.HaveKerning)
            {
                Monitor.Enter(tflag);
                try
                {
                    if (KerningsCache == null)
                        KerningsCache = new SortedList<string, SortedList<ulong, int>>();
                    if (KerningsCache.IndexOfKey(fontData.PostcriptName) >= 0)
                        fontData.Kernings = KerningsCache[fontData.PostcriptName];
                    else
                    {
                        uint MAX_KER = 50000;
                        SortedList<ulong, int> nkernin = new SortedList<ulong, int>();
                        KERNINGPAIR[] kerarray = new KERNINGPAIR[MAX_KER];
                        GCHandle kerHnd = GCHandle.Alloc(kerarray, GCHandleType.Pinned);
                        try
                        {
                            uint numkernings = GetKerningPairs(hDC, MAX_KER, kerHnd.AddrOfPinnedObject());
                            for (uint i = 0; i < numkernings; i++)
                            {
                                //string nkey = kerarray[i].wFirst.ToString("00000") +
                                //    kerarray[i].wSecond.ToString("00000");
                                ulong nkey = (ulong)(kerarray[i].wFirst << 32) + (ulong)kerarray[i].wSecond;
                                if (nkernin.IndexOfKey(nkey) < 0)
                                {
                                    int amount = (int)Math.Round((double)-kerarray[i].iKernAmount / dpix * 72);
                                    nkernin.Add(nkey, amount);
                                }
                            }

                            // Cache kernings
                            KerningsCache.Add(fontData.PostcriptName, nkernin);

                        }
                        finally
                        {
                            kerHnd.Free();

                        }
                        fontData.Kernings = nkernin;
                    }
                }
                finally
                {
                    Monitor.Exit(tflag);
                }
            }
            DeleteObject(hFt);
        }
        [DllImport("gdi32.dll")]
        //        static extern uint GetKerningPairs(IntPtr hdc, uint nNumPairs,
        //            [Out] KERNINGPAIR[] lpkrnpair);
        static extern uint GetKerningPairs(IntPtr hdc, uint nNumPairs,
                    IntPtr lpkrnpair);
        [StructLayout(LayoutKind.Sequential)]
        struct KERNINGPAIR
        {
            public ushort wFirst; // might be better off defined as char
            public ushort wSecond; // might be better off defined as char
            public int iKernAmount;

            public KERNINGPAIR(ushort wFirst, ushort wSecond, int iKernAmount)
            {
                this.wFirst = wFirst;
                this.wSecond = wSecond;
                this.iKernAmount = iKernAmount;
            }

            public override string ToString()
            {
                return (String.Format("{{First={0}, Second={1}, Amount={2}}}", wFirst, wSecond, iKernAmount));
            }
        }

        /// <summary>
        /// Win32 GCP_* flags returned by GetFontLanguageInfo / passed to GetCharacterPlacement,
        /// describing language-dependent text features such as kerning, ligatures and glyph reordering.
        /// </summary>
        [Flags]
        public enum GcpFlags    // Win32: GCP_xxx flags, WinGDI.h
        {
            DBCS = 0x00000001,
            ReOrder = 0x00000002,
            UseKerning = 0x00000008,
            GlyphShape = 0x00000010,
            Ligate = 0x00000020,
            Diacritic = 0x00000100,
            Kashida = 0x00000400,
            Error = 0x00008000,
            Justify = 0x00010000,
            FliGlyphs = 0x00040000,
            ClassIn = 0x00080000,
            MaxExtent = 0x00100000,
            JustifyIn = 0x00200000,
            DisplayZWG = 0x00400000,
            SymSwapOff = 0x00800000,
            NumericOverride = 0x01000000,
            NeutralOverride = 0x02000000,
            NumericsLatin = 0x04000000,
            NumericsLocal = 0x08000000,


            FliMask = 0x0000103B
        }


        [DllImport("gdi32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetCharacterPlacementW(IntPtr dev, string text, int count, int max,
            [In, Out] ref GpcResults results, GcpFlags flags);
        /// <summary>
        /// Managed layout of the Win32 GCP_RESULTS structure that receives the output
        /// (glyph indices, ordering, dx widths) of a GetCharacterPlacement call.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct GpcResults   // Win32: GCP_RESULTS
        {
            public int StructSize;
            [MarshalAs(UnmanagedType.LPTStr)]
            public string OutString;
            public IntPtr Order;
            public IntPtr Dx;
            public IntPtr CaretPos;
            public IntPtr Class;
            public IntPtr Glyphs;
            public int GlyphCount;
            public int MaxFit;
        }
        [DllImport("gdi32.dll", ExactSpelling = true)]
        public static extern GcpFlags GetFontLanguageInfo(IntPtr dev);

        /// <summary>
        /// Managed layout of the Win32 ABC structure holding the A (left side bearing),
        /// B (glyph width) and C (right side bearing) spacing of a character.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct ABC
        {
            public int abcA;
            public uint abcB;
            public int abcC;
        }
        [DllImport("gdi32.dll", ExactSpelling = true)]
        public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern int DeleteObject(IntPtr hObj);

        [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetCharABCWidthsW(IntPtr hdc, uint uFirstChar, uint uLastChar, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStruct, SizeConst = 1)] ABC[] lpabc);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetGlyphIndicesW(IntPtr hdc, string lpsz, int c,
           [Out] ushort[] pgi, uint fl);
        private ABC GetCharWidthABC(char ch, Font font, Graphics gr, ref int glyphindex, ref bool glylphsupported)
        {
            glylphsupported = true;
            ABC[] _temp = new ABC[1];
            Font ft = (Font)font.Clone();
            IntPtr hFt = ft.ToHfont();
            SelectObject(hDC, hFt);
            GetCharABCWidthsW(hDC, ch, ch, _temp);
            ushort[] glys = new ushort[1];
            // flag GGI_MARK_NONEXISTING_GLYPHS
            uint numchars = GetGlyphIndicesW(hDC, "" + ch, 1, glys, 1);
            glyphindex = -1;
            if (numchars > 0)
            {
                glyphindex = glys[0];
                if (glyphindex == 0xFFFF)
                {
                    GetGlyphIndicesW(hDC, "?", 1, glys, 1);
                    GetCharABCWidthsW(hDC, '?', '?', _temp);
                    glyphindex = glys[0];
                    glylphsupported = false;
                }
            }

            DeleteObject(hFt);

            /*            short[] glys = new short[1]; 


                        GpcResults gcp = new GpcResults();

                       GCHandle glyHnd = GCHandle.Alloc( glys, GCHandleType.Pinned );
                       try
                       {

                           gcp.StructSize = Marshal.SizeOf(typeof(GpcResults));
                           gcp.OutString = new String('\0', 1 + 2);
                           gcp.Order = (System.IntPtr)null; ;
                           gcp.Dx = (System.IntPtr)null; ;
                           gcp.CaretPos = (System.IntPtr)null; ;
                           gcp.Class = (System.IntPtr)null; ;
                           gcp.Glyphs = glyHnd.AddrOfPinnedObject(); ;
                           gcp.GlyphCount = 1;
                           gcp.MaxFit = 0;
                           string astring = "" + ch + (char)0;
                           nresult = GetCharacterPlacementW(hDC, astring, (int)1, (int)0, ref gcp, GcpFlags.Diacritic);
                           if (nresult == 0)  //  0:Error;  OK e.g. 0x100085 
                           {
                               int err = Marshal.GetLastWin32Error();
                               throw new Exception("Call to GetCharacterPlacement failed, error code:" + err.ToString());
                               // todo: error handling 
                           } 

                           DeleteObject(hFt);
                       }
                       finally
                       {
                           glyHnd.Free();
                       }
                        glyphindex = glys[0];
            */
            return _temp[0];
        }
        public override double GetCharWidth(PDFFont pdffont, TTFontData fontData,
            char charcode)
        {
            SelectFont(pdffont);
            int index = fontData.Widths.IndexOfKey(charcode);
            if (index >= 0)
            {
                return (int)fontData.Widths[charcode];
            }
            /*                     string text = "" + charcode+"x";
                                 System.Drawing.StringFormat format = new System.Drawing.StringFormat();
                                 System.Drawing.RectangleF rect = new System.Drawing.RectangleF(0, 0,
                                                                                      10000, 10000);
                                 System.Drawing.CharacterRange[] ranges =
                                                             { new System.Drawing.CharacterRange(0,
                                                                                     text.Length) };
                                 System.Drawing.Region[] regions = new System.Drawing.Region[1];


                                 format.SetMeasurableCharacterRanges(ranges);
                                 regions = gr.MeasureCharacterRanges(text, font, rect, format);
                                 rect = regions[0].GetBounds(gr);
                                 int newwidth=(int)Math.Round(rect.Width*72/dpix*0.72);*/
            double newwidth = 0;
            int glyphindex = 0;
            bool glyphsupported = true;
            //            if (System.Environment.OSVersion.Platform != PlatformID.Unix)
            //            {
            if (fontData.CacheWidths.IndexOfKey(charcode) >= 0)
            {
                GlyphInfo ninfo = fontData.CacheWidths[charcode];
                newwidth = ninfo.Width;
                glyphindex = ninfo.Glyph;
            }
            else
            {
                Monitor.Enter(tflag);
                try
                {
                    ABC nresult = GetCharWidthABC(charcode, font, gr, ref glyphindex, ref glyphsupported);
                    newwidth = (double)(nresult.abcA + nresult.abcB + nresult.abcC) / dpix * 72;
                    GlyphInfo ninfo = new GlyphInfo();
                    ninfo.Glyph = glyphindex;
                    ninfo.Width = newwidth;
                    if (fontData.CacheWidths.IndexOfKey(charcode) < 0)
                    {
                        fontData.CacheWidths.Add(charcode, ninfo);
                    }
                }
                finally
                {
                    Monitor.Exit(tflag);
                }
            }
            //            }
            if (glyphsupported)
            {
                fontData.Glyphs[charcode] = glyphindex;
            }
            fontData.Widths.Add(charcode, newwidth);
            int aint = (int)charcode;
            if (fontData.FirstLoaded > aint)
                fontData.FirstLoaded = aint;
            if (fontData.LastLoaded < aint)
                fontData.LastLoaded = aint;
            // Guardarlo en caché si no existía
            if (glyphindex!=0 && (!fontData.glyphsInfo.ContainsKey(glyphindex)))
            {
                GlyphInfo ginfo = new GlyphInfo
                {
                    Glyph = glyphindex,
                    Width = newwidth,
                    Char = charcode
                };
                fontData.glyphsInfo.Add(glyphindex, ginfo);
            }

            return newwidth;
        }
        public override int GetKerning(PDFFont pdffont, TTFontData fontData,
            char leftChar, char rightChar)
        {
            if (fontData.Kernings == null)
                return 0;
            ulong nkey = (ulong)((int)leftChar << 32) + (ulong)rightChar;
            if (fontData.Kernings.IndexOfKey(nkey) >= 0)
                return fontData.Kernings[nkey];
            else
                return 0;
        }
        /// <summary>
        /// Managed layout of the Win32 POINT structure, an x/y coordinate pair in integer units.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int x;
            public int y;
        }
        /// <summary>
        /// Managed layout of the Win32 FIXED structure, a fixed-point number split into a
        /// signed integer part and an unsigned fractional part, used by the GDI glyph outline API.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct FIXED
        {
            public short value;   // integer part
            public ushort fract;  // fractional part
        }

        /// <summary>
        /// Managed layout of the Win32 MAT2 structure, the 2x2 fixed-point transformation matrix
        /// passed to GetGlyphOutline (typically set to identity for unscaled glyph metrics).
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct MAT2
        {
            public FIXED eM11;
            public FIXED eM12;
            public FIXED eM21;
            public FIXED eM22;
        }

        /// <summary>
        /// Managed layout of the Win32 GLYPHMETRICS structure returned by GetGlyphOutline,
        /// describing a glyph's black box size, origin and cell advance.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct GLYPHMETRICS
        {
            public uint gmBlackBoxX;
            public uint gmBlackBoxY;
            public POINT gmptGlyphOrigin;
            public short gmCellIncX;
            public short gmCellIncY;
        }
        private const uint GGO_METRICS = 0;            // obtener sólo métricas
        private const uint GGO_GLYPH_INDEX = 0x0008;   // indica que uChar es índice de glifo (uChar es un glyph index)
        private const uint GDI_ERROR = 0xFFFFFFFF;

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetGlyphOutlineW(
            IntPtr hdc,
            uint uChar,
            uint fuFormat,
            out GLYPHMETRICS lpgm,
            uint cjBuffer,
            IntPtr pvBuffer,
            ref MAT2 lpmat2);

        public override double GetGlyphWidth(PDFFont pdffont, TTFontData data, int glyph, char charC)
        {
            // Si ya lo tenemos en caché, devolverlo
            if (data.glyphsInfo != null && data.glyphsInfo.ContainsKey(glyph))
            {
                return data.glyphsInfo[glyph].Width;
            }

            // Preparar MAT2 como identidad (sin escala, rotación ni sesgo)
            MAT2 mat = new MAT2();
            // eM11 = 1.0
            mat.eM11.value = 1;
            mat.eM11.fract = 0;
            // eM12 = 0.0
            mat.eM12.value = 0;
            mat.eM12.fract = 0;
            // eM21 = 0.0
            mat.eM21.value = 0;
            mat.eM21.fract = 0;
            // eM22 = 1.0
            mat.eM22.value = 1;
            mat.eM22.fract = 0;

            GLYPHMETRICS gm;
            uint flags = GGO_METRICS | GGO_GLYPH_INDEX;

            // THE FONT OF THE GLYPH, AND ITS ADVANCE IN THOUSANDTHS OF AN EM as GetCharWidth
            // (12-10-2026, as rpinfoprovgdi.pas): GDI gives it in pixels of the font selected at
            // TTF_PRECISION points, and the font selected in the DC was whichever was measured last.
            // The pixels went to the /W widths of the PDF, 4/3 too wide at 96 dpi: the boxes of the
            // shaped glyphs overlapped and a viewer copied their text with spaces in the words.
            double width;
            Monitor.Enter(tflag);
            try
            {
                SelectFont(pdffont);
                Font ft = (Font)font.Clone();
                IntPtr hFt = ft.ToHfont();
                IntPtr previous = SelectObject(hDC, hFt);
                try
                {
                    uint res = GetGlyphOutlineW(hDC, (uint)glyph, flags, out gm, 0, IntPtr.Zero, ref mat);
                    // gmCellIncX es el advance horizontal (short)
                    width = res == GDI_ERROR ? 0 : (double)gm.gmCellIncX / dpix * 72;
                }
                finally
                {
                    SelectObject(hDC, previous);
                    DeleteObject(hFt);
                    ft.Dispose();
                }
            }
            finally
            {
                Monitor.Exit(tflag);
            }

            // Guardarlo en caché si no existía
            if (!data.glyphsInfo.ContainsKey(glyph))
            {
                GlyphInfo ginfo = new GlyphInfo
                {
                    Glyph = glyph,
                    Width = width,
                    Char = charC
                };
                data.glyphsInfo.Add(glyph, ginfo);
            }

            return width;
        }
        private void AdjustLineSpaces(TGlyphLine line)
        {
            bool keepNBSP = true;

            if (!line.IsRTL)
            {
                // Dirección principal LTR
                int lastIndex = line.Glyphs.Count - 1;

                while (lastIndex >= 0)
                {
                    char ch = line.Glyphs[lastIndex].CharCode;
                    bool isWS = ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r';

                    // Tratar NBSP (U+00A0)
                    if (ch == '\u00A0')
                    {
                        isWS = !keepNBSP;
                    }

                    if (!isWS)
                        break;

                    // Eliminar último glifo lógico (trailing whitespace)
                    line.Glyphs.RemoveAt(lastIndex);
                    lastIndex--;
                }
            }
            else
            {
                // Dirección principal RTL
                while (line.Glyphs.Count > 0)
                {
                    char ch = line.Glyphs[0].CharCode;
                    bool isWS = ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r';

                    // Tratar NBSP (U+00A0)
                    if (ch == '\u00A0')
                    {
                        isWS = !keepNBSP;
                    }

                    if (!isWS)
                        break;

                    // Eliminar primer glifo lógico (trailing whitespace en RTL)
                    line.Glyphs.RemoveAt(0);
                }
            }
        }
        
        /// <summary>
        /// Detect paragraph direction from the first strong directional character.
        /// Returns true if the text should be treated as RTL (Arabic, Hebrew, etc.)
        /// This implements the Unicode Bidi Algorithm paragraph level detection (rule P2/P3).
        /// </summary>
        public static bool DetectParagraphDirectionPublic(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool inTag = false;
            bool inEntity = false;
            foreach (char c in text)
            {
                // Skip HTML tags
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (inTag) continue;
                // Skip HTML entities like &amp; 
                if (c == '&') { inEntity = true; continue; }
                if (c == ';' && inEntity) { inEntity = false; continue; }
                if (inEntity) continue;
                
                int cp = (int)c;
                // Skip whitespace, control chars, digits, punctuation
                if (cp <= 0x0040) continue;
                // Arabic
                if ((cp >= 0x0600 && cp <= 0x06FF) || (cp >= 0x0750 && cp <= 0x077F) ||
                    (cp >= 0x08A0 && cp <= 0x08FF) || (cp >= 0xFB50 && cp <= 0xFDFF) ||
                    (cp >= 0xFE70 && cp <= 0xFEFF))
                    return true;
                // Hebrew
                if ((cp >= 0x0590 && cp <= 0x05FF) || (cp >= 0xFB1D && cp <= 0xFB4F))
                    return true;
                // Latin, Greek, Cyrillic — LTR
                if (cp >= 0x0041 && cp <= 0x024F)
                    return false;
                // CJK — LTR
                if (cp >= 0x4E00 && cp <= 0x9FFF)
                    return false;
            }
            return false;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private class LOGFONTW
        {
            public int lfHeight, lfWidth, lfEscapement, lfOrientation, lfWeight;
            public byte lfItalic, lfUnderline, lfStrikeOut, lfCharSet, lfOutPrecision,
                lfClipPrecision, lfQuality, lfPitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string lfFaceName;
        }

        /// <summary>The DirectWrite font GDI takes for a GDI font name, or null when there is none.</summary>
        private static SharpDX.DirectWrite.Font DWriteFontForGdiName(SharpDX.DirectWrite.Factory factory,
            string gdiName, bool bold, bool italic)
        {
            try
            {
                LOGFONTW lf = new LOGFONTW
                {
                    lfHeight = -100,
                    lfWeight = bold ? 700 : 400,
                    lfItalic = (byte)(italic ? 1 : 0),
                    lfCharSet = 1,          // DEFAULT_CHARSET
                    lfOutPrecision = 7,     // OUT_TT_ONLY_PRECIS
                    lfFaceName = gdiName.Length > 31 ? gdiName.Substring(0, 31) : gdiName
                };
                return factory.GdiInterop.FromLogFont(lf);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // The face GDI gives for each family and style (GdiFaceKey)
        private static readonly Dictionary<string, uint>[] gdiFaceKeys =
        {
            new Dictionary<string, uint>(), new Dictionary<string, uint>(), new Dictionary<string, uint>(), new Dictionary<string, uint>()
        };

        /// <summary>
        /// The key of the face (<see cref="FontUtils.GetFaceKey"/>) that GDI selects for a family and a
        /// style, bold (1) and italic (2), and 0 when DirectWrite has no font for them.
        /// </summary>
        private static uint GdiFaceKey(SharpDX.DirectWrite.Factory factory, string family, int style)
        {
            Dictionary<string, uint> keys = gdiFaceKeys[style & 3];
            uint key;
            lock (gdiFaceKeys)
            {
                if (keys.TryGetValue(family, out key))
                    return key;
            }
            using (SharpDX.DirectWrite.Font font = DWriteFontForGdiName(factory, family, (style & 1) > 0, (style & 2) > 0))
            {
                if (font != null)
                    using (var face = new SharpDX.DirectWrite.FontFace(font))
                        key = FontUtils.GetFaceKey(face);
            }
            lock (gdiFaceKeys)
                keys[family] = key;
            return key;
        }

        /// <summary>The English (else the first) family name of a DirectWrite font.</summary>
        private static string FamilyNameOf(SharpDX.DirectWrite.Font font)
        {
            try
            {
                var names = font.FontFamily.FamilyNames;
                int idx;
                if (!names.FindLocaleName("en-us", out idx))
                    idx = 0;
                return names.GetString(idx);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public override List<LineInfo> TextExtent(
            string Text,
            ref Rectangle Rect,
            PDFFont pdfFont,
            TTFontData fontData,
            bool wordwrap,
            bool singleline,
            double FontSize,
            bool isHtml = false)
        {
            const float DIP_TO_TWIPS_FACTOR = 15f;
            const float POINTS_TO_DIPS_FACTOR = 4f / 3f;

            var result = new List<LineInfo>();

            if (string.IsNullOrEmpty(Text))
                return result;

            var factory = new SharpDX.DirectWrite.Factory();
            if (factory == null)
                return result;

            string familyName = fontData.FontFamily;

            SharpDX.DirectWrite.FontWeight fontWeight = pdfFont.Bold ? SharpDX.DirectWrite.FontWeight.Bold : SharpDX.DirectWrite.FontWeight.Normal;
            SharpDX.DirectWrite.FontStyle fontStyle = pdfFont.Italic ? SharpDX.DirectWrite.FontStyle.Italic : SharpDX.DirectWrite.FontStyle.Normal;

            float maxLineWidth = Rect.Right - Rect.Left;
            float fontSizeInDips = (float)(FontSize * POINTS_TO_DIPS_FACTOR);

            Rect = new Rectangle(0, 0, (int)maxLineWidth, Rect.Height);

            // --- Obtener FontFace ---
            SharpDX.DirectWrite.FontFace fontFace = null;
            SharpDX.DirectWrite.FontCollection fontCollection = factory.GetSystemFontCollection(false);

            SharpDX.DirectWrite.FontStretch fontStretch = SharpDX.DirectWrite.FontStretch.Normal;
            int index;
            bool exists = fontCollection.FindFamilyName(familyName, out index);
            if (!exists)
            {
                // A GDI NAME OF A FACE OF A TYPOGRAPHIC FAMILY (12-10-2026, as rpinfoprovgdi.pas
                // DWriteFontForGdiName): «Gotham Light», «Segoe UI Light» and «Arial Narrow» are, for
                // DirectWrite, the families Gotham, Segoe UI and Arial with their weight or stretch.
                // FindFamilyName does not find them and the text was measured and laid out with Segoe
                // UI; the font GDI takes for that name gives the family, weight, style and stretch.
                SharpDX.DirectWrite.Font gdiFont = DWriteFontForGdiName(factory, familyName, pdfFont.Bold, pdfFont.Italic);
                if (gdiFont != null)
                {
                    string dwFamily = FamilyNameOf(gdiFont);
                    if (!string.IsNullOrEmpty(dwFamily) && fontCollection.FindFamilyName(dwFamily, out index))
                    {
                        familyName = dwFamily;
                        fontWeight = gdiFont.Weight;
                        fontStyle = gdiFont.Style;
                        fontStretch = gdiFont.Stretch;
                        exists = true;
                    }
                }
            }
            if (!exists)
            {
                exists = fontCollection.FindFamilyName("Segoe UI", out index);
                if (!exists)
                {
                    fontCollection.FindFamilyName("Arial", out index);
                }
            }
            if (exists)
            {
                var fontFamily = fontCollection.GetFontFamily(index);
                var font = fontFamily.GetFirstMatchingFont(fontWeight, fontStretch, fontStyle);
                var method = typeof(SharpDX.DirectWrite.Font).GetMethod("CreateFontFace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                fontFace = new SharpDX.DirectWrite.FontFace(font);
                // method.Invoke(font, new object[] { fontFace });
                // fontFace = new SharpDX.DirectWrite.FontFace(font.NativePointer);
            } else
            {
               // Workaround, set default ont?
                throw new Exception("Font face not found: " + familyName+ " Fallback: Arial + Segou UI");
            }

                // --- Crear TextFormat ---
                var textFormat = new SharpDX.DirectWrite.TextFormat(factory, familyName, fontWeight, fontStyle, fontStretch, fontSizeInDips);
                
                // Detect paragraph direction from first strong directional character.
                // This is a fundamental bidi requirement: visual run ordering depends on paragraph embedding level.
                textFormat.ReadingDirection = DetectParagraphDirectionPublic(Text)
                    ? SharpDX.DirectWrite.ReadingDirection.RightToLeft
                    : SharpDX.DirectWrite.ReadingDirection.LeftToRight;

                // Honour the WordWrap / SingleLine flags. DirectWrite's TextLayout defaults to
                // WordWrapping.Wrap, which would break long lines at the box width even when the
                // report object has WordWrap = false (only explicit line breaks should split lines).
                // The legacy TextExtentSimple path already respects this (PDFCanvas: "|| !wordbreak"),
                // so the shaper must too, otherwise GDI/metafile printing wraps where the PDF does not.
                textFormat.WordWrapping = (wordwrap && !singleline)
                    ? SharpDX.DirectWrite.WordWrapping.Wrap
                    : SharpDX.DirectWrite.WordWrapping.NoWrap;

            string layoutText = Text;
            List<HtmlFormatRun> htmlRuns = null;

            if (isHtml)
            {
                htmlRuns = HtmlTextParser.Parse(Text, familyName);
                if (htmlRuns.Count > 0)
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    foreach (var run in htmlRuns)
                    {
                        sb.Append(run.Text);
                    }
                    layoutText = sb.ToString();
                }
            }

            // --- Crear TextLayout ---
            var textLayout = new SharpDX.DirectWrite.TextLayout(factory, layoutText, textFormat, maxLineWidth / DIP_TO_TWIPS_FACTOR, 0);
            
            if (isHtml && htmlRuns != null)
            {
                int currentPos = 0;
                foreach (var run in htmlRuns)
                {
                    int runLength = run.Text.Length;
                    if (runLength > 0)
                    {
                        var textRange = new SharpDX.DirectWrite.TextRange(currentPos, runLength);
                        if (run.Bold)
                            textLayout.SetFontWeight(SharpDX.DirectWrite.FontWeight.Bold, textRange);
                        if (run.Italic)
                            textLayout.SetFontStyle(SharpDX.DirectWrite.FontStyle.Italic, textRange);
                        if (run.Underline)
                            textLayout.SetUnderline(true, textRange);
                        if (run.StrikeOut)
                            textLayout.SetStrikethrough(true, textRange);
                        if (!string.IsNullOrEmpty(run.FontFamily) && run.FontFamily != familyName)
                            textLayout.SetFontFamilyName(run.FontFamily, textRange);
                        if (run.HasFontSize)
                            textLayout.SetFontSize((float)(run.FontSize * POINTS_TO_DIPS_FACTOR), textRange);
                        
                        currentPos += runLength;
                    }
                }
            }

            // --- Obtener métricas de la fuente ---
            var fontMetrics = fontFace.Metrics;
            float scale = fontSizeInDips / fontMetrics.DesignUnitsPerEm;

            // --- Crear Renderer y disparar layout ---
            var renderer = new TTextExtentRenderer(layoutText, htmlRuns);
            try
            {
                renderer._fontFace = fontFace;
                renderer.RequestedStyle = (pdfFont.Bold ? 1 : 0) | (pdfFont.Italic ? 2 : 0);
                renderer.GdiFaceKey = (family, style) => GdiFaceKey(factory, family, style);
                textLayout.Draw(null, renderer, 0, 0);

                var dwriteMetrics = isHtml ? textLayout.GetLineMetrics() : null;

                float rectTopTwips = 0f;
                int ascentSpacing = (int)Math.Round(fontMetrics.Ascent * scale * DIP_TO_TWIPS_FACTOR);
                
                if (!isHtml) 
                {
                    rectTopTwips += ascentSpacing;
                }

                float totalWidth = 0f;

                for (int i = 0; i < renderer.Lines.Count; i++)
                {
                    AdjustLineSpaces(renderer.Lines[i]);

                    int minLineCluster = int.MaxValue;
                    int maxLineCluster = -1;

                    var line = renderer.Lines[i];
                    var lineInfo = new LineInfo
                    {
                        Glyphs = line.Glyphs,
                        Width = 0
                    };

                    for (int j = 0; j < lineInfo.Glyphs.Count; j++)
                    {
                        int lineCluster = lineInfo.Glyphs[j].LineCluster;
                        lineInfo.Width += lineInfo.Glyphs[j].XAdvance;

                        if (lineCluster < minLineCluster)
                            minLineCluster = lineCluster;
                        if (lineCluster > maxLineCluster)
                            maxLineCluster = lineCluster;
                    }

                    if (lineInfo.Glyphs.Count > 0 && minLineCluster >= 0)
                    {
                        lineInfo.Position = minLineCluster;
                        lineInfo.Size = maxLineCluster - minLineCluster + 1;
                        if (isHtml && htmlRuns != null)
                        {
                            if (lineInfo.Position + lineInfo.Size <= layoutText.Length)
                                lineInfo.Text = layoutText.Substring(lineInfo.Position, lineInfo.Size);
                            else
                                lineInfo.Text = layoutText.Substring(lineInfo.Position);
                        }
                        else
                        {
                            if (lineInfo.Position + lineInfo.Size <= Text.Length)
                                lineInfo.Text = Text.Substring(lineInfo.Position, lineInfo.Size);
                            else
                                lineInfo.Text = Text.Substring(lineInfo.Position);
                        }
                        // THE CLUSTERS ARE POSITIONS IN THE TEXT OF THE LINE (12-10-2026, as
                        // rpinfoprovgdi.pas): DirectWrite counts them in the whole text laid out,
                        // while the PDF writer reads them as positions in the text of the line
                        // (TextoDeCadaGlifo, ToUnicode): they only matched on the first line.
                        for (int j = 0; j < lineInfo.Glyphs.Count; j++)
                        {
                            TGlyphPos g = lineInfo.Glyphs[j];
                            if (g.LineCluster >= minLineCluster)
                            {
                                g.LineCluster -= minLineCluster;
                                lineInfo.Glyphs[j] = g;
                            }
                        }
                    }
                    else
                    {
                        lineInfo.Position = 0;
                        lineInfo.Size = 0;
                        lineInfo.Text = string.Empty;
                    }

                    if (isHtml)
                    {
                        var dwriteLine = (dwriteMetrics != null && i < dwriteMetrics.Length) ? dwriteMetrics[i] : new SharpDX.DirectWrite.LineMetrics();
                        int realHeight = (int)Math.Round(dwriteLine.Height * DIP_TO_TWIPS_FACTOR);
                        int realBaseline = (int)Math.Round(dwriteLine.Baseline * DIP_TO_TWIPS_FACTOR);
                        if (i == 0) Console.WriteLine($"[GDI] Font: {pdfFont.WFontName}, Size: {FontSize}, Dwrite First Line Height (Twips): {realHeight}, Baseline: {realBaseline}");

                        lineInfo.TopPos = (int)Math.Round(rectTopTwips) + realBaseline;
                        lineInfo.LineHeight = realHeight;
                        lineInfo.Height = realHeight;
                        lineInfo.LastLine = (i == renderer.Lines.Count - 1);

                        rectTopTwips += realHeight;
                    } 
                    else 
                    {
                        lineInfo.TopPos = (int)Math.Round(rectTopTwips);
                        lineInfo.LineHeight = (int)Math.Round((fontMetrics.Ascent + fontMetrics.Descent + fontMetrics.LineGap) * scale * DIP_TO_TWIPS_FACTOR);
                        lineInfo.Height = Convert.ToInt32(lineInfo.LineHeight);
                        lineInfo.LastLine = (i == renderer.Lines.Count - 1);

                        rectTopTwips += Convert.ToInt32(lineInfo.LineHeight);
                    }

                    if (lineInfo.Width > totalWidth)
                        totalWidth = lineInfo.Width;

                    result.Add(lineInfo);
                }

                // The text of a line ends where its last cluster does, not where it starts: a
                // ligature (lam-alef) at the end of a line is two characters (12-10-2026). Up to the
                // next line, without the white space and line breaks in between.
                string textoDeLasLineas = (isHtml && htmlRuns != null) ? layoutText : Text;
                for (int i = 0; i < result.Count; i++)
                {
                    LineInfo actual = result[i];
                    if (actual.Size <= 0)
                        continue;
                    int siguiente = textoDeLasLineas.Length;
                    for (int j = i + 1; j < result.Count; j++)
                        if (result[j].Size > 0)
                        {
                            siguiente = result[j].Position;
                            break;
                        }
                    int fin = siguiente;
                    while (fin > actual.Position + actual.Size && fin - 1 < textoDeLasLineas.Length
                        && char.IsWhiteSpace(textoDeLasLineas[fin - 1]))
                        fin--;
                    if (fin > actual.Position + actual.Size && fin <= textoDeLasLineas.Length)
                    {
                        actual.Size = fin - actual.Position;
                        actual.Text = textoDeLasLineas.Substring(actual.Position, actual.Size);
                        result[i] = actual;
                    }
                }

                HtmlLayoutUtils.AlignLines(result, htmlRuns);

                // Ajustar rectángulo final
                Rect.Width = (int)totalWidth;
                Rect.Height = isHtml ? (int)Math.Round(rectTopTwips) : (int)(rectTopTwips - ascentSpacing);

                return result;
            }
            finally
            {
                renderer.Dispose();
            }
        }
    }
}
