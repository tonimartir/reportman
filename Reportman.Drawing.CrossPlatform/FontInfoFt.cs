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
 *     language  rights and limitations.
 *
 *  Copyright (c) 1994 - 2008 Toni Martir (toni@reportman.es)
 *  All Rights Reserved.
*/
#endregion

using System;
using System.IO;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using FreeTypeSharp;
using System.Text;
using System.Diagnostics;
using Icu;
using HarfBuzzSharp;

namespace Reportman.Drawing
{
    /// <summary>
    /// Holds the FreeType face handle and cached metrics (family, style, ascent/descent, bounding box,
    /// kerning and other attributes) for a single font file, and lazily opens the FreeType face on demand.
    /// </summary>
    unsafe public class  LogFontFt
    {
        /// <summary>True when the font is fixed-pitch (monospaced).</summary>
        public bool fixedpitch;
        /// <summary>PostScript name of the font (family name with spaces removed).</summary>
        public string postcriptname;
        /// <summary>Font family name as reported by FreeType.</summary>
        public string familyname;
        /// <summary>Font style name (for example "Bold" or "Italic").</summary>
        public string stylename;
        /// <summary>True when the font carries the italic style flag.</summary>
        public bool italic;
        /// <summary>True when the font carries the bold style flag.</summary>
        public bool bold;
        /// <summary>Full path of the font file on disk.</summary>
        public string filename;
        /// <summary>Ascent metric scaled to 1000 units per em.</summary>
        public int ascent;
        /// <summary>Descent metric scaled to 1000 units per em (negative below the baseline).</summary>
        public int descent;
        /// <summary>Line height metric scaled to 1000 units per em.</summary>
        public int height;
        /// <summary>Font weight value.</summary>
        public int weight;
        /// <summary>Maximum glyph advance width scaled to 1000 units per em.</summary>
        public int MaxWidth;
        /// <summary>Average character width scaled to 1000 units per em.</summary>
        public int avCharWidth;
        /// <summary>Cap height scaled to 1000 units per em.</summary>
        public int Capheight;
        /// <summary>Italic angle of the font in degrees.</summary>
        public double ItalicAngle;
        /// <summary>Leading (line gap) scaled to 1000 units per em.</summary>
        public int leading;
        /// <summary>Font bounding box scaled to 1000 units per em.</summary>
        public Rectangle BBox;
        /// <summary>True once the full metric information for the font has been loaded.</summary>
        public bool fullinfo;
        /// <summary>Vertical stem width used for PDF font descriptors.</summary>
        public double StemV;
        /// <summary>Native FreeType face handle, valid after <see cref="OpenFont"/> has run.</summary>
        public FT_FaceRec_* ftface;
        /// <summary>True once the FreeType face has been opened.</summary>
        public bool faceinit;
        /// <summary>True when the font provides kerning information.</summary>
        public bool havekerning;
        /// <summary>True when the font is a Type 1 (non-SFNT) font.</summary>
        public bool type1;
        /// <summary>Multiplier applied to raw glyph widths.</summary>
        public double widthmult = 1;
        /// <summary>Conversion factor from font design units to 1000 units per em (1000 / unitsPerEM).</summary>
        public double convfactor = 1;
        /// <summary>Multiplier applied to raw height values.</summary>
        public double heightmult = 1;
        /// <summary>Unique key that identifies this font by family, bold and italic flags.</summary>
        public string keyname;
        /// <summary>Native FreeType library handle used to open the face.</summary>
        public FT_LibraryRec_* ftlibrary;
        /// <summary>Path of the associated kerning/AFM file, or an empty string when none.</summary>
        public string kerningfile;
        /// <summary>Shared cache of opened FreeType faces, keyed by font file and face index.</summary>
        public static SortedList<string,IntPtr> FontFaces = new SortedList<string,IntPtr>();
        /// <summary>Index of the face within the font file.</summary>
        public int iface;
        /// <summary>True when the font has scalable outlines; a bitmap-only face has nothing to embed in a PDF.</summary>
        public bool scalable;
        /// <summary>Index of the face to open inside the font file, as fontconfig reports it.</summary>
        public int faceIndex;
        /// <summary>Initializes a new instance with an empty kerning file and a zero face index.</summary>
        public LogFontFt()
        {
            kerningfile = "";
            iface = 0;
            faceIndex = 0;
        }
        /// <summary>Releases resources held by the font. Currently a no-op because faces are shared and cached.</summary>
        public void Dispose()
        {
        }
        /// <summary>Lazily opens the FreeType face for this font, reusing a cached face when available and attaching the AFM kerning file for Type 1 fonts.</summary>
        public void OpenFont()
        {
            if (faceinit)
                return;
            Monitor.Enter(FontInfoFt.flag);
            try
            {
                if (faceinit)
                    return;
                // The cache is keyed by file and face index, not by family name. With fontconfig
                // resolving every request on its own, two different files can perfectly well come
                // back with the same family, bold and italic combination, and the loser used to
                // end up marked as opened with no face behind it.
                string facekey = filename + "|" + faceIndex.ToString(CultureInfo.InvariantCulture);
                if (FontFaces.IndexOfKey(facekey) >= 0)
                {
                    ftface = (FT_FaceRec_*)FontFaces[facekey];
                    iface = ftface->face_index.ToInt32();
                    faceinit = true;
                    return;
                }
                FT_FaceRec_* aface;
                IntPtr namebuffer = Marshal.StringToHGlobalAnsi(filename);
                try
                {
                    FontInfoFt.CheckFreeType(
                            FT.FT_New_Face(ftlibrary, (byte*)namebuffer, (IntPtr)faceIndex, &aface)
                        );
                }
                finally
                {
                    Marshal.FreeHGlobal(namebuffer);
                }
                iface = aface->face_index.ToInt32();
                ftface = aface;
                faceinit = true;
                if (type1)
                {
                    kerningfile = System.IO.Path.ChangeExtension(filename, ".afm");
                    if (File.Exists(kerningfile))
                    {
                        IntPtr kerningbuffer = Marshal.StringToHGlobalAnsi(kerningfile);
                        try
                        {
                            FontInfoFt.CheckFreeType(FT.FT_Attach_File(aface, (byte*)kerningbuffer));
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(kerningbuffer);
                        }
                    }
                }
                // Don't need scale, but this is a scale that returns
                // exact widht for pdf if you divide the result
                // of Get_Char_Width by 64
                // A bitmap-only face rejects a char size in points, so it is not asked for one.
                if (scalable)
                    FontInfoFt.CheckFreeType(FT.FT_Set_Char_Size(aface, (IntPtr)0, (IntPtr)(64*100),96,96));
                FontFaces.Add(facekey, (IntPtr)aface);
            }
            finally
            {
                Monitor.Exit(FontInfoFt.flag);
            }
        }
    }
 
    /// <summary>
    /// Cross-platform <see cref="FontInfoProvider"/> built on FreeType, HarfBuzz and ICU that enumerates
    /// system fonts, supplies font metrics, glyph and kerning widths, subsetted font streams and performs
    /// BiDi/script-aware text layout (including HTML) for the PDF and rendering pipeline.
    /// </summary>
    public unsafe class FontInfoFt:FontInfoProvider,IDisposable
    {
        LogFontFt  currentfont;
        /// <summary>Shared monitor object used to serialize access to the FreeType library and font caches.</summary>
        public static object flag = 12345;
        static bool libraryinitialized;
        static SortedList<string,LogFontFt> fontlist = new SortedList<string,LogFontFt>();
        /// <summary>
        /// What was picked for a family and style that is not installed, by the requested name. Apart from
        /// fontlist, which only holds installed fonts: there, the bold substitute of a family was taken as a
        /// similar font for its normal style, and a whole receipt came out bold (Android has no Courier).
        /// </summary>
        static readonly ConcurrentDictionary<string,LogFontFt> substitutes = new ConcurrentDictionary<string,LogFontFt>();
        /// <summary>Fallback already resolved for a set of codepoints and a style, so the sweep over every enumerated font happens once.</summary>
        static SortedList<string,LogFontFt> reservaporcobertura = new SortedList<string,LogFontFt>();
        static SortedList<string, MemoryStream> FontStreams = new SortedList<string, MemoryStream>();
        static Strings fontpaths = new Strings();
        static SortedList<string,string> fontfiles = new SortedList<string,string>();
        static LogFontFt defaultfont;
        static LogFontFt defaultfontb;
        static LogFontFt defaultfontit;
        static LogFontFt defaultfontbit;
        static FT_LibraryRec_* FreeTypeLib;
        static SortedList<string, SortedList<char, GlyphInfo>> WidthsCache = new SortedList<string, SortedList<char, GlyphInfo>>();
        // Fonts already described, keyed by file and face index. This is what the fontconfig path
        // feeds from: it hands back a path, not a family, and the same file must not be read twice.
        static SortedList<string, LogFontFt> logfontsbyfile = new SortedList<string, LogFontFt>();
        /// <summary>
        /// The application's own font directories. Where there is no font database to ask (Android,
        /// Windows, a stripped container) they are scanned first; where there is fontconfig they are
        /// added to it (<see cref="FontConfig.AddApplicationFontDirectory"/>). Either way it has to
        /// be filled before the first report is printed, because both happen once.
        /// </summary>
        public static Strings ExtraFontDirectories = new Strings();
        static string BytePtrToString(byte* ptr)
        {
            int length = 0;

            // Buscar el terminador nulo '\0'
            while (ptr[length] != 0)
                length++;

            // Convertir a string con codificación UTF-8
            return Encoding.UTF8.GetString(ptr, length);
        }
        /// <summary>Throws an <see cref="Exception"/> describing the FreeType error when <paramref name="nerror"/> is non-zero; otherwise returns silently.</summary>
        /// <param name="nerror">The status code returned by a FreeType call.</param>
        public static void CheckFreeType(FT_Error nerror)
        {
            if (nerror == 0)
                return;
            var error = FT.FT_Error_String(nerror);
            if (error != null)
            {
                throw new Exception("Freetype function call error "
                    + nerror.ToString() + BytePtrToString(error));
            }
            else
                throw new Exception("Freetype function call error: "+nerror.ToString());
        }
        /// <summary>Encodes a string as a null-terminated UTF-8 byte sequence and returns a pointer to it for passing to native FreeType calls.</summary>
        /// <param name="str">The string to encode.</param>
        /// <returns>A pointer to the null-terminated UTF-8 bytes.</returns>
        public static byte* StringToBytePtr(string str)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(str + "\0"); // Agregar terminador nulo
            fixed (byte* ptr = bytes)
            {
                return ptr; // Retornar el puntero a los bytes
            }
        }

        private struct OS2Metrics
        {
            public bool Found;
            public short sTypoAscender;
            public short sTypoDescender;
            public short sTypoLineGap;
            public ushort usWinAscent;
            public ushort usWinDescent;
            public ushort fsSelection;
            public bool UseTypoMetrics => (fsSelection & 0x0080) != 0; // bit 7
        }

        /// <summary>
        /// Reads OS/2 table metrics from raw TTF/OTF binary data.
        /// Returns sTypo* and usWin* metrics, plus fsSelection to determine USE_TYPO_METRICS flag.
        /// </summary>
        private static OS2Metrics ReadOS2Metrics(byte[] fontData)
        {
            var result = new OS2Metrics();
            if (fontData == null || fontData.Length < 12) return result;

            // Read number of tables from the TrueType/OpenType header
            int numTables = (fontData[4] << 8) | fontData[5];
            // Each table record is 16 bytes, starting at offset 12
            for (int i = 0; i < numTables; i++)
            {
                int recordOffset = 12 + i * 16;
                if (recordOffset + 16 > fontData.Length) break;

                // Table tag is 4 bytes ASCII
                string tag = Encoding.ASCII.GetString(fontData, recordOffset, 4);
                if (tag == "OS/2")
                {
                    uint tableOffset = (uint)((fontData[recordOffset + 8] << 24) | (fontData[recordOffset + 9] << 16) |
                                              (fontData[recordOffset + 10] << 8) | fontData[recordOffset + 11]);

                    if (tableOffset + 78 > fontData.Length) return result;

                    int off = (int)tableOffset;
                    // fsSelection at offset 62
                    result.fsSelection = (ushort)((fontData[off + 62] << 8) | fontData[off + 63]);
                    // sTypoAscender at offset 68
                    result.sTypoAscender = (short)((fontData[off + 68] << 8) | fontData[off + 69]);
                    // sTypoDescender at offset 70
                    result.sTypoDescender = (short)((fontData[off + 70] << 8) | fontData[off + 71]);
                    // sTypoLineGap at offset 72
                    result.sTypoLineGap = (short)((fontData[off + 72] << 8) | fontData[off + 73]);
                    // usWinAscent at offset 74
                    result.usWinAscent = (ushort)((fontData[off + 74] << 8) | fontData[off + 75]);
                    // usWinDescent at offset 76
                    result.usWinDescent = (ushort)((fontData[off + 76] << 8) | fontData[off + 77]);
                    result.Found = true;
                    return result;
                }
            }
            return result;
        }

        /// <summary>
        /// LA IDENTIDAD DE UNA CARA: fichero e índice, que es lo único que la identifica de verdad.
        ///
        /// El nombre de familia NO sirve: fontconfig puede contestar la misma familia con un fichero
        /// distinto —lo dice el propio comentario de `OpenFont`— y de ahí salía que se midiera un
        /// glifo de una cara contra otra. Ver `TGlyphPos.FaceKey`.
        /// </summary>
        internal static string ClaveDeCara(LogFontFt f) =>
            f == null ? null : f.filename + "|" + f.faceIndex.ToString(CultureInfo.InvariantCulture);

        private static void InitLibrary()
        {
            Monitor.Enter(flag);
            try
            {
                if (libraryinitialized)
                    return;
                fixed (FT_LibraryRec_** FreeTypeLibPointer = &FreeTypeLib)
                {
                    CheckFreeType(FT.FT_Init_FreeType(FreeTypeLibPointer));
                }
                libraryinitialized = true;
                // FONTCONFIG FIRST, DIRECTORIES ONLY IF THERE IS NONE. The same order the Delphi
                // engine follows (rpinfoprovft.pas InitLibrary): where the system keeps a font
                // database, there is nothing to enumerate. Every request is resolved on demand and,
                // more to the point, through the substitution rules, which is what turns a report
                // asking for Arial into Liberation Sans instead of into whatever font happened to
                // be first in a directory listing.
                if ((System.Environment.OSVersion.Platform == PlatformID.Unix)
                    || (System.Environment.OSVersion.Platform == PlatformID.MacOSX))
                    FontConfig.Init();
                if (FontConfig.Available)
                {
                    // THE APPLICATION'S OWN FONTS GO TO FONTCONFIG TOO. ExtraFontDirectories was
                    // read only by the scan below, which never runs where there is fontconfig: a
                    // server's fonts folder was invisible in exactly the place it is used (a Linux
                    // container). Added to fontconfig, its fonts match by name and by coverage
                    // like any installed one.
                    foreach (string nextra in ExtraFontDirectories)
                        FontConfig.AddApplicationFontDirectory(nextra);
                    return;
                }

                Strings npaths = GetFontDirectories();
                foreach (string ndir in npaths)
                {
                    if (!Directory.Exists(ndir))
                        continue;
                    // COLECCIONES Y CFF TAMBIEN. El escaneo buscaba solo TrueType llano porque era
                    // lo unico que este motor sabia desmontar; con hb-subset delante ya no. Y en una
                    // maquina Windows eso no es un detalle: las japonesas vienen todas en .ttc
                    // -YuGothR.ttc, msgothic.ttc-, de modo que un texto en japones acababa cayendo en
                    // la unica CJK que viene en .ttf suelto, que es coreana. `SePuedeIncrustar` deja
                    // fuera lo que no se pueda incrustar, asi que sin hb-subset el escaneo enumera
                    // exactamente lo que enumeraba antes.
                    string[] nfiles = FicherosDeFuentes(ndir);
                    foreach (string nfile in nfiles)
                    foreach (int ncara in CarasDeUnFichero(nfile))
                    {
                        LogFontFt aobj;
                        try
                        {
                            aobj = FillLogFont(nfile, ncara);
                        }
                        catch (Exception)
                        {
                            // A file FreeType cannot parse is no reason to leave the process with
                            // no fonts at all: it is skipped and the scan carries on.
                            continue;
                        }
                        // Non scalable fonts are not supported, there are no outlines to embed
                        if (aobj != null && aobj.scalable)
                        {
                            // Default font configuration, LUXI SANS is default
                            if ((!aobj.italic) && (!aobj.bold))
                            {
                                if (defaultfont == null)
                                    defaultfont = aobj;
                                else
                                {
                                    if (aobj.familyname.ToUpper() == "LUXI SANS")
                                    {
                                        defaultfont = aobj;
                                    }
                                    else
                                        if (aobj.familyname.ToUpper() == "DEJAVU SANS")
                                        {
                                            defaultfont = aobj;
                                        }
                                }
                            }
                            else
                                if ((!aobj.italic) && (aobj.bold))
                                {
                                    if (defaultfontb == null)
                                        defaultfontb = aobj;
                                    else
                                    {
                                        if (aobj.familyname.ToUpper() == "LUXI SANS")
                                        {
                                            defaultfontb = aobj;
                                        }
                                    }
                                }
                                else
                                    if ((aobj.italic) && (!aobj.bold))
                                    {
                                        if (defaultfontit == null)
                                            defaultfontit = aobj;
                                        else
                                        {
                                            if (aobj.familyname.ToUpper() == "LUXI SANS")
                                            {
                                                defaultfontit = aobj;
                                            }
                                        }
                                    }
                                    else
                                    {
                                        if (defaultfontbit == null)
                                            defaultfontbit = aobj;
                                        else
                                        {
                                            if (aobj.familyname.ToUpper() == "LUXI SANS")
                                            {
                                                defaultfontbit = aobj;
                                            }
                                        }
                                    }

                            if (fontlist.IndexOfKey(aobj.keyname) < 0)
                                fontlist.Add(aobj.keyname, aobj);
                        }
                        if (fontfiles.IndexOfKey(nfile) < 0)
                            fontfiles.Add(nfile, nfile);
                    }
                }
            }
            finally
            {
                Monitor.Exit(flag);
            }
            // THE DEFAULT IS A SANS SOMEONE CHOSE, not the first file of a directory listing: on
            // Android that first file is AndroidClock (digits only) and every letter then falls to
            // a per-glyph fallback picked at random among the Noto scripts. Preference order: what
            // the scan already elected (Luxi Sans / DejaVu Sans), then Liberation Sans, Roboto,
            // Noto Sans, Arial; the bold/italic defaults follow the family when it has them.
            if (fontlist.Count == 0)
                throw new Exception("No fonts detected");
            foreach (string preferida in new[] { "LUXI SANS", "DEJAVU SANS", "LIBERATION SANS", "ROBOTO", "NOTO SANS", "ARIAL" })
            {
                int idx = fontlist.IndexOfKey(preferida + "____B0I0");
                if (idx < 0)
                    continue;
                if (defaultfont == null || defaultfont.familyname.ToUpper() != preferida)
                {
                    bool yaElegida = defaultfont != null &&
                        (defaultfont.familyname.ToUpper() == "LUXI SANS" || defaultfont.familyname.ToUpper() == "DEJAVU SANS");
                    if (!yaElegida)
                    {
                        defaultfont = fontlist[preferida + "____B0I0"];
                        int ib = fontlist.IndexOfKey(preferida + "____B1I0"); if (ib >= 0) defaultfontb = fontlist[preferida + "____B1I0"];
                        int ii = fontlist.IndexOfKey(preferida + "____B0I1"); if (ii >= 0) defaultfontit = fontlist[preferida + "____B0I1"];
                        int ibi = fontlist.IndexOfKey(preferida + "____B1I1"); if (ibi >= 0) defaultfontbit = fontlist[preferida + "____B1I1"];
                    }
                }
                break;
            }
            if (defaultfont == null)
            {
                defaultfont = fontlist[fontlist.Keys[0]];
                System.Console.WriteLine("Default font set to: " + defaultfont.familyname);
            }
        }
        /// <summary>
        /// Face indexes of a font file worth enumerating: one for a plain font, as many as it holds
        /// for a collection, and none at all for a file this engine could not embed anyway.
        /// </summary>
        static IEnumerable<int> CarasDeUnFichero(string filename)
        {
            int ncaras = CuantasCaras(filename);
            for (int i = 0; i < ncaras; i++)
            {
                if (SePuedeIncrustar(filename, i))
                {
                    yield return i;
                    foreach (int instancia in InstanciasDeEstilo(filename, i))
                        yield return instancia;
                }
            }
        }
        /// <summary>
        /// THE BOLD AND ITALIC OF A VARIABLE FONT (12-10-2026). A variable font is one file with one
        /// face, its default instance (the regular), and the scan only saw that: a bold text was
        /// measured and drawn with the regular. Its named instances "Bold", "Italic" and "Bold Italic"
        /// are faces too, with the instance in the upper 16 bits of the index, as fontconfig gives
        /// them: FreeType measures that instance, HarfBuzz shapes it and the subset pins its axes
        /// (HbSubset). Only with hb-subset, which is what embeds them as static fonts.
        /// </summary>
        static IEnumerable<int> InstanciasDeEstilo(string filename, int nfaceindex)
        {
            List<int> result = new List<int>();
            if (!HbSubset.Available)
                return result;
            IntPtr namebuffer = Marshal.StringToHGlobalAnsi(filename);
            try
            {
                FT_FaceRec_* aface;
                if (FT.FT_New_Face(FreeTypeLib, (byte*)namebuffer, (IntPtr)nfaceindex, &aface) != 0)
                    return result;
                int instancias = (int)(aface->style_flags.ToInt64() >> 16) & 0x7FFF;
                FT.FT_Done_Face(aface);
                for (int j = 1; j <= instancias; j++)
                {
                    int indice = (j << 16) | nfaceindex;
                    if (FT.FT_New_Face(FreeTypeLib, (byte*)namebuffer, (IntPtr)indice, &aface) != 0)
                        continue;
                    string estilo = aface->style_name == null ? "" : BytePtrToString(aface->style_name);
                    FT.FT_Done_Face(aface);
                    if (estilo == "Bold" || estilo == "Italic" || estilo == "Bold Italic")
                        result.Add(indice);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                Marshal.FreeHGlobal(namebuffer);
            }
            return result;
        }
        /// <summary>How many faces a font file holds: one for a plain font, several for a collection.</summary>
        static int CuantasCaras(string filename)
        {
            int ncaras = 1;
            FT_FaceRec_* aface;
            IntPtr namebuffer = Marshal.StringToHGlobalAnsi(filename);
            try
            {
                // Con -1 FreeType no carga ninguna cara, solo cuenta cuantas hay.
                if (FT.FT_New_Face(FreeTypeLib, (byte*)namebuffer, (IntPtr)(-1), &aface) == 0)
                {
                    ncaras = aface->num_faces.ToInt32();
                    FT.FT_Done_Face(aface);
                }
            }
            catch (Exception)
            {
                ncaras = 1;
            }
            finally
            {
                Marshal.FreeHGlobal(namebuffer);
            }
            return ncaras < 1 ? 1 : ncaras;
        }
        /// <summary>
        /// Opens one face of a font file, reads everything the engine needs to know about it and
        /// closes it again. This is the only place where a font file becomes a <see cref="LogFontFt"/>,
        /// no matter whether it turned up in a directory scan or came back from fontconfig; the
        /// Delphi engine keeps the same function under the same name (rpinfoprovft.pas).
        /// </summary>
        /// <param name="filename">Full path of the font file.</param>
        /// <param name="nfaceindex">Index of the face inside the file.</param>
        /// <returns>The described font.</returns>
        static LogFontFt FillLogFont(string filename, int nfaceindex)
        {
            FT_FaceRec_* aface;
            IntPtr namebuffer = Marshal.StringToHGlobalAnsi(filename);
            try
            {
                CheckFreeType(FT.FT_New_Face(FreeTypeLib, (byte*)namebuffer, (IntPtr)nfaceindex, &aface));
            }
            finally
            {
                Marshal.FreeHGlobal(namebuffer);
            }
            try
            {
                LogFontFt aobj = new LogFontFt();
                aobj.ftlibrary = FreeTypeLib;
                aobj.fullinfo = false;
                aobj.filename = filename;
                aobj.faceIndex = nfaceindex;
                aobj.scalable = (aface->face_flags.ToInt32() & (int)FT_FACE_FLAG.FT_FACE_FLAG_SCALABLE) != 0;
                aobj.type1 = (aface->face_flags.ToInt32() & (int)FT_FACE_FLAG.FT_FACE_FLAG_SFNT) == 0;
                // units_per_EM is zero on a bitmap-only face, and dividing by it would poison every
                // metric that comes after.
                if (aface->units_per_EM == 0)
                    aobj.convfactor = 1;
                else
                    aobj.convfactor = 1000.0 / aface->units_per_EM;
                aobj.widthmult = 1;
                aobj.heightmult = 1;
                string family_name = aface->family_name == null ? "" : BytePtrToString(aface->family_name);
                aobj.postcriptname = family_name.Replace(" ", "");
                aobj.familyname = family_name;
                aobj.fixedpitch = (aface->face_flags.ToInt32() & (int)FT_FACE_FLAG.FT_FACE_FLAG_FIXED_WIDTH) != 0;
                aobj.havekerning = (aface->face_flags.ToInt32() & (int)FT_FACE_FLAG.FT_FACE_FLAG_KERNING) != 0;
                // BBox calcultions are incorrect, it is left unset on purpose
                aobj.ascent = System.Convert.ToInt32(Math.Round(aobj.convfactor * (double)aface->ascender));
                aobj.descent = System.Convert.ToInt32(Math.Round(aobj.convfactor * (double)aface->descender));
                aobj.height = System.Convert.ToInt32(Math.Round(aobj.convfactor * (double)aface->height));
                aobj.leading = System.Convert.ToInt32(Math.Round(aobj.convfactor * (double)aface->height) - (aobj.ascent - aobj.descent));
                aobj.MaxWidth = System.Convert.ToInt32(Math.Round(aobj.convfactor * (double)aface->max_advance_width));
                aobj.Capheight = System.Convert.ToInt32(Math.Round(aobj.convfactor * (double)aface->ascender));
                aobj.stylename = aface->style_name == null ? "" : BytePtrToString(aface->style_name);
                aobj.bold = (aface->style_flags.ToInt32() & (int)FT_STYLE_FLAG.FT_STYLE_FLAG_BOLD) != 0;
                aobj.italic = (aface->style_flags.ToInt32() & (int)FT_STYLE_FLAG.FT_STYLE_FLAG_ITALIC) != 0;
                // The same reading of the name the Delphi engine does: a good number of files carry
                // the style in the name and nowhere else.
                if (!aobj.bold)
                    aobj.bold = (aobj.stylename.ToUpper().IndexOf("BOLD") >= 0)
                        || (aobj.postcriptname.ToUpper().IndexOf("BOLD") >= 0)
                        || (aobj.filename.ToUpper().IndexOf("BOLD") >= 0);
                if (!aobj.italic)
                    aobj.italic = (aobj.stylename.ToUpper().IndexOf("ITALIC") >= 0)
                        || (aobj.stylename.ToUpper().IndexOf("OBLIQUE") >= 0)
                        || (aobj.postcriptname.ToUpper().IndexOf("ITALIC") >= 0)
                        || (aobj.postcriptname.ToUpper().IndexOf("OBLIQUE") >= 0)
                        || (aobj.filename.ToUpper().IndexOf("ITALIC") >= 0)
                        || (aobj.filename.ToUpper().IndexOf("OBLIQUE") >= 0);
                aobj.keyname = (family_name + "____"
                    + (aobj.bold ? "B1" : "B0")
                    + (aobj.italic ? "I1" : "I0")).ToUpper();
                return aobj;
            }
            finally
            {
                CheckFreeType(FT.FT_Done_Face(aface));
            }
        }
        /// <summary>
        /// Returns the described font for a file and face index, reading the file only the first time.
        /// </summary>
        /// <param name="filename">Full path of the font file.</param>
        /// <param name="nfaceindex">Index of the face inside the file.</param>
        /// <returns>The described font.</returns>
        static LogFontFt GetOrAddLogFont(string filename, int nfaceindex)
        {
            string nkey = filename + "|" + nfaceindex.ToString(CultureInfo.InvariantCulture);
            Monitor.Enter(flag);
            try
            {
                if (logfontsbyfile.IndexOfKey(nkey) >= 0)
                    return logfontsbyfile[nkey];
                LogFontFt nfont = FillLogFont(filename, nfaceindex);
                logfontsbyfile.Add(nkey, nfont);
                return nfont;
            }
            finally
            {
                Monitor.Exit(flag);
            }
        }
        private void SelectFont(PDFFont pdfFont)
        {
            SelectFont(pdfFont, "", false);
        }
        /// <summary>
        /// Picks the font for a request. When fontconfig answered, it decides; otherwise the
        /// enumerated list is searched by family and style, exactly as before.
        /// </summary>
        /// <param name="pdfFont">The logical font whose family, bold and italic attributes drive the choice.</param>
        /// <param name="content">Text the font has to be able to draw, empty when coverage does not matter.</param>
        /// <param name="ignoreFamily">True to ask for any font that covers the text, whatever the family.</param>
        private void SelectFont(PDFFont pdfFont, string content, bool ignoreFamily)
        {
            if (FontConfig.Available)
            {
                SelectFontFontConfig(pdfFont, content, ignoreFamily);
                return;
            }
            SelectFontPorNombre(pdfFont);
            // LA MISMA RESERVA QUE HACE FONTCONFIG, PERO A MANO. Donde hay fontconfig se le manda
            // el texto y contesta con una fuente que lo cubre; donde no lo hay -Windows- no existe
            // base de datos de fuentes que sepa de scripts, y hasta aqui el `content` se tiraba a la
            // basura: un informe con japones acababa pidiendo glifos que Arial no tiene y el PDF
            // salia con huecos. Se busca a mano sobre la lista ya enumerada, que es barata de
            // recorrer porque el escaneo inicial ya abrio todos los ficheros una vez.
            if (content.Length > 0)
            {
                int[] faltan = CodigosSinGlifo(currentfont, content);
                if (faltan.Length > 0)
                {
                    LogFontFt cubre = BuscaPorCobertura(faltan,
                        (pdfFont.Style & 1) > 0, (pdfFont.Style & 2) > 0);
                    if (cubre != null)
                        currentfont = cubre;
                }
            }
        }
        /// <summary>
        /// Families that stand in for each other, in order of preference (upper case, as the keys
        /// of the enumerated list are). Liberation and Croscore (Arimo/Tinos/Cousine) are metric
        /// compatible with the Microsoft trio; after them, the sans/serif/mono the platform ships.
        /// </summary>
        private static readonly string[][] AliasesDeFamilia =
        {
            new[] { "ARIAL", "HELVETICA", "LIBERATION SANS", "ARIMO", "ROBOTO", "DEJAVU SANS", "NOTO SANS", "OPEN SANS", "CANTARELL" },
            new[] { "TIMES NEW ROMAN", "TIMES", "LIBERATION SERIF", "TINOS", "NOTO SERIF", "DEJAVU SERIF", "ROBOTO SERIF" },
            new[] { "COURIER NEW", "COURIER", "LIBERATION MONO", "COUSINE", "ROBOTO MONO", "DROID SANS MONO", "DEJAVU SANS MONO", "NOTO SANS MONO", "CUTIVE MONO" },
        };

        /// <summary>The first alias of <paramref name="familia"/> the enumerated list has, same style first, any style after.</summary>
        private LogFontFt BuscarPorAlias(string familia, string sufijo)
        {
            foreach (string[] grupo in AliasesDeFamilia)
            {
                if (Array.IndexOf(grupo, familia) < 0)
                    continue;
                foreach (string alias in grupo)
                {
                    if (alias == familia)
                        continue;
                    int idx = fontlist.IndexOfKey(alias + sufijo);
                    if (idx >= 0)
                        return fontlist[alias + sufijo];
                }
                foreach (string alias in grupo)
                {
                    if (alias == familia)
                        continue;
                    foreach (string key in fontlist.Keys)
                        if (key.StartsWith(alias + "____", StringComparison.Ordinal))
                            return fontlist[key];
                }
                return null;
            }
            return null;
        }

        /// <summary>True on macOS, which .NET Core reports as <see cref="PlatformID.Unix"/>.</summary>
        public static readonly bool IsMacOS = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

        /// <summary>
        /// The family of an X11 font name: "adobe-courier" (foundry-family, as the reports made
        /// with Kylix and the Qt designers carry them) or a whole XLFD
        /// ("-adobe-courier-medium-r-normal--12-..."); empty when the name is not one. Mirrors
        /// RpCTX11Family in rpinfoprovct.pas.
        /// </summary>
        public static string X11Family(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";
            string rest = name.StartsWith("-", StringComparison.Ordinal) ? name.Substring(1) : name;
            int p = rest.IndexOf('-');
            if (p <= 0)
                return "";
            rest = rest.Substring(p + 1);
            p = rest.IndexOf('-');
            if (p >= 0)
                rest = rest.Substring(0, p);
            return rest.Trim();
        }

        /// <summary>
        /// COURIER IS DRAWN WITH COURIER NEW ON MACOS (13-10-2026). Courier.ttc of macOS, embedded
        /// in a PDF or in a print job, restarts some printers (HP M477fdw over AirPrint); Courier
        /// New ships with macOS, has the same widths and prints. Mirrors RpCTFamilyAlias in
        /// rpinfoprovct.pas.
        /// </summary>
        public static string PlatformFamily(string family)
        {
            if (IsMacOS && string.Equals(family, "Courier", StringComparison.OrdinalIgnoreCase))
                return "Courier New";
            return family;
        }

        private static HashSet<string> installedFamilies;
        private static readonly object installedFamiliesLock = new object();

        /// <summary>
        /// Whether a family is installed: fontconfig's list of families where there is fontconfig,
        /// else the enumerated list.
        /// </summary>
        private bool IsInstalledFamily(string family)
        {
            if (string.IsNullOrEmpty(family))
                return false;
            if (!FontConfig.Available)
                return HasFamily(family.ToUpper());
            lock (installedFamiliesLock)
            {
                if (installedFamilies == null)
                    installedFamilies = new HashSet<string>(FontConfig.ListFamilies(false),
                        StringComparer.OrdinalIgnoreCase);
                return installedFamilies.Contains(family);
            }
        }

        /// <summary>
        /// The family a report font asks for outside Windows: its LFontName, but on macOS its
        /// WFontName when the Mac has that family and not the first, as the Core Text provider of
        /// the Delphi engine does (RpCTBaseFontName in rpinfoprovct.pas): a report made with
        /// "DejaVu Sans" for Linux and "Arial" for Windows prints in Arial on a Mac, not in what
        /// fontconfig would substitute. With neither installed, LFontName, and the text finds its
        /// font by coverage.
        /// </summary>
        private string BaseFamily(PDFFont pdfFont)
        {
            string lname = pdfFont.LFontName ?? "";
            if (!IsMacOS)
                return lname;
            string wname = pdfFont.WFontName ?? "";
            if (wname.Length > 0 && !IsInstalledFamily(lname) && IsInstalledFamily(wname))
                return wname;
            return lname;
        }

        /// <summary>Whether the enumerated list has any face of a family (upper case).</summary>
        private bool HasFamily(string family)
        {
            foreach (string key in fontlist.Keys)
                if (key.StartsWith(family + "____", StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// Picks the font for a request from the enumerated list, by family and style, exactly as
        /// this engine has always done when there is no fontconfig to ask.
        /// </summary>
        private void SelectFontPorNombre(PDFFont pdfFont)
        {
            string fontname = "";
            if ((System.Environment.OSVersion.Platform == PlatformID.Unix) || (System.Environment.OSVersion.Platform == PlatformID.MacOSX))
            {
                fontname = BaseFamily(pdfFont).ToUpper();
            }
            else
            {
                fontname = pdfFont.WFontName.ToUpper();
            }
            // An X11 name ("adobe-courier") is the family after its foundry when the list lacks
            // the whole name; the similar names and the aliases below then find "Courier New"
            string x11 = X11Family(fontname);
            if (x11.Length > 0 && !HasFamily(fontname))
                fontname = x11;
            fontname = PlatformFamily(fontname).ToUpper();
            string familyname = fontname;
            string suffix = "";
            bool isbold = (pdfFont.Style & 1) > 0;
            bool isitalic = (pdfFont.Style & 2) > 0;
            if (isbold)
                suffix = "____B1";
            else
                suffix = "____B0";
            if (isitalic)
                suffix = suffix + "I1";
            else
                suffix = suffix + "I0";
            fontname = fontname+suffix;
            if (fontlist.IndexOfKey(fontname) >= 0)
            {
                currentfont = fontlist[fontname];
                return;
            }
            if (substitutes.TryGetValue(fontname, out LogFontFt substitute))
            {
                currentfont = substitute;
                return;
            }
            // Search similar font
            string familyonly = "";

            foreach (string fname in fontlist.Keys)
            {
                int idx = fname.IndexOf(familyname);
                if (idx >= 0)
                {
                    familyonly = fname;
                    idx = fname.IndexOf(suffix);
                    if (idx >= 0)
                    {
                        currentfont = fontlist[fname];
                        return;
                    }
                }
            }
            if (familyonly.Length>0)
            {
                currentfont = fontlist[familyonly];
                return;
            }
            // METRIC ALIASES, the way fontconfig would answer: a report asking for Arial on a
            // machine without it gets Liberation Sans (same metrics), then Arimo, then the sans
            // the platform ships (Roboto on Android, DejaVu on Linux) — never "whatever font
            // happened to be first in a directory listing" (on Android that was AndroidClock).
            LogFontFt porAlias = BuscarPorAlias(familyname, suffix);
            if (porAlias != null)
            {
                currentfont = porAlias;
                substitutes[fontname] = currentfont;
                return;
            }
            if (isbold && isitalic)
            {
                currentfont = defaultfontbit;
            }
            else
                if (isbold && (!isitalic))
                {
                    currentfont = defaultfontb;
                }
                else
                    if ((!isbold) && (isitalic))
                        currentfont = defaultfontit;
                    else
                    {
                        currentfont = defaultfont;
                    }
            substitutes[fontname] = currentfont;
        }
        /// <summary>
        /// Walks the codepoints of a text, joining surrogate pairs and leaving out blanks and
        /// control characters: a font is not to be replaced over a space it does draw anyway.
        /// </summary>
        private static IEnumerable<int> Codigos(string texto)
        {
            for (int i = 0; i < texto.Length; i++)
            {
                int cp;
                if (char.IsHighSurrogate(texto[i]) && (i + 1) < texto.Length
                    && char.IsLowSurrogate(texto[i + 1]))
                {
                    cp = char.ConvertToUtf32(texto[i], texto[i + 1]);
                    i++;
                }
                else
                    cp = texto[i];
                if (cp <= 32 || cp == 0xA0)
                    continue;
                yield return cp;
            }
        }
        /// <summary>
        /// The distinct codepoints of a text this font has no glyph for.
        /// </summary>
        private static int[] CodigosSinGlifo(LogFontFt afont, string content)
        {
            if (afont == null || string.IsNullOrEmpty(content))
                return new int[0];
            var faltan = new List<int>();
            Monitor.Enter(flag);
            try
            {
                afont.OpenFont();
                if (afont.ftface == null)
                    return new int[0];
                foreach (int cp in Codigos(content))
                {
                    if (faltan.Contains(cp))
                        continue;
                    if (FT.FT_Get_Char_Index(afont.ftface, (UIntPtr)(uint)cp) == 0)
                        faltan.Add(cp);
                }
            }
            catch (Exception)
            {
                // Una fuente que no se deja abrir no es motivo para dejar de dibujar: se sigue con
                // la que se habia elegido, con sus huecos, que es lo que pasaba antes de esto.
                return new int[0];
            }
            finally
            {
                Monitor.Exit(flag);
            }
            return faltan.ToArray();
        }
        /// <summary>A stretch of a chunk that is drawn with one font: either the requested one or a fallback.</summary>
        private struct Tramo
        {
            public int Inicio;
            public int Longitud;
            public bool NecesitaReserva;
        }
        /// <summary>
        /// Cuts a chunk into stretches by coverage, so a fallback replaces the font only where the
        /// glyphs are actually missing and the text goes back to the requested font afterwards.
        ///
        /// Mixing Arabic with Spanish never needed this: they land in different bidi runs, so each
        /// one already asked for its own font. Japanese and Spanish are both left to right and share
        /// a run, and replacing the font for the whole run drew "Gracias" with a Japanese monospaced
        /// font, every letter the same width.
        ///
        /// Blanks never break a stretch: they are drawn the same by either font, and breaking on
        /// them would chop a sentence into pieces and shape each one apart for nothing.
        /// </summary>
        /// <param name="texto">The chunk.</param>
        /// <param name="fuente">The font already chosen for it.</param>
        /// <param name="rToL">True for a right to left run, which is never cut: the glyphs of a run come back in visual order and stitching stretches together in logical order would reverse them.</param>
        private static List<Tramo> TroceaPorCobertura(string texto, LogFontFt fuente, bool rToL)
        {
            var lista = new List<Tramo>();
            if (rToL || fuente == null || texto.Length == 0)
            {
                lista.Add(new Tramo { Inicio = 0, Longitud = texto.Length, NecesitaReserva = true });
                return lista;
            }
            bool reservaactual = false;
            bool empezado = false;
            int inicio = 0;
            int i = 0;
            while (i < texto.Length)
            {
                int largo = 1;
                int cp = texto[i];
                if (char.IsHighSurrogate(texto[i]) && (i + 1) < texto.Length
                    && char.IsLowSurrogate(texto[i + 1]))
                {
                    cp = char.ConvertToUtf32(texto[i], texto[i + 1]);
                    largo = 2;
                }
                if (cp > 32 && cp != 0xA0)
                {
                    bool falta = CuantosCubre(fuente, new int[] { cp }) == 0;
                    if (!empezado)
                    {
                        reservaactual = falta;
                        empezado = true;
                    }
                    else if (falta != reservaactual)
                    {
                        lista.Add(new Tramo { Inicio = inicio, Longitud = i - inicio,
                            NecesitaReserva = reservaactual });
                        inicio = i;
                        reservaactual = falta;
                    }
                }
                i += largo;
            }
            lista.Add(new Tramo { Inicio = inicio, Longitud = texto.Length - inicio,
                NecesitaReserva = reservaactual });
            return lista;
        }
        /// <summary>
        /// Bit of OS/2 ulCodePageRange1 that a font must claim to be the idiomatic choice for these
        /// characters, or -1 when they say nothing about a language. Han is written the same way in
        /// Japanese, Chinese and Korean, so a font covering it is not necessarily the right one:
        /// what tells them apart is the company the Han keeps -kana means Japanese, hangul means
        /// Korean- and the codepage the font file itself claims to serve.
        /// </summary>
        private static int PaginaDeCodigoQueTocaria(int[] cps)
        {
            bool han = false;
            foreach (int cp in cps)
            {
                // Kana: solo el japones las usa.
                if ((cp >= 0x3040 && cp <= 0x30FF) || (cp >= 0x31F0 && cp <= 0x31FF))
                    return 17;  // 932, JIS/Japan
                // Hangul, en cualquiera de sus tres bloques.
                if ((cp >= 0x1100 && cp <= 0x11FF) || (cp >= 0xA960 && cp <= 0xA97F)
                    || (cp >= 0xAC00 && cp <= 0xD7FF))
                    return 19;  // 949, Wansung/Korea
                if ((cp >= 0x4E00 && cp <= 0x9FFF) || (cp >= 0x3400 && cp <= 0x4DBF)
                    || (cp >= 0xF900 && cp <= 0xFAFF))
                    han = true;
            }
            // Han a secas, sin nada que lo acompañe: chino.
            if (han)
                return 18;  // 936, chino simplificado
            return -1;
        }
        /// <summary>
        /// Reads ulCodePageRange1 straight out of the OS/2 table of a font file, opening it only to
        /// take those four bytes. Collections are understood, so the face asked for is the face read.
        /// </summary>
        /// <returns>The codepage bits, or zero when the file has nothing to say.</returns>
        private static uint LeePaginasDeCodigo(string filename, int nfaceindex)
        {
            try
            {
                using (var st = new FileStream(filename, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite))
                {
                    var cab = new byte[12];
                    if (st.Read(cab, 0, 12) < 12)
                        return 0;
                    long inicio = 0;
                    if (cab[0] == (byte)'t' && cab[1] == (byte)'t' && cab[2] == (byte)'c'
                        && cab[3] == (byte)'f')
                    {
                        int ncaras = (cab[8] << 24) | (cab[9] << 16) | (cab[10] << 8) | cab[11];
                        if (nfaceindex >= ncaras)
                            return 0;
                        st.Position = 12 + 4 * nfaceindex;
                        var dir = new byte[4];
                        if (st.Read(dir, 0, 4) < 4)
                            return 0;
                        inicio = (uint)((dir[0] << 24) | (dir[1] << 16) | (dir[2] << 8) | dir[3]);
                        st.Position = inicio;
                        if (st.Read(cab, 0, 12) < 12)
                            return 0;
                    }
                    int ntablas = (cab[4] << 8) | cab[5];
                    var reg = new byte[16];
                    for (int i = 0; i < ntablas; i++)
                    {
                        st.Position = inicio + 12 + i * 16;
                        if (st.Read(reg, 0, 16) < 16)
                            return 0;
                        if (reg[0] != (byte)'O' || reg[1] != (byte)'S' || reg[2] != (byte)'/'
                            || reg[3] != (byte)'2')
                            continue;
                        long donde = (uint)((reg[8] << 24) | (reg[9] << 16) | (reg[10] << 8) | reg[11]);
                        // ulCodePageRange1 esta en el byte 78 de la tabla, y solo existe a partir
                        // de la version 1 de OS/2; la version son los dos primeros bytes.
                        st.Position = donde;
                        var ver = new byte[2];
                        if (st.Read(ver, 0, 2) < 2)
                            return 0;
                        if (((ver[0] << 8) | ver[1]) < 1)
                            return 0;
                        st.Position = donde + 78;
                        var cp1 = new byte[4];
                        if (st.Read(cp1, 0, 4) < 4)
                            return 0;
                        return (uint)((cp1[0] << 24) | (cp1[1] << 16) | (cp1[2] << 8) | cp1[3]);
                    }
                }
            }
            catch (Exception)
            {
                // Un fichero que no se deja leer no decide nada; se queda sin voto.
            }
            return 0;
        }
        /// <summary>
        /// How many of those codepoints the font has a glyph for. The face is opened on the side and
        /// closed again when it was not already open: a sweep must not leave every font on the
        /// machine resident just because one line of text carried an unusual script.
        /// </summary>
        private static int CuantosCubre(LogFontFt afont, int[] cps)
        {
            string facekey = afont.filename + "|"
                + afont.faceIndex.ToString(CultureInfo.InvariantCulture);
            FT_FaceRec_* aface;
            bool prestada = LogFontFt.FontFaces.IndexOfKey(facekey) >= 0;
            if (prestada)
                aface = (FT_FaceRec_*)LogFontFt.FontFaces[facekey];
            else
            {
                IntPtr namebuffer = Marshal.StringToHGlobalAnsi(afont.filename);
                try
                {
                    if (FT.FT_New_Face(FreeTypeLib, (byte*)namebuffer,
                            (IntPtr)afont.faceIndex, &aface) != 0)
                        return 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(namebuffer);
                }
            }
            try
            {
                int cubre = 0;
                foreach (int cp in cps)
                {
                    if (FT.FT_Get_Char_Index(aface, (UIntPtr)(uint)cp) != 0)
                        cubre++;
                }
                return cubre;
            }
            finally
            {
                if (!prestada)
                    FT.FT_Done_Face(aface);
            }
        }
        /// <summary>
        /// Looks in the enumerated list for a font that can draw the codepoints the chosen one is
        /// missing, same style first. The answer is remembered by set of characters and style, so
        /// the sweep happens once per script and not once per line of text.
        /// </summary>
        /// <returns>The font that covers most of them, or null when not one covers a single one.</returns>
        private static LogFontFt BuscaPorCobertura(int[] faltan, bool bold, bool italic)
        {
            var ordenados = new List<int>(faltan);
            ordenados.Sort();
            var clave = new StringBuilder();
            foreach (int cp in ordenados)
            {
                clave.Append(cp.ToString(CultureInfo.InvariantCulture));
                clave.Append(',');
            }
            clave.Append(bold ? "B1" : "B0");
            clave.Append(italic ? "I1" : "I0");
            string nkey = clave.ToString();
            Monitor.Enter(flag);
            try
            {
                int idx = reservaporcobertura.IndexOfKey(nkey);
                if (idx >= 0)
                    return reservaporcobertura.Values[idx];
                int bitquetoca = PaginaDeCodigoQueTocaria(faltan);
                LogFontFt mejor = null;
                int mejorcubre = 0;
                bool mejoridiomatica = false;
                // Una vuelta por estilo: primero las del mismo, para que un texto en negrita no acabe
                // en redonda solo porque la redonda va antes en la lista, y uno en negrita cursiva
                // acabe en la negrita cuando la cursiva no lleva esas letras.
                foreach (int estilo in TGlyphPos.FaceStyles[(bold ? 1 : 0) | (italic ? 2 : 0)])
                {
                    foreach (LogFontFt candidata in fontlist.Values)
                    {
                        if (candidata.bold != ((estilo & 1) > 0) || candidata.italic != ((estilo & 2) > 0))
                            continue;
                        if ((!candidata.scalable) || candidata.type1)
                            continue;
                        if (!SePuedeIncrustar(candidata.filename, candidata.faceIndex))
                            continue;
                        int cubre = CuantosCubre(candidata, faltan);
                        if (cubre == 0)
                            continue;
                        // Solo se pregunta por el idioma a las que ya cubren todo: leer la OS/2 de
                        // las que no sirven de nada seria pagar por una respuesta que no se usa.
                        bool idiomatica = (bitquetoca >= 0) && (cubre == faltan.Length)
                            && ((LeePaginasDeCodigo(candidata.filename, candidata.faceIndex)
                                 & (1u << bitquetoca)) != 0);
                        bool ganamejor;
                        if (idiomatica != mejoridiomatica)
                            ganamejor = idiomatica;
                        else
                            ganamejor = cubre > mejorcubre;
                        if (ganamejor)
                        {
                            mejorcubre = cubre;
                            mejor = candidata;
                            mejoridiomatica = idiomatica;
                            // Cubre todo y ademas dice servir a ese idioma: no hay nada mejor que
                            // buscar. Si nadie lo dice, se sigue mirando por si aparece.
                            if ((cubre == faltan.Length) && ((bitquetoca < 0) || idiomatica))
                                break;
                        }
                    }
                    if ((mejorcubre == faltan.Length) && ((bitquetoca < 0) || mejoridiomatica))
                        break;
                }
                reservaporcobertura.Add(nkey, mejor);
                return mejor;
            }
            finally
            {
                Monitor.Exit(flag);
            }
        }
        /// <summary>
        /// Asks fontconfig for the font, and asks a second time without a family when the answer is
        /// no good: nothing matched, the file is not one this engine can embed, or what came back
        /// has no outlines at all. Mirrors SelectFontFontConfig in rpinfoprovft.pas.
        /// </summary>
        private void SelectFontFontConfig(PDFFont pdfFont, string content, bool ignoreFamily)
        {
            bool matched = SelectFontFontConfigInt(pdfFont, content, ignoreFamily);
            if (ignoreFamily)
                return;
            if ((!matched) || (currentfont == null) || (!currentfont.scalable))
                SelectFontFontConfigInt(pdfFont, content, true);
        }
        /// <summary>Returns true when fontconfig answered with a font this engine can use, in which case it is now the current one.</summary>
        private bool SelectFontFontConfigInt(PDFFont pdfFont, string content, bool ignoreFamily)
        {
            string familyname = BaseFamily(pdfFont);
            // Helvetica is not a font that exists on a Linux box, it is a name a report carries from
            // its PostScript past. The Delphi engine sends it to Cantarell and so does this one. A
            // Mac has it (and the Core Text provider uses it).
            if (familyname == "Helvetica" && !IsMacOS)
                familyname = "Cantarell";
            familyname = PlatformFamily(familyname);
            if (ignoreFamily)
                familyname = "";
            // Bold and italic are read from the flags and not from the Style bits, the way the
            // Delphi engine reads them (rpinfoprovft.pas:1701). PDFFont keeps both and nothing
            // guarantees they agree: the font built on the fly for the missing-glyph fallback sets
            // the flags and leaves Style at zero, and reading Style there would ask fontconfig for
            // a regular face while the text being measured is bold.
            string nfile;
            int nfaceindex;
            if (!FontConfig.Match(familyname, pdfFont.Bold, pdfFont.Italic, content, out nfile, out nfaceindex))
                return false;
            if (!SePuedeIncrustar(nfile, nfaceindex))
                return false;
            currentfont = GetOrAddLogFont(nfile, nfaceindex);
            return true;
        }
        /// <summary>
        /// Says whether this engine can actually print with a font file. Fontconfig knows every font
        /// on the machine; this engine knows plain TrueType and Type 1, which is what the directory
        /// scan has always looked for ("*.TTF|*.ttf|*.pf*"). An OpenType with CFF outlines or a
        /// collection would be measured with FreeType and then handed to a TrueType subsetter that
        /// cannot read it, so it is turned down here and the caller asks again.
        /// </summary>
        private static bool SePuedeIncrustar(string nfile, int nfaceindex)
        {
            // Con hb-subset delante no hay limite que poner: sabe de CFF, de colecciones y de
            // fuentes variables, y la cara que se le pide es la que midio FreeType.
            HbSubset.Init();
            if (HbSubset.Available)
                return true;
            // Sin el, este motor solo sabe desmontar TrueType llano —`glyf` y `loca`—, que es lo
            // que su escaneo de directorios busca ("*.TTF|*.ttf|*.pf*"). Un .otf o una coleccion
            // se embeberian enteros, que funciona pero engorda el PDF sin necesidad.
            if (nfaceindex != 0)
                return false;
            string next = Path.GetExtension(nfile);
            if (string.IsNullOrEmpty(next))
                return false;
            next = next.ToLower();
            return (next == ".ttf") || next.StartsWith(".pf");
        }
		/// <summary>Selects the font matching <paramref name="pdfFont"/> and populates <paramref name="data"/> with its metrics, embedded font stream and glyph-width cache, applying OS/2 table overrides to match GDI/DirectWrite line spacing.</summary>
		/// <param name="pdfFont">The logical font whose family, bold and italic attributes drive font selection.</param>
		/// <param name="data">The metric container to fill.</param>
		public override void FillFontData(PDFFont pdfFont, TTFontData data)
        {
            FillFontData(pdfFont, data, "");
        }
        /// <summary>Same as <see cref="FillFontData(PDFFont,TTFontData)"/>, but stating which text the font has to be able to draw, so the choice can fall back to a font that covers the script at hand.</summary>
        /// <param name="pdfFont">The logical font whose family, bold and italic attributes drive font selection.</param>
        /// <param name="data">The metric container to fill.</param>
        /// <param name="content">The text the font has to cover, empty when coverage does not matter.</param>
        public void FillFontData(PDFFont pdfFont, TTFontData data, string content)
        {
            InitLibrary();
            SelectFont(pdfFont, content, false);
            if (currentfont == null)
                throw new Exception("No font available for " + pdfFont.GetFontFamily());
            RellenarLasMetricas(pdfFont, data, currentfont);
        }
        /// <summary>
        /// LAS MÉTRICAS DE LA CARA QUE SE PIDE, SIN PASAR POR EL NOMBRE (30-09-2026).
        ///
        /// Aquí no se elige fuente: la cara viene dada. Existe porque un índice de glifo sólo vale
        /// en la cara que lo produjo, y el conformado dibuja cada tramo con la que lo cubre: esos
        /// glifos necesitan su propio contenedor —su fichero y su índice de cara— o acaban en el
        /// subconjunto de la fuente equivocada. Ver `TGlyphPos.FaceKey`.
        /// </summary>
        /// <param name="pdfFont">La fuente lógica de la que viene el tramo.</param>
        /// <param name="data">El contenedor de métricas a llenar.</param>
        /// <param name="faceKey">La cara, como `TGlyphPos.FaceKey`: «fichero|índice».</param>
        /// <returns>true si la ha llenado; false si la clave no nombra una cara que se pueda abrir,
        /// y entonces quien llama sigue con la fuente que resolvió el nombre.</returns>
        public override bool FillFontDataForFace(PDFFont pdfFont, TTFontData data, string faceKey)
        {
            InitLibrary();
            LogFontFt cara = CaraDeLaClave(faceKey);
            if (cara == null)
                return false;
            RellenarLasMetricas(pdfFont, data, cara);
            return true;
        }
        /// <summary>
        /// La cara que nombra una clave «fichero|índice» (ver `TGlyphPos.FaceKey`), o null si la
        /// clave no dice nada. Una sola vez porque la piden dos sitios: medir un glifo contra su
        /// cara, y darle a esa cara su propio contenedor de métricas.
        /// </summary>
        /// <param name="faceKey">La clave de la cara, o null/vacía si no se sabe.</param>
        /// <returns>La cara, o null.</returns>
        private static LogFontFt CaraDeLaClave(string faceKey)
        {
            if (string.IsNullOrEmpty(faceKey))
                return null;
            int corte = faceKey.LastIndexOf('|');
            if (corte <= 0)
                return null;
            if (!int.TryParse(faceKey.Substring(corte + 1), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out int indiceCara))
                return null;
            return GetOrAddLogFont(faceKey.Substring(0, corte), indiceCara);
        }
        /// <summary>
        /// Las métricas de una cara ya elegida. Es el cuerpo de <see cref="FillFontData(PDFFont,TTFontData,string)"/> desde que
        /// la cara está decidida, aparte para que también pueda llenarse la de un tramo que se
        /// conformó con otra.
        /// </summary>
        /// <param name="pdfFont">La fuente lógica pedida, que decide el sufijo del nombre PostScript.</param>
        /// <param name="data">El contenedor de métricas a llenar.</param>
        /// <param name="cara">La cara de la que salen las métricas.</param>
        private void RellenarLasMetricas(PDFFont pdfFont, TTFontData data, LogFontFt cara)
        {
            data.IsUnicode = true;
            if (!cara.type1)
            {
                Monitor.Enter(flag);
                try
                {
                    if (data.FontData == null)
                    {
                        //if (FontStreams.IndexOfKey(cara.keyname) >= 0)
                        //{
                        //    data.FontData = new AdvFontData();
                        //    data.FontData.Data = FontStreams[cara.keyname].ToArray();
                        //}
                        MemoryStream nstream = StreamUtil.FileToMemoryStream(cara.filename);
                        data.FontData = new AdvFontData();
                        data.FontData.Data = nstream.ToArray();
                        if(!FontStreams.ContainsKey(cara.keyname))
                            FontStreams.Add(cara.keyname, nstream);
                    }
                }
                finally
                {
                    Monitor.Exit(flag);
                }
            }
            data.PostcriptName = cara.postcriptname;
            // LA CARA DE LA QUE SALEN ESTAS MÉTRICAS, para que quien tenga glifos pueda saber si son
            // de ÉSTA o de otra que responde al mismo nombre de familia (ver TGlyphPos.FaceKey).
            data.FaceKey = ClaveDeCara(cara);
            data.FontFamily = cara.familyname;
            data.FaceName = cara.familyname;
            data.Ascent = cara.ascent;
            data.Descent = cara.descent;
            data.Leading = cara.leading;
            data.Height = cara.height > 0 ? cara.height : cara.ascent - cara.descent + cara.leading;

            // Override with OS/2 table metrics to match DirectWrite/GDI
            if (data.FontData != null && data.FontData.Data != null)
            {
                var os2 = ReadOS2Metrics(data.FontData.Data);
                if (os2.Found)
                {
                    // Use same scaling as InitLibrary: value * convfactor (where convfactor = 1000/unitsPerEM)
                    double cf = cara.convfactor;

                    // DirectWrite checks fsSelection bit 7 (USE_TYPO_METRICS):
                    //   When set: uses sTypoAscender/sTypoDescender/sTypoLineGap for everything
                    //   When not set: Ascent/Descent from usWinAscent/usWinDescent,
                    //                  but Height from hhea (= ascender-descender+lineGap), matching GDI's GetLineSpacing

                    if (os2.UseTypoMetrics)
                    {
                        // USE_TYPO_METRICS: use sTypo* values directly
                        int dwAscent = os2.sTypoAscender;
                        int dwDescent = -os2.sTypoDescender; // sTypoDescender is negative
                        int dwLineGap = os2.sTypoLineGap;

                        data.Ascent = (int)Math.Round(cf * dwAscent);
                        data.Descent = -(int)Math.Round(cf * dwDescent);
                        data.Height = (int)Math.Round(cf * (dwAscent + dwDescent + dwLineGap));
                        data.Leading = data.Height - data.Ascent + data.Descent;
                    }
                    else
                    {
                        // Non-USE_TYPO_METRICS: 
                        //   Ascent/Descent from OS/2 usWinAscent/usWinDescent (matches GDI GetCellAscent/GetCellDescent)
                        //   Height from hhea table (matches GDI GetLineSpacing), keep original FreeType value
                        data.Ascent = (int)Math.Round(cf * os2.usWinAscent);
                        data.Descent = -(int)Math.Round(cf * os2.usWinDescent);
                        // data.Height stays as cara.height (hhea-based, already set above)
                        data.Leading = data.Height - data.Ascent + data.Descent;
                    }
                    Debug.WriteLine($"[FT-FillFontData-OS2] Font={cara.familyname}, UseTypo={os2.UseTypoMetrics}, Ascent={data.Ascent}, Descent={data.Descent}, Height={data.Height}, Leading={data.Leading}");
                }
                else
                {
                    Debug.WriteLine($"[FT-FillFontData-hhea] Font={cara.familyname}, Ascent={data.Ascent}, Descent={data.Descent}, Height={data.Height}, Leading={data.Leading}");
                }
            }
            data.CapHeight = cara.Capheight;
            data.Encoding = "WinAnsiEncoding";
            data.FontWeight = 0;
            data.MaxWidth = cara.MaxWidth;
            data.AvgWidth = cara.avCharWidth;
            data.HaveKerning = cara.havekerning;
            data.StemV = 0;
            data.FontStretch = "/Normal";
            data.FontBBox = cara.BBox;
            data.LogFont = cara;
            if (cara.italic)
                data.ItalicAngle = -15;
            else
                data.ItalicAngle = 0;
            data.StyleName = cara.stylename;
            data.Flags = 32;
            if (cara.fixedpitch)
                data.Flags = data.Flags + 1;
            if (pdfFont.Bold)
                data.PostcriptName = data.PostcriptName + ",Bold";
            if (pdfFont.Italic)
            {
                if (pdfFont.Bold)
                    data.PostcriptName = data.PostcriptName + "Italic";
                else
                    data.PostcriptName = data.PostcriptName + ",Italic";
            }
            data.Type1 = cara.type1;
            // Assign widths list
            Monitor.Enter(WidthsCache);
            try
            {
                WidthsCache.Clear();
                
                if (WidthsCache.IndexOfKey(data.PostcriptName) < 0)
                {
                    SortedList<char, GlyphInfo> nlist = new SortedList<char, GlyphInfo>();
                    WidthsCache.Add(data.PostcriptName, nlist);
                    data.CacheWidths = nlist;
                }
                else
                    data.CacheWidths = WidthsCache[data.PostcriptName];
            }
            finally
            {
                Monitor.Exit(WidthsCache);
            }

        }
        /// <summary>Returns the advance width of <paramref name="charCode"/> scaled to 1000 units per em, caching the result on <paramref name="data"/>.</summary>
        /// <param name="pdfFont">The logical font the character belongs to.</param>
        /// <param name="data">The metric container that caches glyph widths.</param>
        /// <param name="charCode">The character to measure.</param>
        /// <returns>The advance width of the character.</returns>
        public override double GetCharWidth(PDFFont pdfFont, TTFontData data,
				 char charCode)
        {
            int glyphindex; ;
            double newwidth;
            if (data.CacheWidths.IndexOfKey(charCode) >= 0)
            {
                GlyphInfo ninfo = data.CacheWidths[charCode];
                newwidth = ninfo.Width;
                glyphindex = ninfo.Glyph;
            }
            else
            {
                InitLibrary();

                int aint = (int)charCode;
                if (data.Widths.IndexOfKey(charCode) >= 0)
                {
                    return data.Widths[charCode];
                }
                LogFontFt cfont = (LogFontFt)data.LogFont;
                cfont.OpenFont();
                data.UnitsPerEM = cfont.ftface->units_per_EM;

                double awidth = 0;
                Monitor.Enter(flag);
                try
                {
                    if (data.Widths.IndexOfKey(charCode) >= 0)
                    {
                        newwidth = data.Widths[charCode];
                    }
                    else
                    {
                        // uint glyphIndex = cfont.ftface.GetCharIndex(charCode);
                        uint charcodeUint = (uint)charCode;
                        var charcodePointer = &charcodeUint;
                        uint glyphIndex = FT.FT_Get_Char_Index(cfont.ftface, (UIntPtr)charcodeUint);
                        //cfont.ftface.LoadGlyph(glyphIndex, LoadFlags.NoScale, LoadTarget.Normal);
                        CheckFreeType(FT.FT_Load_Glyph(cfont.ftface, glyphIndex, FT_LOAD.FT_LOAD_NO_SCALE));

                        //if (0 == FT.FT_Load_Char(cfont.iface, (uint)charCode, (int)FT.FT_LOAD_NO_SCALE))
                        //cfont.ftface.LoadChar((uint)charCode, SharpFont.LoadFlags.NoScale, SharpFont.LoadTarget.Normal);
                        {
                            //FT_FaceRec aface = (FT_FaceRec)Marshal.PtrToStructure(cfont.iface, typeof(FT_FaceRec));
                            //FT_GlyphSlotRec aglyph = (FT_GlyphSlotRec)Marshal.PtrToStructure(aface.glyph, typeof(FT_GlyphSlotRec));
                            //SharpFont.GlyphSlot aglyph = cfont.ftface.Glyph;
                            var aglyph = cfont.ftface->glyph;


                            //ushort width1 = (ushort)(aglyph.LinearHorizontalAdvance.Value >> 16);
                            //ushort width2 = (ushort)(aglyph.LinearHorizontalAdvance.Value & 0x0000FFFF);
                            //double dwidth = width1 + width2 / (double)65535;

                            // double scalex = cfont.ftface.Size.Metrics.ScaleX / 1000;
                            // double dwidth = aglyph.Metrics.Width.Value;
                            // dwidth = dwidth / scalex;
                            // awidth = cfont.widthmult * dwidth;
                            // Obtener el avance horizontal en unidades internas (design units)



                            // long advanceWidth = aglyph.Metrics.HorizontalAdvance.Value; // Unidades internas
                            long advanceWidth = aglyph->metrics.horiAdvance.ToInt64(); // Unidades internas

                            // UnitsPerEM de la fuente
                            // long unitsPerEM = cfont.ftface.UnitsPerEM;
                            long unitsPerEM = cfont.ftface->units_per_EM;



                            // Opcional: Escalar el ancho a píxeles
                            double scaleFactor = 1000.0 / unitsPerEM; // Asume 1000 como base
                            double scaledWidth = advanceWidth * scaleFactor;
                            awidth = scaledWidth;
                        }
                        newwidth = awidth;
                        data.Widths[charCode] = awidth;
                        //data.Glyphs[charCode] = System.Convert.ToInt32(FT.FT_Get_Char_Index(cfont.iface, charCode));

                        data.Glyphs[charCode] = Convert.ToInt32(glyphIndex);
                        if (data.FirstLoaded > aint)
                            data.FirstLoaded = aint;
                        if (data.LastLoaded < aint)
                            data.LastLoaded = aint;
                        GlyphInfo ninfo = new GlyphInfo();
                        ninfo.Glyph = Convert.ToInt32(glyphIndex);
                        ninfo.Width = newwidth;
                        if (data.CacheWidths.IndexOfKey(charCode) < 0)
                        {
                            data.CacheWidths.Add(charCode, ninfo);
                        }

                    }
                }
                finally
                {
                    Monitor.Exit(flag);
                }
            }

            return newwidth;
        }
        /// <summary>Returns the kerning adjustment between two adjacent characters scaled to 1000 units per em, or 0 when the font has no kerning, caching the result on <paramref name="data"/>.</summary>
        /// <param name="pdfFont">The logical font the characters belong to.</param>
        /// <param name="data">The metric container that caches kerning pairs.</param>
        /// <param name="leftChar">The left character of the pair.</param>
        /// <param name="rightChar">The right character of the pair.</param>
        /// <returns>The kerning adjustment for the pair.</returns>
        public override int GetKerning(PDFFont pdfFont, TTFontData data,
				 char leftChar, char rightChar)
        {
            LogFontFt cfont = (LogFontFt)data.LogFont;
            if (!cfont.havekerning)
                return 0;
            int nresult = 0;
            //string nkerning = ""+leftChar+rightChar;
            ulong nkerning = (ulong)((int)leftChar << 32) + (ulong)rightChar;

            if (data.Kernings.IndexOfKey(nkerning) >= 0)
            {
                return data.Kernings[nkerning];
            }
            cfont.OpenFont();
            Monitor.Enter(flag);
            try
            {
                if (data.Kernings.IndexOfKey(nkerning) >= 0)
                {
                    nresult = data.Kernings[nkerning];
                }
                //uint w1 = FT.FT_Get_Char_Index(cfont.iface,(uint)leftChar);
                // uint w1 = cfont.ftface.GetCharIndex((uint)leftChar);
                uint lchar = (uint)leftChar;
                var lcharPtr = &lchar;
                uint w1 = FT.FT_Get_Char_Index(cfont.ftface,(UIntPtr)lcharPtr);
                if (w1 > 0)
                {
                    uint rchar = (uint)rightChar;
                    var lrchar = &rightChar;
                    //uint w2 = FT.FT_Get_Char_Index(cfont.iface, (uint)rightChar);
                    uint w2 = FT.FT_Get_Char_Index(cfont.ftface,(UIntPtr)rightChar);
                    if (w2 > 0)
                    {
                        FT_Vector_ akerning;
                        FT_Vector_* kerningPointer = &akerning;
                        
                        CheckFreeType(FT.FT_Get_Kerning(cfont.ftface,w1,w2,FT_Kerning_Mode_.FT_KERNING_UNSCALED, kerningPointer));
                        // SharpFont.FTVector26Dot6 akerning = cfont.ftface.GetKerning(w1, w2, SharpFont.KerningMode.Unscaled);
                        nresult = System.Convert.ToInt32(Math.Round(cfont.widthmult*-akerning.x.ToInt32()));
                    }
                    else
                        data.Kernings.Add(nkerning, 0);
                }
                else
                    data.Kernings.Add(nkerning, 0);
            }
            finally
            {
                Monitor.Exit(flag);
            }
            return nresult;
        }
        /// <summary>Whether the face of a font file (lower 16 bits of the index in a collection) has CFF outlines (sfnt 'OTTO').</summary>
        private static bool CaraConContornosCFF(byte[] datos, int indiceCara)
        {
            long dir = DirectorioDeCara(datos, indiceCara);
            return dir >= 0 && PDFCanvas.SfntIsCFF(datos, dir);
        }
        /// <summary>The offset of the table directory of a face (lower 16 bits of the index in a collection), -1 when it cannot be read.</summary>
        private static long DirectorioDeCara(byte[] datos, int indiceCara)
        {
            if (datos == null || datos.Length < 16)
                return -1;
            long dir = 0;
            if (datos[0] == 't' && datos[1] == 't' && datos[2] == 'c' && datos[3] == 'f')
            {
                long rec = 12 + (long)(indiceCara & 0xFFFF) * 4;
                if (rec + 4 > datos.Length)
                    return -1;
                dir = ((long)datos[rec] << 24) | ((long)datos[rec + 1] << 16) | ((long)datos[rec + 2] << 8) | datos[rec + 3];
            }
            return dir;
        }
        /// <summary>Builds a subsetted TrueType font stream containing only the glyphs used in <paramref name="data"/>.</summary>
        /// <param name="data">The metric container holding the used glyphs and the source font bytes.</param>
        /// <returns>A memory stream with the subsetted font.</returns>
        public override MemoryStream GetFontStream(TTFontData data)
        {
            // HB-SUBSET SI ESTA, EL DE CASA SI NO — la misma eleccion en ejecucion que hace el
            // motor Delphi (rpinfoprovft.pas GetFontStream). El de casa sabe de `glyf` y `loca`;
            // hb-subset sabe ademas de CFF, colecciones y variables.
            int caraSubset = data.LogFont is LogFontFt lfs ? lfs.faceIndex : 0;
            // COMPACTO: los glifos se renumeran y el subset pesa lo que pesan sus glifos, no
            // el hueco hasta el mayor (Arial con RETAIN_GIDS: 156 KB; compacto: ~35 KB). El
            // contenido de la pagina ya lleva los indices viejos: el mapa viejo -> nuevo se
            // deja en `data.GlyphMap` y el escritor de PDF lo vuelca en un /CIDToGIDMap. Si la
            // biblioteca no trae la API de plan, `HbSubset` conserva los indices y el mapa
            // vuelve null: mismo PDF que hasta ahora.
            //
            // NOT FOR CFF OUTLINES (12-10-2026): the PDF declares them as a CIDFontType0, which has
            // no /CIDToGIDMap and takes the CID as the glyph number, so they keep their numbers.
            // Except a CID-keyed CFF whose CIDs are its glyph numbers (18-11-2026): it is renumbered
            // without a map, its charset keeps the CIDs (HbSubset, CFFKeepsCIDs).
            SortedList<int, int> mapa;
            bool cff = CaraConContornosCFF(data.FontData.Data, caraSubset);
            bool cffConservaCids = false;
            if (cff)
            {
                bool porCid;
                cffConservaCids = PDFCanvas.CFFGlyphsAreCIDs(data.FontData.Data,
                    DirectorioDeCara(data.FontData.Data, caraSubset), out porCid) && porCid;
            }
            byte[] porHarfBuzz = HbSubset.Subset(data.FontData.Data, caraSubset, data.Glyphs.Values,
                !cff, cffConservaCids, !data.IsUnicode, out mapa);
            data.CFFKeepsCIDs = porHarfBuzz != null && cffConservaCids;
            if (porHarfBuzz != null)
            {
                data.GlyphMap = mapa;
                // The instance holds only the glyphs used
                data.FontProgramIsSubset = true;
                return new MemoryStream(porHarfBuzz);
            }
            data.GlyphMap = null;

            Dictionary<int, int[]> glyps = new Dictionary<int, int[]>();
            foreach (char xchar in data.Glyphs.Keys)
            {
                int gl = (int)data.Glyphs[xchar];
                double width = data.Widths[xchar];
                if (!glyps.ContainsKey(gl))
                    glyps[gl] = new int[] { gl, (int)Math.Round(width), (int)xchar };
            }
            TrueTypeFontSubSet subset = new TrueTypeFontSubSet(data.PostcriptName, data.FontData.Data,
                glyps, 0);
            byte[] nresult = subset.Execute();
            data.FontProgramIsSubset = subset.Subsetted;
            return new MemoryStream(nresult);
        }

        /// <summary>Initializes a new provider, initializing the FreeType library and enumerating the system fonts.</summary>
        public FontInfoFt()
        {
            InitLibrary();
        }
        /// <summary>Releases resources held by the provider. Currently a no-op because FreeType faces are shared and cached statically.</summary>
        public void Dispose()
        {

        }
        /// <summary>Returns the path of the Windows system FONTS directory ending with a directory separator.</summary>
        /// <returns>The system fonts directory path.</returns>
        static public string GetFontPath()
        {
            string systemPath = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string result = Path.GetDirectoryName(systemPath)
                + Path.DirectorySeparatorChar 
                + "FONTS"
                + Path.DirectorySeparatorChar;
                return result;
        }


        /// <summary>
        /// The font files under a directory, recursively, skipping whatever cannot be read: on
        /// Android /data/fonts exists but is not readable by an app, and a single denied
        /// directory must not leave the process with no fonts at all.
        /// </summary>
        private static string[] FicherosDeFuentes(string ndir)
        {
#if NETFRAMEWORK
            const string patrones = "*.TTF|*.ttf|*.pf*|*.TTC|*.ttc|*.OTF|*.otf";
            try
            {
                return StreamUtil.GetFiles(ndir, patrones, SearchOption.AllDirectories);
            }
            catch (Exception)
            {
                return new string[0];
            }
#else
            var opciones = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                MatchCasing = MatchCasing.CaseInsensitive,
            };
            var resultado = new System.Collections.Generic.List<string>();
            var vistos = new System.Collections.Generic.HashSet<string>();
            try
            {
                // Case-insensitive matching: the upper/lower-case pairs of the pattern list collapse.
                foreach (string patron in new[] { "*.ttf", "*.pf*", "*.ttc", "*.otf" })
                    foreach (string f in Directory.EnumerateFiles(ndir, patron, opciones))
                        if (vistos.Add(f))
                            resultado.Add(f);
            }
            catch (Exception)
            {
                // The root itself is not readable: nothing from here.
            }
            return resultado.ToArray();
#endif
        }

        /// <summary>
        /// Returns the directories to scan for fonts on this platform. This is the road taken when
        /// there is no fontconfig to ask -Windows, Android, a stripped container-, so it never
        /// throws: a machine with no font database still gets a list of the usual places, and the
        /// application can add its own through <see cref="ExtraFontDirectories"/>.
        /// </summary>
        /// <returns>The font directories to enumerate, without repetitions.</returns>
        public static Strings GetFontDirectories()
        {
            Strings dirs = new Strings();
            Strings afile = null;
            // What the application brought with it comes first: on Android that is the only place
            // where a font with the right metrics is going to be.
            foreach (string nextra in ExtraFontDirectories)
                dirs.Add(nextra);
            // .NET Core reports macOS as Unix: it went to the Linux branch and found no fonts
            switch (IsMacOS ? PlatformID.MacOSX : System.Environment.OSVersion.Platform)
            {
                case PlatformID.MacOSX:
                    dirs.Add("/Library/Fonts");
                    string machome = System.Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (!string.IsNullOrEmpty(machome))
                        dirs.Add(Path.Combine(machome, "Library", "Fonts"));
                    // Supplemental (Arial, Courier New...) is scanned with it
                    dirs.Add("/System/Library/Fonts");
                    break;
                case PlatformID.Unix:
                    if (File.Exists("/etc/fonts/fonts.conf"))
                    {
                        afile = new Strings();
                        try
                        {
                            afile.LoadFromFile("/etc/fonts/fonts.conf");
                        }
                        catch (Exception)
                        {
                            afile = null;
                        }
                    }
                    if (afile == null)
                    {
                        // No fontconfig configuration to read the directories from. The Delphi engine
                        // falls back to a fixed list and so does this one, plus the two places
                        // Android keeps its fonts in. Missing directories are dropped by the scan.
                        AddFontDirectory(dirs, "/usr/share/fonts");
                        AddFontDirectory(dirs, "/usr/local/share/fonts");
                        AddFontDirectory(dirs, "/system/fonts");
                        AddFontDirectory(dirs, "/system/font");
                        AddFontDirectory(dirs, "/data/fonts");
                        string nhome = System.Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                        if (!string.IsNullOrEmpty(nhome))
                        {
                            AddFontDirectory(dirs, Path.Combine(nhome, ".fonts"));
                            AddFontDirectory(dirs, Path.Combine(nhome, ".local", "share", "fonts"));
                        }
                        break;
                    }
                    string nstring = afile.ToSemiColon();
         int index = nstring.IndexOf("<dir");
         if (index >= 0)
            nstring = nstring.Substring(index + 4, nstring.Length  - (index + 4));
         index = nstring.IndexOf(">");
         if (index >= 0)
            nstring = nstring.Substring(index + 1, nstring.Length - (index + 1));
         index = nstring.IndexOf("</dir");
         while (index >= 0)
         {
            string ndir = nstring.Substring(0,index);
            dirs.Add(ndir);
            nstring = nstring.Substring(index+4,nstring.Length-(index+4));
            
            index = nstring.IndexOf("<dir");
            if (index >= 0)
               nstring = nstring.Substring(index + 4, nstring.Length - (index + 4));
            index = nstring.IndexOf(">");
            if (index >= 0)
               nstring = nstring.Substring(index + 1, nstring.Length - (index + 1));
            index = nstring.IndexOf("</dir");
         }
                    // fonts.conf was read but there is no fontconfig to interpret it, so the usual
                    // places go in as well; the repeated ones are dropped below.
                    AddFontDirectory(dirs, "/usr/share/fonts");
                    AddFontDirectory(dirs, "/usr/local/share/fonts");
                    break;
                default:
                    dirs.Add(GetFontPath());
                    // Also add user-local fonts directory (Windows 10+)
                    string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (!string.IsNullOrEmpty(localAppData))
                    {
                        string userFonts = Path.Combine(localAppData, "Microsoft", "Windows", "Fonts");
                        if (Directory.Exists(userFonts))
                            dirs.Add(userFonts);
                    }
                    break;
            }
            Strings nresult = new Strings();
            foreach (string ndir in dirs)
            {
                if (string.IsNullOrEmpty(ndir))
                    continue;
                if (nresult.IndexOf(ndir) < 0)
                    nresult.Add(ndir);
            }
            return nresult;
        }
        // Adds a directory to the list unless it is already there. Whether it exists is checked by
        // the scan, which has to do it anyway.
        private static void AddFontDirectory(Strings dirs, string ndir)
        {
            if (string.IsNullOrEmpty(ndir))
                return;
            if (dirs.IndexOf(ndir) < 0)
                dirs.Add(ndir);
        }

        /// <summary>El de siempre, sin cara: se conserva porque hay llamadas que no la tienen.</summary>
        public override double GetGlyphWidth(PDFFont pdfFont, TTFontData fontData, int glyph, char charC)
            => GetGlyphWidth(pdfFont, fontData, glyph, charC, null);

        /// <summary>Returns the advance width of a specific glyph index scaled to 1000 units per em, mapping newly discovered ligature or contextual glyphs to a Private Use Area character so they are subsetted.</summary>
        /// <param name="pdfFont">The logical font the glyph belongs to.</param>
        /// <param name="fontData">The metric container that caches glyph widths.</param>
        /// <param name="glyph">The glyph index to measure.</param>
        /// <param name="charC">The base character associated with the glyph.</param>
        /// <param name="faceKey">La cara con la que el conformado produjo el glifo (ver
        /// <see cref="TGlyphPos.FaceKey"/>), o null si quien llama no la sabe. Sólo se usa para poder
        /// DECIR quién emparejó mal cuando el índice no es de esta cara.</param>
        /// <returns>The advance width of the glyph.</returns>
        public override double GetGlyphWidth(PDFFont pdfFont, TTFontData fontData, int glyph, char charC, string faceKey)
        {
            double baseWidth = GetCharWidth(pdfFont, fontData, charC);
            if (fontData.glyphsInfo.IndexOfKey(glyph) >= 0)
            {
                return fontData.glyphsInfo[glyph].Width;
            }

            // Also check if the base character's nominal glyph was actually THIS glyph
            if (fontData.CacheWidths.IndexOfKey(charC) >= 0 && fontData.CacheWidths[charC].Glyph == glyph)
            {
                fontData.glyphsInfo.Add(glyph, fontData.CacheWidths[charC]);
                return fontData.CacheWidths[charC].Width;
            }

            // It's a newly discovered OpenType ligature or contextual glyph
            // Map it to a Private Use Area character so PDFCanvas sees it and subsets it
            char puaChar = (char)(0xE000 + fontData.glyphsInfo.Count);
            
            InitLibrary();
            // LA CARA LA MANDA EL GLIFO, NO EL NOMBRE (30-09-2026). Un índice de glifo sólo tiene
            // sentido en la cara que lo produjo. `fontData` se resolvió por NOMBRE de familia, y un
            // nombre no basta para volver al mismo fichero: fontconfig puede contestar la misma
            // familia con otro —lo dice el comentario de `OpenFont`—. Cuando el conformado nos dice
            // con qué cara conformó, se usa ÉSA.
            //
            // Sin esto, un glifo de una fuente pedido a otra daba `FT_Err_Invalid_Argument` y la
            // factura no se imprimía: pasó imprimiendo una de TicketBAI de Gipuzkoa, con el índice
            // 5043 pedido a LiberationSans-Regular, que sólo tiene 2620 glifos.
            //
            // Con `PDFCanvas` pidiendo el contenedor de la cara (ver `DataForFace`) esto ya no
            // debería hacer nada: el emisor llega con las métricas de la cara buena. Se queda porque
            // hay más caminos hasta aquí y porque medir contra la cara equivocada es un fallo
            // silencioso —un ancho malo— cuando no revienta.
            LogFontFt cfont = (LogFontFt)fontData.LogFont;
            if (!string.IsNullOrEmpty(faceKey) && faceKey != ClaveDeCara(cfont))
            {
                // Si no se puede abrir la suya se sigue con la de antes: el guardián de abajo dirá
                // lo que pasa, que es mejor que cambiar un fallo por otro.
                LogFontFt suya = CaraDeLaClave(faceKey);
                if (suya != null) cfont = suya;
            }
            cfont.OpenFont();

            Monitor.Enter(flag);
            double awidth;
            try
            {
                // EL GLIFO TIENE QUE SER DE ESTA CARA (30-09-2026). Si no lo es, FreeType contesta
                // `FT_Err_Invalid_Argument` a secas y esa excepción no lleva a ningún sitio: costó una
                // noche averiguar que era un índice 5043 pedido a LiberationSans-Regular, que sólo
                // tiene 2620 glifos, imprimiendo una factura de TicketBAI de Gipuzkoa. Aquí se dice
                // TODO lo que hace falta para saber quién emparejó mal, a la primera.
                if (glyph < 0 || glyph >= cfont.ftface->num_glyphs.ToInt64())
                    throw new Exception(
                        "El glifo " + glyph.ToString(CultureInfo.InvariantCulture) + " no es de esta cara: «"
                        + cfont.filename + "» (cara " + cfont.iface.ToString(CultureInfo.InvariantCulture)
                        + ", familia «" + cfont.familyname + "») sólo tiene "
                        + cfont.ftface->num_glyphs.ToInt64().ToString(CultureInfo.InvariantCulture) + " glifos. Viene del caracter U+"
                        + ((int)charC).ToString("X4") + ". Cara pedida por el conformado: «"
                        + (faceKey ?? "(ninguna)") + "»; cara de las métricas: «"
                        + (fontData.FaceKey ?? "(ninguna)") + "». "
                        + "Un índice de glifo sólo vale para la cara que lo produjo, y un NOMBRE de "
                        + "familia no basta para volver a ella: ver TGlyphPos.FaceKey.");
                CheckFreeType(FT.FT_Load_Glyph(cfont.ftface, (uint)glyph, FT_LOAD.FT_LOAD_NO_SCALE));
                var aglyph = cfont.ftface->glyph;
                long advanceWidth = aglyph->metrics.horiAdvance.ToInt64();
                awidth = (long)Math.Round((double)advanceWidth * cfont.convfactor * cfont.widthmult);

                GlyphInfo ninfo = new GlyphInfo();
                ninfo.Width = awidth;
                ninfo.Glyph = glyph;

                while (fontData.CacheWidths.IndexOfKey(puaChar) >= 0) puaChar++;

                fontData.CacheWidths.Add(puaChar, ninfo);
                fontData.Widths.Add(puaChar, awidth);
                fontData.Glyphs.Add(puaChar, glyph);
                fontData.glyphsInfo.Add(glyph, ninfo);
            }
            finally
            {
                Monitor.Exit(flag);
            }

            return awidth;
        }

        /// <summary>Lays out text (plain or HTML) into lines, updating <paramref name="Rect"/> with the measured width and height, by delegating to <see cref="TextExtentHtml"/>.</summary>
        /// <param name="Text">The text to lay out.</param>
        /// <param name="Rect">On input the available width; on output the measured bounding rectangle.</param>
        /// <param name="pdfFont">The base font used for layout.</param>
        /// <param name="fontData">The metric container for the base font.</param>
        /// <param name="wordwrap">True to wrap words at the available width.</param>
        /// <param name="singleline">True to lay the text out on a single line.</param>
        /// <param name="FontSize">The font size in points.</param>
        /// <param name="isHtml">True when <paramref name="Text"/> contains HTML markup.</param>
        /// <returns>The laid-out lines with their glyphs and positions.</returns>
        public override List<LineInfo> TextExtent(string Text, ref System.Drawing.Rectangle Rect, PDFFont pdfFont, TTFontData fontData, bool wordwrap, bool singleline, double FontSize, bool isHtml)
        {
            return TextExtent(Text, ref Rect, pdfFont, fontData, wordwrap, singleline, FontSize, isHtml, false);
        }
        /// <inheritdoc/>
        public override List<LineInfo> TextExtent(string Text, ref System.Drawing.Rectangle Rect, PDFFont pdfFont, TTFontData fontData, bool wordwrap, bool singleline, double FontSize, bool isHtml, bool rightToLeft)
        {
            // In Delphi, TextExtent just calls TextExtentHtml: a plain text is laid out as a single
            // HTML segment, so it goes through the exact same HarfBuzz/BiDi pipeline as HTML text.
            return TextExtentHtml(Text, ref Rect, fontData, pdfFont, wordwrap, singleline, FontSize, isHtml, rightToLeft);
        }

        /// <summary>
        /// Whether every visible character of the text is an emoji, the joiners and selectors that
        /// build them included (ZWJ, variation selectors, the keycap mark, regional indicators).
        /// Blocks: Misc Symbols and Dingbats (U+2600-27BF), Misc Symbols and Arrows (U+2B00-2BFF,
        /// ⭐) and the supplementary planes' pictographs (U+1F000-1FAFF).
        /// </summary>
        private static bool EsSoloEmoji(string text)
        {
            bool alguno = false;
            for (int i = 0; i < text.Length; i++)
            {
                int cp = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                if (cp <= ' ' || cp == 0x200D || cp == 0x20E3 || (cp >= 0xFE00 && cp <= 0xFE0F))
                    continue;
                if ((cp >= 0x2600 && cp <= 0x27BF) || (cp >= 0x2B00 && cp <= 0x2BFF) || (cp >= 0x1F000 && cp <= 0x1FAFF))
                {
                    alguno = true;
                    continue;
                }
                return false;
            }
            return alguno;
        }

        /// <summary>
        /// Detect HarfBuzz script tag from the first significant character in the text.
        /// Matches the Delphi logicalRun.ScriptString behavior from ICU.
        /// DIGITS AND PUNCTUATION DO NOT DECIDE THE SCRIPT (12-10-2026, as rpinfoprovft.pas
        /// DetectaScript): a right to left run that began with "{{'0." or "&lt;u&gt;" was shaped as
        /// Latin, the Arabic after it in isolated letters that did not join.
        /// </summary>
        private static string DetectScript(string text)
        {
            foreach (char c in text)
            {
                if (c <= ' ') continue; // skip whitespace/control
                int cp = (int)c;
                // Neutral: ASCII digits and punctuation, and the signs of Latin-1
                if (cp < 0x41 || (cp > 0x5A && cp < 0x61) || (cp > 0x7A && cp < 0xC0)
                    || cp == 0xD7 || cp == 0xF7)
                    continue;
                // Arabic: U+0600..U+06FF, U+0750..U+077F, U+08A0..U+08FF, U+FB50..U+FDFF, U+FE70..U+FEFF
                if ((cp >= 0x0600 && cp <= 0x06FF) || (cp >= 0x0750 && cp <= 0x077F) ||
                    (cp >= 0x08A0 && cp <= 0x08FF) || (cp >= 0xFB50 && cp <= 0xFDFF) ||
                    (cp >= 0xFE70 && cp <= 0xFEFF))
                    return "Arab";
                // Hebrew: U+0590..U+05FF, U+FB1D..U+FB4F
                if ((cp >= 0x0590 && cp <= 0x05FF) || (cp >= 0xFB1D && cp <= 0xFB4F))
                    return "Hebr";
                // Thai: U+0E00..U+0E7F
                if (cp >= 0x0E00 && cp <= 0x0E7F)
                    return "Thai";
                // Devanagari: U+0900..U+097F
                if (cp >= 0x0900 && cp <= 0x097F)
                    return "Deva";
                // CJK ranges
                if ((cp >= 0x4E00 && cp <= 0x9FFF) || (cp >= 0x3400 && cp <= 0x4DBF) ||
                    (cp >= 0x3000 && cp <= 0x303F))
                    return "Hani";
                // Hangul
                if ((cp >= 0xAC00 && cp <= 0xD7AF) || (cp >= 0x1100 && cp <= 0x11FF))
                    return "Hang";
                // Latin/Common: default
                if (cp >= 0x0020 && cp <= 0x024F)
                    return "Latn";
            }
            return "Latn";
        }

        /// <summary>
        /// La fuente de HarfBuzz de una cara, construida la primera vez que da forma y guardada:
        /// construirla analiza las tablas OpenType de la cara (cmap, GSUB, GPOS), y hacerlo para cada
        /// texto que mide un informe era casi todo su tiempo (49 páginas, 7.500 textos cortos: 5 de
        /// 5,4 s). Una por cara usada, como <see cref="FontStreams"/>; sus bytes quedan fijados en
        /// memoria mientras viva el proceso. Se configura dentro del cerrojo y no se vuelve a tocar: dar
        /// forma con ella desde varios hilos a la vez es lo que HarfBuzz permite.
        /// </summary>
        private sealed class FuenteHarfBuzz
        {
            public GCHandle Fijados;
            public HarfBuzzSharp.Blob Blob;
            public HarfBuzzSharp.Face Cara;
            public HarfBuzzSharp.Font Fuente;
        }
        private static readonly Dictionary<string, FuenteHarfBuzz> fuentesHarfBuzz = new Dictionary<string, FuenteHarfBuzz>();

        private static HarfBuzzSharp.Font FuenteHarfBuzzDe(TTFontData adata, LogFontFt cara)
        {
            string clave = ClaveDeCara(cara);
            lock (fuentesHarfBuzz)
            {
                if (fuentesHarfBuzz.TryGetValue(clave, out var guardada))
                    return guardada.Fuente;
                byte[] bytes = adata.FontData.Data;
                var nueva = new FuenteHarfBuzz { Fijados = GCHandle.Alloc(bytes, GCHandleType.Pinned) };
                nueva.Blob = new HarfBuzzSharp.Blob(nueva.Fijados.AddrOfPinnedObject(), bytes.Length, HarfBuzzSharp.MemoryMode.ReadOnly);
                nueva.Cara = new HarfBuzzSharp.Face(nueva.Blob, cara.faceIndex);
                nueva.Fuente = new HarfBuzzSharp.Font(nueva.Cara);
                nueva.Fuente.SetScale((int)adata.UnitsPerEM, (int)adata.UnitsPerEM);
                nueva.Fuente.SetFunctionsOpenType();
                fuentesHarfBuzz[clave] = nueva;
                return nueva.Fuente;
            }
        }

        private TGlyphPos[] CalcGlyphPositions(string text, bool rightToLeft, string script, double FontSize, TTFontData adata, PDFFont pdfFont)
        {
            if (string.IsNullOrEmpty(text)) return new TGlyphPos[0];

            if (adata.FontData == null || adata.FontData.Data == null)
            {
                FillFontData(pdfFont, adata);
            }

            // LA MISMA CARA QUE MIDIO FREETYPE. En un fichero normal es la 0 y da igual; en una
            // coleccion (.ttc) no: FreeType abrio la cara que dijo fontconfig y HarfBuzz tiene que
            // conformar ESA, o los indices de glifo que salgan no seran los que se midieron.
            if (adata.LogFont is LogFontFt lft)
                return DarForma(FuenteHarfBuzzDe(adata, lft), text, rightToLeft, script, FontSize, adata);

            byte[] bytes = adata.FontData.Data;
            fixed (byte* pData = bytes)
            {
                using (var blob = new HarfBuzzSharp.Blob((IntPtr)pData, bytes.Length, HarfBuzzSharp.MemoryMode.ReadOnly))
                using (var hbFace = new HarfBuzzSharp.Face(blob, 0))
                using (var font = new HarfBuzzSharp.Font(hbFace))
                {
                    font.SetScale((int)adata.UnitsPerEM, (int)adata.UnitsPerEM);
                    font.SetFunctionsOpenType();
                    return DarForma(font, text, rightToLeft, script, FontSize, adata);
                }
            }
        }

        private static TGlyphPos[] DarForma(HarfBuzzSharp.Font font, string text, bool rightToLeft, string script, double FontSize, TTFontData adata)
        {
            using (var buffer = new HarfBuzzSharp.Buffer())
            {
                buffer.Direction = rightToLeft ? HarfBuzzSharp.Direction.RightToLeft : HarfBuzzSharp.Direction.LeftToRight;
                if (!string.IsNullOrEmpty(script))
                {
                    buffer.Script = HarfBuzzSharp.Script.Parse(script);
                    if (script == "Arab")
                    {
                        buffer.Language = new HarfBuzzSharp.Language("ar");
                    }
                }
                buffer.AddUtf16(text);
                font.Shape(buffer);

                var glyphInfos = buffer.GlyphInfos;
                var glyphPositions = buffer.GlyphPositions;

                if (script == "Arab")
                {
                    Debug.WriteLine($"[HB] Shaped '{text}' -> " + string.Join(" ", Array.ConvertAll(glyphInfos, gi => gi.Codepoint.ToString())));
                }

                var result = new TGlyphPos[glyphInfos.Length];

                double scaleFactor = FontSize * 20.0 / adata.UnitsPerEM;
                for(int i = 0; i < glyphInfos.Length; i++)
                {
                    result[i] = new TGlyphPos();
                    result[i].GlyphIndex = (ushort)glyphInfos[i].Codepoint;
                    result[i].XAdvance = (int)Math.Round(glyphPositions[i].XAdvance * scaleFactor);
                    result[i].XOffset = (int)Math.Round(glyphPositions[i].XOffset * scaleFactor);
                    result[i].YOffset = (int)Math.Round(glyphPositions[i].YOffset * scaleFactor);
                    result[i].Cluster = (int)glyphInfos[i].Cluster;
                    if (result[i].Cluster < text.Length)
                        result[i].CharCode = text[result[i].Cluster];
                }
                return result;
            }
        }

        private struct BiDiRun
        {
            public int Start;
            public int Length;
            public byte Level;
            public bool IsRightToLeft;
        }

        /// <summary>
        /// Las métricas de cada variante de fuente (familia + estilo) con las que ha medido este
        /// proveedor. Cada llamada a <see cref="TextExtentHtml"/> rellenaba las suyas, y rellenarlas lee
        /// el fichero de la fuente del disco: una lectura de un fichero de 1 MB por cada texto de un
        /// informe. El proveedor vive lo que una impresión, y esto con él.
        /// </summary>
        private readonly Dictionary<string, TTFontData> fontDataCache = new Dictionary<string, TTFontData>();

        /// <summary>Performs BiDi- and script-aware text layout using HarfBuzz shaping and ICU bidirectional analysis, supporting HTML formatting runs, per-segment fonts, word wrapping and font fallback, and updates <paramref name="Rect"/> with the measured extent.</summary>
        /// <param name="Text">The text to lay out, optionally containing HTML markup.</param>
        /// <param name="Rect">On input the available width; on output the measured bounding rectangle.</param>
        /// <param name="adata">The metric container for the base font.</param>
        /// <param name="pdfFont">The base font used for layout.</param>
        /// <param name="wordwrap">True to wrap words at the available width.</param>
        /// <param name="singleline">True to lay the text out on a single line.</param>
        /// <param name="FontSize">The font size in points.</param>
        /// <param name="isHtml">True when <paramref name="Text"/> contains HTML markup.</param>
        /// <param name="rightToLeft">True when the object is right to left: a line with no letter of
        /// its own direction then reads right to left; otherwise left to right.</param>
        /// <returns>The laid-out lines with their visually ordered glyphs and positions.</returns>
        public List<LineInfo> TextExtentHtml(
            string Text,
            ref System.Drawing.Rectangle Rect,
            TTFontData adata,
            PDFFont pdfFont,
            bool wordwrap,
            bool singleline,
            double FontSize,
            bool isHtml = true,
            bool rightToLeft = false)
        {
            var Result = new List<LineInfo>();

            lock (flag)
            {
                SelectFont(pdfFont);
            }
            var originalFont = currentfont;

            // Use adata as default for line spacing, but will be overridden per-segment below
            double linespacingEM = (double)adata.Height / 1000.0;
            int linespacing = (int)Math.Round(linespacingEM * FontSize * 20.0);
            int ascentSpacing = (int)Math.Round(((double)adata.Ascent / 1000.0) * FontSize * 20.0);
            Debug.WriteLine($"[FreeType] Font: {pdfFont.WFontName}, Size: {FontSize}, adata.Height={adata.Height}, -> linespacing={linespacing}, ascentSpacing={ascentSpacing}");
            
            // rectTop tracks the top of the current line (not the baseline)
            // This matches GDI's: lineInfo.TopPos = rectTopTwips + realBaseline
            double rectTop = 0;

            List<Reportman.Drawing.HtmlFormatRun> Segments;
            if (isHtml)
            {
                Segments = HtmlTextParser.Parse(Text, pdfFont.WFontName);
            }
            else
            {
                Segments = new List<Reportman.Drawing.HtmlFormatRun> { new Reportman.Drawing.HtmlFormatRun { Text = Text } };
            }

            string PlainText = "";
            foreach (var seg in Segments)
                PlainText += seg.Text;

            var lineSubTexts = HtmlLayoutUtils.DividesIntoLines(PlainText);
            double maxWidth = 0;
            double lineWidthLimit = Rect.Width; // Twips

            var TempFont = new PDFFont();
            TempFont.Name = pdfFont.Name;
            TempFont.Size = pdfFont.Size;
            TempFont.Color = pdfFont.Color;
            TempFont.WFontName = pdfFont.WFontName;
            TempFont.LFontName = pdfFont.LFontName;

            // Las variantes que usa ESTE texto, en el orden en que aparecen: el alto de línea mira solo
            // éstas, no todas las que ha visto la impresión.
            var fontDataUsadas = new List<KeyValuePair<string, TTFontData>>();

            using (var bidi = BidiFactory.Create())
            {
                foreach (var lineSubText in lineSubTexts)
                {
                    string line = PlainText.Substring(lineSubText.Position, lineSubText.Length);
                    var possibleBreaksCharIdx = HtmlLayoutUtils.FillPossibleLineBreaksString(line);
                    var calculatedLines = new List<LineGlyphs>();

                    // THE PARAGRAPH LEVEL WHEN THE LINE HAS NO LETTER OF ITS OWN DIRECTION. 255 is
                    // UBIDI_DEFAULT_RTL: digits, symbols or emoji alone read right to left, which
                    // is right in an Arabic object ("100 200" as an Arabic reader expects) and wrong
                    // anywhere else: a line of emoji came out backwards. 254, UBIDI_DEFAULT_LTR, is
                    // the Unicode default and what the DirectWrite provider does. A line with a
                    // strong letter decides by itself either way.
                    bidi.SetPara(line, rightToLeft ? (byte)255 : (byte)254);

                    double remaining = lineWidthLimit;
                    int textOffset = lineSubText.Position;
                    var currentChunk = new LineGlyphs(textOffset);

                    // Reconstruct logical runs manually since ICU.net exposes GetVisualRun well but logical runs maps natively 
                    var logicalRuns = new List<BiDiRun>();
                    int startLog = 0;
                    while(startLog < line.Length)
                    {
                        byte lvl = bidi.GetLevelAt(startLog);
                        int rLen = 1;
                        while(startLog + rLen < line.Length && bidi.GetLevelAt(startLog + rLen) == lvl) rLen++;
                        
                        logicalRuns.Add(new BiDiRun { Start = startLog, Length = rLen, Level = lvl, IsRightToLeft = (lvl % 2 == 1) });
                        startLog += rLen;
                    }

                    foreach (var logicalRun in logicalRuns)
                    {
                        int RunAbsStart = lineSubText.Position + logicalRun.Start;
                        int RunLen = logicalRun.Length;
                        int SegStartAbs = 0;

                        foreach (var Seg in Segments)
                        {
                            int SegLen = Seg.Text.Length;
                            int SegEndAbs = SegStartAbs + SegLen;
                            int IntStart = Math.Max(RunAbsStart, SegStartAbs);
                            int IntEnd = Math.Min(RunAbsStart + RunLen, SegEndAbs);

                            if (IntStart < IntEnd)
                            {
                                TempFont.Bold = pdfFont.Bold || Seg.Bold;
                                TempFont.Italic = pdfFont.Italic || Seg.Italic;
                                TempFont.WFontName = !string.IsNullOrEmpty(Seg.FontFamily) ? Seg.FontFamily : pdfFont.WFontName;
                                // The family of an HTML segment goes into BOTH names, as the Delphi
                                // engine does (rpinfoprovft.pas:561-570). On Unix the font is looked
                                // up by LFontName, so leaving it with the outer name measured the
                                // paragraph font and drew the segment one.
                                TempFont.LFontName = !string.IsNullOrEmpty(Seg.FontFamily) ? Seg.FontFamily : pdfFont.LFontName;
                                double activeSize = Seg.HasFontSize ? Seg.FontSize : FontSize;

                                TempFont.Style = 0;
                                if (TempFont.Bold) TempFont.Style |= 1;
                                if (TempFont.Italic) TempFont.Style |= 2;

                                string tempKey = TempFont.GetFontFamilyKey() + TempFont.Style.ToString();
                                TTFontData tempAdata;
                                lock (fontDataCache)
                                {
                                    if (!fontDataCache.TryGetValue(tempKey, out tempAdata))
                                    {
                                        tempAdata = new TTFontData();
                                        FillFontData(TempFont, tempAdata);
                                        fontDataCache[tempKey] = tempAdata;
                                    }
                                }
                                if (!fontDataUsadas.Exists(u => u.Key == tempKey))
                                    fontDataUsadas.Add(new KeyValuePair<string, TTFontData>(tempKey, tempAdata));

                                LogFontFt fuenteDelTramo;
                                lock (flag)
                                {
                                    SelectFont(TempFont);
                                    fuenteDelTramo = currentfont;
                                }

                                bool rToL = logicalRun.IsRightToLeft;
                                string ChunkText = PlainText.Substring(IntStart, IntEnd - IntStart);
                                string scriptStr = DetectScript(ChunkText);
                                
                                var positions = CalcGlyphPositions(ChunkText, rToL, scriptStr, activeSize, tempAdata, TempFont);
                                
                                // Font fallback: if any glyph has GlyphIndex=0, the current font
                                // doesn't support these characters. Try re-selecting with content.
                                // This matches the old Delphi TextExtent fallback logic.
                                bool hasMissingGlyphs = false;
                                for (int k = 0; k < positions.Length; k++)
                                {
                                    if (positions[k].GlyphIndex == 0) { hasMissingGlyphs = true; break; }
                                }
                                // Con qué NOMBRE se etiquetan estas posiciones. Normalmente el de
                                // la fuente pedida; si hay que buscar reserva, el de la que se
                                // encuentre — que es lo que hace que el escritor de PDF cambie de
                                // recurso al llegar a ellas.
                                string familiaDeLasPosiciones = TempFont.WFontName;

                                if (hasMissingGlyphs)
                                {
                                    // LA RESERVA POR CONTENIDO, con el viaje de vuelta comprobado.
                                    //
                                    // Se le manda el TEXTO a fontconfig -o, donde no lo hay, se
                                    // barre la lista enumerada-: eso es lo que hace que conteste con
                                    // una fuente que sí lleva el script. Pero el escritor de PDF no
                                    // recibe ficheros, recibe NOMBRES: elige el recurso con
                                    // `g.FontFamily` (PDFCanvas, WriteGlyphs) y vuelve a pedir esa
                                    // familia. Así que antes de fiarse se COMPRUEBA que pedir ese
                                    // nombre cae en el mismo fichero. Si no cae, no se usa la
                                    // reserva: se dibuja como antes -con sus huecos- en vez de
                                    // escribir los glifos de una fuente bajo el recurso de otra, que
                                    // es basura silenciosa y peor que un hueco.
                                    //
                                    // The style is part of the name: the font that has the letters can be
                                    // another face of its family (Arial has Arabic, Arial Italic does not),
                                    // and asked for with the style of the text it was never found and the
                                    // text was left blank.
                                    Func<string, Tuple<PDFFont, TTFontData, string>> reservaPara = texto =>
                                    {
                                        var fallbackFont = new PDFFont();
                                        fallbackFont.Name = pdfFont.Name;
                                        fallbackFont.Size = (short)Math.Round(activeSize);
                                        fallbackFont.Color = pdfFont.Color;
                                        fallbackFont.Bold = TempFont.Bold;
                                        fallbackFont.Italic = TempFont.Italic;
                                        // `Style` NO se heredaba, y el camino de fontconfig lee los
                                        // FLAGS: sin esto la reserva de un texto en negrita se pedía
                                        // redonda.
                                        fallbackFont.Style = TempFont.Style;
                                        fallbackFont.WFontName = TempFont.WFontName;
                                        fallbackFont.LFontName = TempFont.LFontName;
                                        // UN TRAMO DE SOLO EMOJI SE PIDE A LA FAMILIA «emoji». Pedido con
                                        // la familia del texto (Arial, Cantarell), fontconfig elige entre
                                        // las que lo cubren por la lista genérica sans-serif, que empieza
                                        // por DejaVu Sans: tiene unos pocos emoji de dibujo propio, así
                                        // que una misma línea mezclaba su 😀 con el 📦 de Noto Emoji. La
                                        // familia genérica «emoji» es la que usan los navegadores para
                                        // esto, y fontconfig la resuelve a la fuente de emoji que haya.
                                        if (FontConfig.Available && EsSoloEmoji(texto))
                                            fallbackFont.LFontName = "emoji";

                                        LogFontFt encontrada = null;
                                        lock (flag)
                                        {
                                            SelectFont(fallbackFont, texto, false);
                                            encontrada = currentfont;
                                        }
                                        if (encontrada == null || string.IsNullOrEmpty(encontrada.familyname))
                                            return null;
                                        // Si la reserva es el MISMO fichero que ya se tenía, no hay
                                        // reserva ninguna: los glifos van a seguir faltando igual, y
                                        // renombrarla mete en el PDF un segundo recurso con la misma
                                        // fuente dentro. Pasa cuando en la máquina no hay ninguna que
                                        // lleve ese script.
                                        if (fuenteDelTramo != null
                                            && encontrada.filename == fuenteDelTramo.filename
                                            && encontrada.faceIndex == fuenteDelTramo.faceIndex)
                                            return null;
                                        var porNombre = new PDFFont();
                                        porNombre.Name = fallbackFont.Name;
                                        porNombre.Size = fallbackFont.Size;
                                        porNombre.Color = fallbackFont.Color;
                                        porNombre.WFontName = encontrada.familyname;
                                        porNombre.LFontName = encontrada.familyname;

                                        bool vuelve = false;
                                        foreach (int estilo in TGlyphPos.FaceStyles[fallbackFont.Style & 3])
                                        {
                                            porNombre.Bold = (estilo & 1) > 0;
                                            porNombre.Italic = (estilo & 2) > 0;
                                            porNombre.Style = (fallbackFont.Style & ~3) | estilo;
                                            LogFontFt deVuelta = null;
                                            lock (flag)
                                            {
                                                SelectFont(porNombre);
                                                deVuelta = currentfont;
                                            }
                                            vuelve = deVuelta != null && deVuelta.filename == encontrada.filename
                                                && deVuelta.faceIndex == encontrada.faceIndex;
                                            if (vuelve)
                                                break;
                                        }
                                        if (!vuelve)
                                            return null;
                                        // La misma caché que las variantes del texto (fontDataCache), con
                                        // la misma clave: rellenar las métricas de la reserva lee su
                                        // fichero entero del disco (de 16 a 20 MB una CJK), y se hacía en
                                        // cada medida de cada texto con emoji o con un script que su
                                        // fuente no lleva. Ya se ha comprobado arriba que pedir esa
                                        // familia por su nombre cae en esta misma cara.
                                        string reservaKey = porNombre.GetFontFamilyKey() + porNombre.Style.ToString();
                                        TTFontData fallbackData;
                                        lock (fontDataCache)
                                        {
                                            if (!fontDataCache.TryGetValue(reservaKey, out fallbackData))
                                            {
                                                fallbackData = new TTFontData();
                                                FillFontData(porNombre, fallbackData);
                                                fontDataCache[reservaKey] = fallbackData;
                                            }
                                        }
                                        return Tuple.Create(porNombre, fallbackData, encontrada.familyname);
                                    };

                                    // POR TRAMOS, no por trozo entero: la reserva entra donde faltan
                                    // los glifos y el texto vuelve a la fuente pedida en cuanto
                                    // vuelve a haberlos.
                                    var acumuladas = new List<TGlyphPos>();
                                    foreach (var tramo in TroceaPorCobertura(ChunkText, fuenteDelTramo, rToL))
                                    {
                                        if (tramo.Longitud <= 0)
                                            continue;
                                        string textoTramo = ChunkText.Substring(tramo.Inicio, tramo.Longitud);
                                        var reserva = tramo.NecesitaReserva ? reservaPara(textoTramo) : null;
                                        TGlyphPos[] pos;
                                        string familia;
                                        if (reserva != null)
                                        {
                                            pos = CalcGlyphPositions(textoTramo, rToL, DetectScript(textoTramo),
                                                activeSize, reserva.Item2, reserva.Item1);
                                            familia = reserva.Item3;
                                        }
                                        else
                                        {
                                            // Sin reserva que valga se dibuja con la pedida, con sus
                                            // huecos, que es lo que pasaba antes de todo esto.
                                            pos = CalcGlyphPositions(textoTramo, rToL, DetectScript(textoTramo),
                                                activeSize, tempAdata, TempFont);
                                            familia = TempFont.WFontName;
                                        }
                                        for (int k = 0; k < pos.Length; k++)
                                        {
                                            pos[k].Cluster += tramo.Inicio;
                                            pos[k].FontFamily = familia;
                                            // Y LA CARA, que es lo que de verdad la identifica: el nombre
                                            // puede no volver al mismo fichero (ver TGlyphPos.FaceKey).
                                            pos[k].FaceKey = reserva != null ? reserva.Item2.FaceKey : tempAdata.FaceKey;
                                            if (reserva != null && ((reserva.Item1.Style ^ TempFont.Style) & 3) != 0)
                                            {
                                                pos[k].FaceStyle = reserva.Item1.Style & 3;
                                                pos[k].HasFaceStyle = true;
                                            }
                                        }
                                        acumuladas.AddRange(pos);
                                    }
                                    if (acumuladas.Count > 0)
                                        positions = acumuladas.ToArray();
                                }

                                double runWidth = 0;
                                for (int k = 0; k < positions.Length; k++)
                                {
                                    runWidth += positions[k].XAdvance;
                                    positions[k].LineCluster = positions[k].Cluster + (IntStart - lineSubText.Position);
                                    positions[k].Bold = TempFont.Bold;
                                    positions[k].Italic = TempFont.Italic;
                                    positions[k].Underline = Seg.Underline;
                                    positions[k].StrikeOut = Seg.StrikeOut;
                                    // Cuando se ha troceado, cada posición ya trae la familia con la
                                    // que se dibujó su tramo, y esa manda.
                                    if (string.IsNullOrEmpty(positions[k].FontFamily))
                                        positions[k].FontFamily = familiaDeLasPosiciones;
                                    if (string.IsNullOrEmpty(positions[k].FaceKey))
                                        positions[k].FaceKey = tempAdata.FaceKey;
                                    positions[k].FontSize = (float)activeSize;
                                    positions[k].HasFontSize = Seg.HasFontSize;
                                    positions[k].Color = Seg.Color;
                                    positions[k].HasColor = Seg.HasColor;
                                    positions[k].BackColor = Seg.BackColor;
                                    positions[k].HasBackColor = Seg.HasBackColor;
                                }

                                if (runWidth <= remaining || !wordwrap)
                                {
                                    foreach (var g in positions)
                                        currentChunk.AddGlyph(g, logicalRun.Start);
                                    remaining -= runWidth;
                                }
                                else
                                {
                                    bool lineHasContent = currentChunk.Glyphs.Count > 0;
                                    var chunksList = rToL ? HtmlLayoutUtils.BreakChunksRTL(new List<TGlyphPos>(positions), ref remaining, lineWidthLimit, possibleBreaksCharIdx, line, lineHasContent)
                                                          : HtmlLayoutUtils.BreakChunksLTR(new List<TGlyphPos>(positions), ref remaining, lineWidthLimit, possibleBreaksCharIdx, line, lineHasContent);

                                    for (int j = 0; j < chunksList.Count; j++)
                                    {
                                        var chunk = chunksList[j];
                                        if (j == 0)
                                        {
                                            foreach (var g in chunk) currentChunk.AddGlyph(g, logicalRun.Start);
                                            calculatedLines.Add(currentChunk);
                                            currentChunk = new LineGlyphs(textOffset);
                                            remaining = lineWidthLimit;
                                        }
                                        else if (j == chunksList.Count - 1)
                                        {
                                            remaining = lineWidthLimit;
                                            foreach (var g in chunk)
                                            {
                                                currentChunk.AddGlyph(g, logicalRun.Start);
                                                remaining -= g.XAdvance;
                                            }
                                        }
                                        else
                                        {
                                            foreach (var g in chunk) currentChunk.AddGlyph(g, logicalRun.Start);
                                            remaining = lineWidthLimit;
                                            calculatedLines.Add(currentChunk);
                                            currentChunk = new LineGlyphs(textOffset);
                                        }
                                    }
                                }
                            }
                            SegStartAbs = SegEndAbs;
                        }
                    }
                    // AN EMPTY PARAGRAPH IS A LINE TOO: "a<br><br>b" leaves a blank line between them, as
                    // DirectWrite does with the same plain text (FontInfoGDI). Without it the empty line had
                    // no LineInfo and no height, and the paragraphs of an HTML text printed one against the other.
                    if (currentChunk.Glyphs.Count > 0 || calculatedLines.Count == 0) calculatedLines.Add(currentChunk);

                    for (int lineIdx = 0; lineIdx < calculatedLines.Count; lineIdx++)
                    {
                        var calculatedLine = calculatedLines[lineIdx];
                        int minCluster = calculatedLine.MinClusterText;
                        int maxCluster = calculatedLine.MaxClusterText;
                        var visualGlyphs = new List<TGlyphPos>();
                        
                        int vCount = bidi.CountRuns();
                        for (int i=0; i < vCount; i++)
                        {
                            bool vRtL = bidi.GetVisualRun(i, out int vStart, out int vLength);
                            
                            var runGlyphs = new List<TGlyphPos>();
                            if (vRtL)
                            {
                                // RTL visual runs: iterate clusters in descending order.
                                // HarfBuzz outputs RTL glyphs in visual L-to-R order with
                                // decreasing cluster values. ClusterMap maps cluster→glyph-index,
                                // so ascending iteration reverses the visual order. Descending
                                // iteration preserves HarfBuzz's correct visual order.
                                for (int k = vStart + vLength - 1; k >= vStart; k--)
                                {
                                    if (calculatedLine.ClusterMap.TryGetValue(k, out var lst))
                                    {
                                        foreach (var idx in lst) runGlyphs.Add(calculatedLine.Glyphs[idx]);
                                    }
                                }
                            }
                            else
                            {
                                for (int k = vStart; k < vStart + vLength; k++)
                                {
                                    if (calculatedLine.ClusterMap.TryGetValue(k, out var lst))
                                    {
                                        foreach (var idx in lst) runGlyphs.Add(calculatedLine.Glyphs[idx]);
                                    }
                                }
                            }
                            
                            visualGlyphs.AddRange(runGlyphs);
                        }
                        
                        // --- Trim whitespace at word-wrap boundaries (matching DirectWrite/GDI AdjustLineSpaces) ---
                        // Direction-aware: for RTL, "trailing" whitespace is at the visual LEFT (beginning of list)
                        bool isParaRTL = (bidi.GetParaLevel() % 2) == 1;
                        
                        if (!isParaRTL)
                        {
                            // LTR: remove trailing whitespace from END of list (visual right)
                            while (visualGlyphs.Count > 0)
                            {
                                char ch = visualGlyphs[visualGlyphs.Count - 1].CharCode;
                                if (ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r')
                                    visualGlyphs.RemoveAt(visualGlyphs.Count - 1);
                                else
                                    break;
                            }
                            // Remove leading whitespace from continuation lines
                            if (lineIdx > 0)
                            {
                                while (visualGlyphs.Count > 0)
                                {
                                    char ch = visualGlyphs[0].CharCode;
                                    if (ch == ' ' || ch == '\t')
                                        visualGlyphs.RemoveAt(0);
                                    else
                                        break;
                                }
                            }
                        }
                        else
                        {
                            // RTL: remove trailing whitespace from BEGINNING of list (visual left)
                            while (visualGlyphs.Count > 0)
                            {
                                char ch = visualGlyphs[0].CharCode;
                                if (ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r')
                                    visualGlyphs.RemoveAt(0);
                                else
                                    break;
                            }
                            // Remove leading whitespace from continuation lines (visual right for RTL)
                            if (lineIdx > 0)
                            {
                                while (visualGlyphs.Count > 0)
                                {
                                    char ch = visualGlyphs[visualGlyphs.Count - 1].CharCode;
                                    if (ch == ' ' || ch == '\t')
                                        visualGlyphs.RemoveAt(visualGlyphs.Count - 1);
                                    else
                                        break;
                                }
                            }
                        }

                        var lineInfo = new LineInfo();
                        lineInfo.Glyphs = visualGlyphs;
                        // Recompute min/max cluster after trimming
                        if (visualGlyphs.Count > 0)
                        {
                            minCluster = int.MaxValue;
                            maxCluster = int.MinValue;
                            foreach (var g in visualGlyphs)
                            {
                                if (g.LineCluster < minCluster) minCluster = g.LineCluster;
                                if (g.LineCluster > maxCluster) maxCluster = g.LineCluster;
                            }
                        }
                        // THE TEXT OF THE LINE AND ITS CLUSTERS (12-10-2026, as rpinfoprovgdi.pas). The
                        // clusters are positions in the paragraph (`line`), and the line was cut from
                        // the whole text with them: from the second paragraph on, its text (the
                        // /ActualText, and the text the PDF writer gives each glyph) came from another
                        // place. Position is now in the whole text, the text reaches the end of the
                        // last cluster (a lam-alef ligature is two characters) and the clusters of the
                        // glyphs are positions in the text of the line, as the PDF writer reads them.
                        if (visualGlyphs.Count > 0)
                        {
                            int finLinea = maxCluster + 1;
                            int siguiente = line.Length;
                            if (lineIdx + 1 < calculatedLines.Count && calculatedLines[lineIdx + 1].Glyphs.Count > 0)
                                siguiente = Math.Min(siguiente, calculatedLines[lineIdx + 1].MinClusterText);
                            while (finLinea < siguiente && !char.IsWhiteSpace(line[finLinea]))
                                finLinea++;
                            finLinea = Math.Min(finLinea, line.Length);
                            lineInfo.Position = lineSubText.Position + minCluster;
                            lineInfo.Size = Math.Max(0, finLinea - minCluster);
                            lineInfo.Text = line.Substring(minCluster, lineInfo.Size);
                            for (int k = 0; k < visualGlyphs.Count; k++)
                            {
                                TGlyphPos g = visualGlyphs[k];
                                g.LineCluster -= minCluster;
                                visualGlyphs[k] = g;
                            }
                        }
                        else
                        {
                            lineInfo.Position = lineSubText.Position;
                            lineInfo.Size = 0;
                            lineInfo.Text = string.Empty;
                        }
                        
                        double lw = 0;
                        double maxLineFontSize = FontSize;
                        foreach (var g in lineInfo.Glyphs) 
                        {
                            lw += g.XAdvance;
                            if (g.HasFontSize && g.FontSize > maxLineFontSize)
                                maxLineFontSize = g.FontSize;
                        }
                        lineInfo.Width = (int)Math.Round(lw);
                        
                        // Compute per-line baseline (max ascent in twips) and line height
                        // matching DirectWrite's GetLineMetrics().Baseline and .Height
                        int maxAscentEM = adata.Ascent;  // default to original font
                        int maxHeightEM = adata.Height;   // default to original font
                        double maxAscentTwips = (double)adata.Ascent / 1000.0 * FontSize * 20.0;
                        double maxLineHeight = (double)adata.Height / 1000.0 * FontSize * 20.0;
                        // Baseline = Ascent + Leading (lineGap added above the baseline, matching DirectWrite)
                        double maxBaselineTwips = (double)(adata.Ascent + Math.Max(0, adata.Leading)) / 1000.0 * FontSize * 20.0;
                        
                        foreach (var g in lineInfo.Glyphs)
                        {
                            double gFontSize = g.HasFontSize ? g.FontSize : FontSize;
                            string gFontFamily = g.FontFamily ?? pdfFont.WFontName;
                            
                            // Find the font data for this glyph
                            TTFontData gFontData = null;
                            foreach (var kvp in fontDataUsadas)
                            {
                                if (kvp.Key.ToUpper().Contains(gFontFamily.ToUpper()))
                                {
                                    gFontData = kvp.Value;
                                    break;
                                }
                            }
                            
                            if (gFontData != null)
                            {
                                double gAscentTwips = (double)gFontData.Ascent / 1000.0 * gFontSize * 20.0;
                                double gHeightTwips = (double)gFontData.Height / 1000.0 * gFontSize * 20.0;
                                // Baseline includes Leading (lineGap) to match DirectWrite
                                double gBaselineTwips = (double)(gFontData.Ascent + Math.Max(0, gFontData.Leading)) / 1000.0 * gFontSize * 20.0;
                                if (gBaselineTwips > maxBaselineTwips)
                                    maxBaselineTwips = gBaselineTwips;
                                if (gHeightTwips > maxLineHeight)
                                    maxLineHeight = gHeightTwips;
                            }
                            else
                            {
                                // Fallback: use default font data scaled by glyph font size
                                double gAscentTwips = (double)adata.Ascent / 1000.0 * gFontSize * 20.0;
                                double gHeightTwips = (double)adata.Height / 1000.0 * gFontSize * 20.0;
                                double gBaselineTwips = (double)(adata.Ascent + Math.Max(0, adata.Leading)) / 1000.0 * gFontSize * 20.0;
                                if (gBaselineTwips > maxBaselineTwips)
                                    maxBaselineTwips = gBaselineTwips;
                                if (gHeightTwips > maxLineHeight)
                                    maxLineHeight = gHeightTwips;
                            }
                        }

                        int currentLineSpacing = (int)Math.Round(maxLineHeight);
                        int lineBaseline = (int)Math.Round(maxBaselineTwips);

                        // TopPos = rectTop + baseline (matches GDI's pattern)
                        lineInfo.TopPos = (int)Math.Round(rectTop) + lineBaseline;
                        lineInfo.Height = currentLineSpacing;
                        lineInfo.LineHeight = currentLineSpacing;
                        lineInfo.LastLine = false;
                        
                        Result.Add(lineInfo);
                        if (lw > maxWidth) maxWidth = lw;
                        rectTop += currentLineSpacing;
                    }
                }
            }
            if (Result.Count > 0) 
            {
                var l = Result[Result.Count - 1];
                l.LastLine = true;
                Result[Result.Count - 1] = l;
            }
            HtmlLayoutUtils.AlignLines(Result, Segments);
            
            Rect.Width = (int)Math.Round(maxWidth);
            Rect.Height = (int)Math.Round(rectTop);
            
            currentfont = originalFont;
            return Result;
        }
    }
}
