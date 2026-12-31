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
using System.IO;
using System.Text;
using System.Globalization;
using Reportman.Drawing;
using System.Threading;
using System.Diagnostics;




#if REPMAN_ZLIB
#endif
using System.Collections.Generic;

namespace Reportman.Reporting
{
    /// <summary>
    /// Class used to read report template from a file (or stream) saved in xml format
    /// </summary>
    public class ReportReader
    {
        BaseReport areport;
        string astring;
        int position;
        string propname, proptype, propsize, prophundredths;
        string propvalue;
        string compclass;
        NumberFormatInfo numberformat;
        const int C_MAXDATAWIDTH = 40;
        /// <summary>
        /// Create the report reader instance, you must supply the report where the
        /// template will be loaded
        /// </summary>
        /// <param name="rp"></param>
        public ReportReader(BaseReport rp)
        {
            areport = rp;
            numberformat = new NumberFormatInfo();
            numberformat.NumberDecimalSeparator = ".";
            numberformat.NumberGroupSeparator = "";
        }
        private void ReadBuf(Stream astream, ref byte[] buf, int count)
        {
            if (astream.Read(buf, 0, count) < count)
                throw new UnNamedException("Error reading from stream in Report Reader");
        }
        private void InvalidFormatException()
        {
            throw new UnNamedException("Invalid format");
        }
        /// <summary>
        /// The next ':' of a SQL that begins a parameter, looking from <paramref name="index"/> (a position out of
        /// any literal), or -1. As the Delphi drivers read a SQL, a ':' is text inside a literal ('12:30'), a quoted
        /// name or a comment; and it is no parameter in a cast (::) or without a name after it.
        /// </summary>
        private static int NextSqlParameter(string sql, int index)
        {
            while (index < sql.Length)
            {
                char c = sql[index];
                if (c == '\'' || c == '"' || c == '`')
                {
                    // A doubled quote closes and opens again; one that is never closed is read as any other character
                    int close = sql.IndexOf(c, index + 1);
                    if (close >= 0)
                        index = close;
                }
                else if (c == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
                {
                    index = sql.IndexOf('\n', index);
                    if (index < 0)
                        return -1;
                }
                else if (c == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
                {
                    index = sql.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (index < 0)
                        return -1;
                    index++;
                }
                else if (c == ':' && index + 1 < sql.Length)
                {
                    char next = sql[index + 1];
                    if (next == ':')
                        index++;
                    else if (StringUtil.IsAlpha(next) && " ).(;=".IndexOf(next) < 0)
                        return index;
                }
                index++;
            }
            return -1;
        }
        /// <summary>
        /// Converts not dot net report to a dot net report
        /// </summary>
        /// <param name="rp"></param>
        /// <param name="driver"></param>
        /// <param name="provider_factory"></param>
        public static void ConvertToDotNet(Report rp, DriverType driver, string provider_factory)
        {
            foreach (DataInfo dinfo in rp.DataInfo)
            {
                // The conversion writes the same query in the .Net form: the setter of SQL would clear
                // its explanation
                string explanation = dinfo.SQLExplanation;
                string explanationError = dinfo.SQLExplanationError;
                DatabaseInfo baseinfo = rp.DatabaseInfo[dinfo.DatabaseAlias];
                if (baseinfo != null)
                {
                    if (baseinfo.Driver == DriverType.BDE)
                    {
                        if (dinfo.BDEType == DatasetType.Table)
                        {
                            dinfo.SQL = "SELECT * FROM " + dinfo.BDETable;

                            string sqlwhere = "";
                            if (dinfo.DataSource.Length > 0)
                            {
                                Strings masterfields = Strings.FromSemiColon(dinfo.BDEMasterFields.ToUpper());
                                Strings indexfieldnames = Strings.FromSemiColon(dinfo.BDEIndexFields.ToUpper());
                                int i = 0;
                                foreach (string nombre in masterfields)
                                {
                                    if (sqlwhere.Length == 0)
                                        sqlwhere = " WHERE ";
                                    else
                                        sqlwhere = sqlwhere + " AND ";
                                    sqlwhere = sqlwhere + indexfieldnames[i] + "=@" + nombre;
                                    // Add param, 
                                    i++;
                                    // Obtain parameter name
                                    string aparam = nombre;
                                    int index2 = rp.Params.IndexOf(aparam);
                                    // The param must exist
                                    Param nparam;
                                    if (index2 < 0)
                                    {
                                        nparam = new Param();
                                        nparam.Report = rp;
                                        nparam.Value = "";
                                        nparam.Alias = aparam;
                                        rp.Params.Add(nparam);
                                    }
                                    else
                                        nparam = rp.Params[index2];
                                    // The param must be assigned to dataset
                                    index2 = nparam.Datasets.IndexOf(dinfo.Alias);
                                    if (index2 < 0)
                                        nparam.Datasets.Add(dinfo.Alias);
                                }
                            }
                            dinfo.SQL = dinfo.SQL + sqlwhere;

                            if (dinfo.BDEIndexFields.Length > 0)
                            {
                                Strings sortlist = Strings.FromSemiColon(dinfo.BDEIndexFields);
                                if (sortlist.Count > 0)
                                {
                                    string orderby = " ORDER BY " + sortlist[0];
                                    for (int i = 1; i < sortlist.Count; i++)
                                        orderby = orderby + "," + sortlist[i];
                                    dinfo.SQL = dinfo.SQL + orderby;
                                }
                            }
                        }

                    }
                }
                // The search texts of the substitution parameters of the dataset (":ORDEM"): the engine
                // replaces them in the SQL before it runs (as Delphi, ignoring the case), they are not
                // SQL parameters
                System.Collections.Generic.HashSet<string> substitutions = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Param sparam in rp.Params)
                {
                    if (((sparam.ParamType == ParamType.Subst) || (sparam.ParamType == ParamType.SubstExpre) ||
                        (sparam.ParamType == ParamType.SubsExpreList) || (sparam.ParamType == ParamType.Multiple)) &&
                        (sparam.Datasets.IndexOf(dinfo.Alias) >= 0) && (sparam.Search.Length > 0))
                        substitutions.Add(sparam.Search);
                }
                string sql = dinfo.SQL;
                int index = NextSqlParameter(sql, 0);
                while (index >= 0)
                {
                    // Obtain parameter name
                    StringBuilder paramname = new StringBuilder();
                    int index2 = index + 1;
                    while (index2 < sql.Length)
                    {
                        char caracter = sql[index2];
                        if (!(StringUtil.IsAlpha(caracter) && caracter != ' ' && caracter != ')'
                              && caracter != '.' && caracter != '(' && caracter != ':' && caracter != ';' && caracter != '='))
                            break;
                        paramname.Append(caracter);
                        index2++;
                    }
                    string aparam = paramname.ToString().ToUpper();
                    if (substitutions.Contains(":" + aparam))
                    {
                        index = NextSqlParameter(sql, index + 1 + aparam.Length);
                        continue;
                    }
                    index2 = rp.Params.IndexOf(aparam);
                    // The param must exist
                    Param nparam;
                    if (index2 < 0)
                    {
                        nparam = new Param();
                        nparam.Report = rp;
                        nparam.Value = "";
                        nparam.Alias = aparam;
                        rp.Params.Add(nparam);
                    }
                    else
                        nparam = rp.Params[index2];
                    // The param must be assigned to dataset
                    index2 = nparam.Datasets.IndexOf(dinfo.Alias);
                    if (index2 < 0)
                        nparam.Datasets.Add(dinfo.Alias);
                    // Replace ':' with '@'
                    sql = sql.Substring(0, index) + '@' + aparam + sql.Substring(index + 1 + aparam.Length, sql.Length - index - 1 - aparam.Length);
                    index = NextSqlParameter(sql, index + 1 + aparam.Length);
                }
                dinfo.SQL = sql;
                dinfo.SQLExplanation = explanation;
                dinfo.SQLExplanationError = explanationError;
            }
            foreach (DatabaseInfo dbinfo in rp.DatabaseInfo)
            {
                if (dbinfo.Driver != DriverType.Mybase && dbinfo.Driver != DriverType.HttpAgent)
                {
                    if (dbinfo.Driver == DriverType.IBX)
                        if (provider_factory.Length == 0)
                            provider_factory = DatabaseInfo.FIREBIRD_PROVIDER2;
                    dbinfo.Driver = driver;
                    dbinfo.ProviderFactory = provider_factory;
                }
            }
            // All expression components, search for display format

            foreach (ReportItem nitem in rp.Components)
            {
                if (nitem is ExpressionItem)
                {
                    ExpressionItem eitem = (ExpressionItem)nitem;
                    string dformat = eitem.DisplayFormat;
                    if (dformat.Length > 0)
                    {
                        dformat = dformat.Replace("mmmm", "MMMM");
                        dformat = dformat.Replace("mmm", "MMM");
                        dformat = dformat.Replace("/mm", "/MM");
                        dformat = dformat.Replace(":nn", ":mm");
                        dformat = dformat.Replace("hh:", "HH:");
                        dformat = dformat.Replace("0,.00", ",0.00");
                        eitem.DisplayFormat = dformat;
                    }
                }
            }
        }
        /// <summary>
        /// Load a report template from a stream with xml report template format
        /// </summary>
        /// <param name="astream"></param>
        public void LoadFromStream(Stream astream)
        {
            MemoryStream memstream = StreamUtil.StreamToMemoryStream(astream);
            memstream.Seek(0, System.IO.SeekOrigin.Begin);
            ReadXML(memstream);

            // Check if the database is no dot net and if 
        }

        /// <summary>
        /// Load a report template from a stream with xml report template format
        /// </summary>
        /// <param name="astream"></param>
        /// <param name="bufsize"></param>
        public void LoadFromStream(Stream astream, int bufsize)
        {
            MemoryStream memstream = StreamUtil.StreamToMemoryStream(astream,
                bufsize);
            memstream.Seek(0, System.IO.SeekOrigin.Begin);
            ReadXML(memstream);
        }
        /// <summary>
        /// Load a report template from a file with xml report template format
        /// </summary>
        /// <param name="afilename"></param>
        public void LoadFromFile(string afilename)
        {
            FileStream stream = new FileStream(afilename, System.IO.FileMode.Open,
                System.IO.FileAccess.Read);
            try
            {
                LoadFromStream(stream);
            }
            finally
            {
                stream.Close();
            }
        }
        /// <summary>
        /// Parses a string containing XML-formatted section and component definitions and
        /// returns the resulting list of <see cref="PrintPosItem"/> components.
        /// </summary>
        /// <param name="contents">The XML string to parse.</param>
        /// <returns>A list of <see cref="PrintPosItem"/> instances reconstructed from the XML.</returns>
        public List<PrintPosItem> ReadFromString(string contents)
        {
            List<PrintPosItem> nresult = new List<PrintPosItem>();
            astring = contents;
            position = 0;
            FindNextName();
            while (propname != "/SECTION")
            {
                // Read Section props
                if (propname == "COMPONENT")
                {
                    FindNextName();
                    if (propname != "NAME")
                        InvalidFormatException();
                    string compname = GetAsString();
                    FindNextName();
                    FindNextName();
                    if (propname != "CLASSNAME")
                        InvalidFormatException();
                    compclass = GetAsString();
                    PrintPosItem comp = CreateComponent();
                    comp.Name = compname;
                    nresult.Add(comp);
                    FindNextName();
                    while (propname != "/COMPONENT")
                    {
                        // Read component props
                        ReadCompProp(comp);
                        FindNextName();
                    }
                }
                else
                  if (propname == "SECTION")
                {
                    FindNextName();
                }
                else
                    if (propname == "/COMPONENT")
                {
                    FindNextName();
                }
                else
                {
                    throw new Exception("Invalid XML name " + propname);
                }
            }
            return nresult;
        }

        private void ReadXML(MemoryStream astream)
        {
            MemoryStream memstream = new MemoryStream();

            byte[] buf = new byte[astream.Length];
            int asize = (int)astream.Length;
            ReadBuf(astream, ref buf, asize);
            memstream.Write(buf, 0, buf.Length);
            memstream.Seek(0, System.IO.SeekOrigin.Begin);
            if (asize == 0)
                throw new UnNamedException("Zero Length stream");
            if (buf[0] == 'x')
            {
#if REPMAN_ZLIB
                byte[] bufuncomp = new byte[100000];
                ICSharpCode.SharpZipLib.Zip.Compression.Inflater inf = new ICSharpCode.SharpZipLib.Zip.Compression.Inflater();
                ICSharpCode.SharpZipLib.Zip.Compression.Streams.InflaterInputStream zstream = new ICSharpCode.SharpZipLib.Zip.Compression.Streams.InflaterInputStream(memstream, inf);
                MemoryStream mems = new MemoryStream();
                int readed = zstream.Read(bufuncomp, 0, 100000);
                while (readed > 0)
                {
                    mems.Write(bufuncomp, 0, readed);
                    readed = zstream.Read(bufuncomp, 0, 100000);
                }
                mems.Seek(0, System.IO.SeekOrigin.Begin);
                asize = (int)mems.Length;
                buf = new byte[asize];
                ReadBuf(mems, ref buf, asize);
#else
				throw new UnNamedException("REPMAN_ZLIB not defined. ZLib compression not supported");
#endif
            }
            char[] achar = new char[asize];
            for (int i = 0; i < asize; i++)
                achar[i] = (char)buf[i];
            astring = new string(achar, 0, asize - 1);

            IntReadFromString();
        }
        // The hundredths of a point of a font size, an attribute of its FONTSIZE: the older engines ignore it
        // and read the whole points, while an element of its own is an error for them
        internal const string HundredthsAttribute = "hundredths=\"";
        private short GetHundredths()
        {
            int value;
            return int.TryParse(prophundredths, NumberStyles.None, CultureInfo.InvariantCulture, out value) ? FontSizes.Hundredths(value) : (short)0;
        }
        private void FindNextName()
        {
            int abegin, aend;
            int typepos;
            int endpos;
            string props;

            propname = "";
            proptype = "";
            propsize = "";
            prophundredths = "";
            abegin = 0;
            aend = 0;
            while (position < astring.Length)
            {
                if (astring[position] == '<')
                {
                    if (abegin > 0)
                        InvalidFormatException();
                    abegin = position + 1;
                }
                else
                    if (astring[position] == '>')
                {
                    if (abegin == 0)
                        InvalidFormatException();
                    aend = position;
                    position++;
                    break;
                }
                position++;
            }
            if (aend == 0)
                InvalidFormatException();
            propname = astring.Substring(abegin, aend - abegin).Trim();
            typepos = propname.IndexOf(" ");
            props = "";
            if (typepos >= 0)
            {
                props = propname.Substring(typepos + 1, propname.Length - (typepos + 1));
                propname = propname.Substring(0, typepos);
            }
            typepos = props.IndexOf("size");
            if (typepos >= 0)
            {
                propsize = props.Substring(typepos + 6, props.Length - (typepos + 6));
                endpos = propsize.IndexOf("\"");
                if (endpos <= 0)
                    InvalidFormatException();
                propsize = propsize.Substring(0, endpos);
                props = props.Substring(endpos + 1, props.Length - (endpos + 1)).Trim();
            }
            typepos = props.IndexOf("type");
            if (typepos >= 0)
            {
                proptype = props.Substring(typepos + 6, props.Length - (typepos + 6));
                endpos = proptype.IndexOf("\"");
                if (endpos <= 0)
                    InvalidFormatException();
                proptype = proptype.Substring(0, endpos);
            }
            typepos = props.IndexOf(HundredthsAttribute, StringComparison.Ordinal);
            if (typepos >= 0)
            {
                prophundredths = props.Substring(typepos + HundredthsAttribute.Length);
                endpos = prophundredths.IndexOf('"');
                if (endpos < 0)
                    InvalidFormatException();
                prophundredths = prophundredths.Substring(0, endpos);
            }
            propvalue = "";
            StringBuilder avalue = new StringBuilder("");
            while (position < astring.Length)
            {
                if (astring[position] == '<')
                    break;
                else
                {
                    avalue.Append(astring[position]);
                    position++;
                }
            }
            propvalue = avalue.ToString();
            if (propname.Length == 0)
                InvalidFormatException();
        }
        private void FillStringsNoTrim(Strings list)
        {
            string avalue = GetAsString();
            if (avalue.Length == 0)
                return;
            int index = avalue.IndexOf((char)10);
            while (index >= 0)
            {
                AddLineNoTrim(list, avalue.Substring(0, index));
                avalue = avalue.Substring(index + 1, avalue.Length - (index + 1));
                index = avalue.IndexOf((char)10);
            }
            // The last language also when it is empty: a text that ends with the separator has an
            // empty last language (the writer joins the languages, it does not end them)
            AddLineNoTrim(list, avalue);
        }
        private static void AddLineNoTrim(Strings list, string line)
        {
            // The separator of the languages in WIDETEXT is CR LF: the CR is not part of the text.
            // Older versions split by LF only and kept one more CR at the end of each language on
            // every save; they are removed here (it repairs those reports). A language made only of
            // CRs is an empty language of those reports: it is kept, so the next ones do not move.
            list.Add(line.TrimEnd((char)13));
        }
        private void FillStrings(Strings list)
        {
            string avalue = GetAsString();
            int index = avalue.IndexOf((char)10);
            while (index >= 0)
            {
                list.Add(avalue.Substring(0, index).Trim());
                avalue = avalue.Substring(index + 1, avalue.Length - (index + 1)).Trim();
                index = avalue.IndexOf((char)10);
            }
            avalue = avalue.Trim();
            if (avalue.Length > 0)
                list.Add(avalue);
        }
        /// <summary>Windows-1252 from 128 to 159 (from 160 to 255 it is Latin-1)</summary>
        private static readonly char[] Cp1252High = {
            '€', '\u0081', '‚', 'ƒ', '„', '…', '†', '‡',
            'ˆ', '‰', 'Š', '‹', 'Œ', '\u008D', 'Ž', '\u008F',
            '\u0090', '‘', '’', '“', '”', '•', '–', '—',
            '˜', '™', 'š', '›', 'œ', '\u009D', 'ž', 'Ÿ' };
        private string GetAsString()
        {
            StringBuilder aresult = new StringBuilder(propvalue.Length);
            bool wide = false;
            int i = 0;
            while (i < propvalue.Length)
            {
                if ((StringUtil.IsAlpha(propvalue[i])) || (propvalue[i] == '#'))
                {
                    if (propvalue[i] == '#')
                    {
                        int anumber = 0;
                        i++;
                        while (i < propvalue.Length)
                        {
                            if (propvalue[i] == '#')
                            {
                                i++;
                                break;
                            }

                            anumber = (anumber * 10) + (propvalue[i] - '0');
                            i++;
                        }
                        aresult.Append((char)anumber);
                        if (anumber > 255)
                            wide = true;
                    }
                    else
                    {
                        aresult.Append(propvalue[i]);
                        i++;
                    }
                }
                else
                    i++;
            }
            // Delphi writes a String property as the bytes of its ANSI code page (Windows-1252 in the
            // West: the euro is 128, the quotes 145 to 148), this engine as UTF-16 code units: a String
            // without codes above 255 has its 128 to 159 read as Windows-1252 (as UTF-16 they are C1
            // control characters, not text). Delphi writes as WideString what its code page can not hold.
            if (!wide && proptype == "String")
            {
                for (int j = 0; j < aresult.Length; j++)
                {
                    char c = aresult[j];
                    if (c >= '\u0080' && c <= '\u009F')
                        aresult[j] = Cp1252High[c - 0x80];
                }
            }
            return aresult.ToString();
        }
        private int GetAsInteger()
        {
            return (System.Convert.ToInt32(propvalue));
        }
        private DateTime GetAsDateTime()
        {
            DateTime adate = DateUtil.DelphiDateToDateTime(GetAsDouble());
            return adate;
        }
        private double GetAsDouble()
        {
            return (System.Convert.ToDouble(propvalue, numberformat));
        }
        private bool GetAsBool()
        {
            return (propvalue == "True");
        }
        private UndoCue ReadUndoCue()
        {
            UndoCue cue = null;
            using (var memstream = new System.IO.MemoryStream())
            {
                BinToStream(memstream);
                byte[] bytes = memstream.ToArray();
                string jsonString = UTF8Encoding.UTF8.GetString(bytes);
                cue = Newtonsoft.Json.JsonConvert.DeserializeObject<UndoCue>(jsonString);
            }
            return cue;
        }
        private void IntReadFromString()
        {
            ResetReportState();
            position = astring.IndexOf("<REPORT");
            if (position < 0)
                throw new UnNamedException("Report must begin with <REPORT" + (char)10 + astring);
            FindNextName();
            FindNextName();
            while (propname.Length > 0)
            {
                if (propname == "/REPORT")
                    break;
                if (propname == "DATABASEINFO")
                {
                    FindNextName();
                    if (propname != "ALIAS")
                        InvalidFormatException();
                    DatabaseInfo dbitem = new DatabaseInfo();
                    dbitem.Report = areport;
                    dbitem.Alias = GetAsString();
                    areport.DatabaseInfo.Add(dbitem);
                    FindNextName();
                    while (propname != "/DATABASEINFO")
                    {
                        ReadPropDBInfo(dbitem);
                        FindNextName();
                    }
                }
                else
                    if (propname == "DATAINFO")
                {
                    FindNextName();
                    if (propname != "ALIAS")
                        InvalidFormatException();
                    DataInfo ditem = new DataInfo();
                    ditem.Report = areport;
                    ditem.Alias = GetAsString();
                    areport.DataInfo.Add(ditem);
                    FindNextName();
                    while (propname != "/DATAINFO")
                    {
                        ReadPropDataInfo(ditem);
                        FindNextName();
                    }
                }
                else
                        if (propname == "PARAMETER")
                {
                    FindNextName();
                    if (propname != "NAME")
                        InvalidFormatException();
                    Param aparam = new Param();
                    aparam.Report = areport;
                    aparam.Alias = GetAsString();
                    //                            aparam.Name = GetAsString();
                    areport.Params.Add(aparam);
                    FindNextName();
                    while (propname != "/PARAMETER")
                    {
                        ReadPropParam(aparam);
                        FindNextName();
                    }
                }
                else
                    if (propname == "EMBEDDEDFILE")
                {
                    var efile = new EmbeddedFile();
                    FindNextName();
                    while (propname != "/EMBEDDEDFILE")
                    {
                        if (propname == "FILENAME")
                            efile.FileName = GetAsString();
                        else
                            if (propname == "MIMETYPE")
                            efile.MimeType = GetAsString();
                        else
                            if (propname == "DESCRIPTION")
                            efile.Description = GetAsString();
                        else
                            if (propname == "CREATIONDATE")
                            efile.CreationDate = GetAsString();
                        else
                            if (propname == "MODIFICATIONDATE")
                            efile.ModificationDate = GetAsString();
                        else
                            if (propname == "RELATIONSHIP")
                            efile.AFRelationShip = (PDFAFRelationShip)GetAsInteger();
                        else
                            if (propname == "STREAM")
                        {
                            var memstream = new System.IO.MemoryStream();
                            BinToStream(memstream);
                            memstream.Seek(0, SeekOrigin.Begin);
                            efile.Stream = memstream;
                        }
                        else
                            throw new NamedException("Embededed file wrong property:" + propname, "Embedded file");
                        string oldprop = propname;
                        FindNextName();
                        if (propname != ("/" + oldprop))
                        {
                            throw new NamedException("Embededed file property not closed:" + propname, "Embedded file");
                        }
                        FindNextName();
                    }
                    if (propname != "/EMBEDDEDFILE")
                        throw new NamedException("Embededed file not closed:" + propname, "Embedded file");
                    // Without STREAM (other writers, a hand edit) the file is empty: the writer and
                    // the PDF driver read its stream
                    if (efile.Stream == null)
                        efile.Stream = new MemoryStream();
                    areport.EmbeddedFiles.Add(efile);
                }
                else
                if (propname == "SUBREPORT")
                {
                    FindNextName();
                    if (propname != "NAME")
                        InvalidFormatException();
                    SubReport subrep = new SubReport();
                    subrep.Report = areport;
                    subrep.Name = GetAsString();
                    areport.SubReports.Add(subrep);
                    FindNextName();
                    while (propname != "/SUBREPORT")
                    {
                        // Read subreport props
                        if (propname == "SECTION")
                        {
                            FindNextName();
                            if (propname != "NAME")
                                InvalidFormatException();
                            Section sec = new Section();
                            sec.Report = areport;
                            subrep.Sections.Add(sec);
                            sec.Name = GetAsString();
                            FindNextName();
                            while (propname != "/SECTION")
                            {
                                // Read Section props
                                if (propname == "COMPONENT")
                                {
                                    FindNextName();
                                    if (propname != "NAME")
                                        InvalidFormatException();
                                    string compname = GetAsString();
                                    FindNextName();
                                    FindNextName();
                                    if (propname != "CLASSNAME")
                                        InvalidFormatException();
                                    compclass = GetAsString();
                                    PrintPosItem comp = CreateComponent();
                                    comp.Name = compname;

                                    sec.Components.Add(comp);
                                    comp.Section = sec;
                                    FindNextName();
                                    while (propname != "/COMPONENT")
                                    {
                                        // Read component props
                                        ReadCompProp(comp);
                                        FindNextName();
                                    }
                                }
                                else
                                    ReadPropSection(sec);
                                FindNextName();
                            }
                        }
                        else
                            ReadPropSubReport(subrep);
                        FindNextName();
                    }
                }
                else
                    ReadPropReport();
                FindNextName();
            }
            // Reload links
            for (int i = 0; i < areport.SubReports.Count; i++)
            {
                SubReport subrep = areport.SubReports[i];
                if (subrep.ParentSub.Length > 0)
                {
                    subrep.ParentSubReport = (SubReport)areport.Components[subrep.ParentSub];
                    if (subrep.ParentSubReport == null)
                        throw new NamedException("ParentSubReport not found:" + subrep.ParentSub, subrep.ParentSub);
                }
                if (subrep.ParentSec.Length > 0)
                {
                    subrep.ParentSection = (Section)areport.Components[subrep.ParentSec];
                    if (subrep.ParentSection == null)
                        throw new NamedException("ParentSection not found:" + subrep.ParentSec, subrep.ParentSec);
                }
            }
            // The sections after every PARENTSUBREPORT: the section of a child sets its parent, also
            // when the child comes later (reports saved before this version name the child itself)
            for (int i = 0; i < areport.SubReports.Count; i++)
            {
                SubReport subrep = areport.SubReports[i];
                for (int j = 0; j < subrep.Sections.Count; j++)
                {
                    Section sec = subrep.Sections[j];
                    if (sec.ChildSubReportName.Length > 0)
                    {
                        sec.ChildSubReport = (SubReport)areport.Components[sec.ChildSubReportName];
                        if (sec.ChildSubReport == null)
                            throw new NamedException("ChildSubReport not found:" + sec.ChildSubReportName, sec.ChildSubReportName);
                        if (sec.ChildSubReport.ParentSection != sec)
                        {
                            sec.ChildSubReport.ParentSection = sec;
                        }
                        // The subreport of the section (it was the child itself, so PARENTSUBREPORT
                        // was saved with the child's own name)
                        if (sec.ChildSubReport.ParentSubReport != subrep)
                        {
                            sec.ChildSubReport.ParentSubReport = subrep;
                        }
                    }
					if (sec.SubReportName.Length > 0)
					{
						sec.SubReportName = subrep.Name;
						sec.SubReport = subrep;
						/*
						sec.SubReport = (SubReport)areport.Components[sec.SubReportName];
						if (sec.SubReport == null)
							throw new NamedException("SubReport not found:" + sec.SubReportName, sec.SubReportName);*/
					}
				}
			}
			// Ensure all components have names (needed for undo/redo, older versions didn't require names for DataInfo, etc.)
			areport.EnsureComponentNames();
		}

        private void ResetReportState()
        {
            areport.UndoCue = null;
            areport.ConvertedFromDelphi = false;
            if (areport.Evaluator != null)
                areport.Evaluator.DelphiMasks = false;
            areport.DatabaseInfo.Clear();
            areport.DataInfo.Clear();
            areport.Params.Clear();
            areport.SubReports.Clear();
            areport.EmbeddedFiles.Clear();
            areport.Components = new ReportItems();
        }
		private void ReadPropReport()
        {
            switch (propname)
            {
                case "WFONTNAME":
                    areport.WFontName = GetAsString();
                    break;
                case "BINCUE":
                    areport.UndoCue = ReadUndoCue();
                    break;
                case "LFONTNAME":
                    areport.LFontName = GetAsString();
                    break;
                case "GRIDVISIBLE":
                    areport.GridVisible = GetAsBool();
                    break;
                case "GRIDLINES":
                    areport.GridLines = GetAsBool();
                    break;
                case "GRIDENABLED":
                    areport.GridEnabled = GetAsBool();
                    break;
                case "GRIDCOLOR":
                    areport.GridColor = GetAsInteger();
                    break;
                case "GRIDWIDTH":
                    areport.GridWidth = GetAsInteger();
                    break;
                case "GRIDHEIGHT":
                    areport.GridHeight = GetAsInteger();
                    break;
                case "PAGEORIENTATION":
                    areport.PageOrientation = (OrientationType)GetAsInteger();
                    break;
                case "PAGESIZE":
                    areport.PageSize = (PageSizeType)GetAsInteger();
                    break;
                case "PAGESIZEQT":
                    areport.PageSizeIndex = GetAsInteger();
                    break;
                case "PAGEHEIGHT":
                    areport.PageHeight = GetAsInteger();
                    break;
                case "PAGEWIDTH":
                    areport.PageWidth = GetAsInteger();
                    break;
                case "CUSTOMPAGEHEIGHT":
                    areport.CustomPageHeight = GetAsInteger();
                    break;
                case "CUSTOMPAGEWIDTH":
                    areport.CustomPageWidth = GetAsInteger();
                    break;
                case "PAGEBACKCOLOR":
                    areport.PageBackColor = GetAsInteger();
                    break;
                case "PREVIEWSTYLE":
                    areport.AutoScale = (AutoScaleType)GetAsInteger();
                    break;
                case "PREVIEWMARGINS":
                    areport.PreviewMargins = GetAsBool();
                    break;
                case "PREVIEWWINDOW":
                    areport.PreviewWindow = (PreviewWindowStyleType)GetAsInteger();
                    break;
                case "LEFTMARGIN":
                    areport.LeftMargin = GetAsInteger();
                    break;
                case "TOPMARGIN":
                    areport.TopMargin = GetAsInteger();
                    break;
                case "RIGHTMARGIN":
                    areport.RightMargin = GetAsInteger();
                    break;
                case "BOTTOMMARGIN":
                    areport.BottomMargin = GetAsInteger();
                    break;
                case "PRINTERSELECT":
                    areport.PrinterSelect = (PrinterSelectType)GetAsInteger();
                    break;
                case "LANGUAGE":
                    areport.Language = GetAsInteger();
                    break;
                case "COPIES":
                    areport.Copies = GetAsInteger();
                    break;
                case "COLLATECOPIES":
                    areport.CollateCopies = GetAsBool();
                    break;
                case "TWOPASS":
                    areport.TwoPass = GetAsBool();
                    break;
                case "PRINTERFONTS":
                    areport.PrinterFonts = (PrinterFontsType)GetAsInteger();
                    break;
                case "PRINTONLYIFDATAAVAILABLE":
                    areport.PrintOnlyIfDataAvailable = GetAsBool();
                    break;
                case "STREAMFORMAT":
                    areport.StreamFormat = (StreamFormatType)GetAsInteger();
                    break;
                case "REPORTACTIONDRAWERBEFORE":
                    areport.ActionBefore = GetAsBool();
                    break;
                case "REPORTACTIONDRAWERAFTER":
                    areport.ActionAfter = GetAsBool();
                    break;
                case "PREVIEWABOUT":
                    areport.PreviewAbout = GetAsBool();
                    break;
                case "TYPE1FONT":
                    areport.Type1Font = (PDFFontType)GetAsInteger();
                    break;
                case "FONTSIZE":
                    areport.FontSize = (short)GetAsInteger();
                    areport.FontSizeHundredths = GetHundredths();
                    break;
                case "FONTROTATION":
                    areport.FontRotation = (short)GetAsInteger();
                    break;
                case "FONTSTYLE":
                    areport.FontStyle = GetAsInteger();
                    break;
                case "FONTCOLOR":
                    areport.FontColor = GetAsInteger();
                    break;
                case "BACKCOLOR":
                    areport.BackColor = GetAsInteger();
                    break;
                case "TRANSPARENT":
                    areport.Transparent = GetAsBool();
                    break;
                case "CUTTEXT":
                    areport.CutText = GetAsBool();
                    break;
                case "ALIGNMENT":
                    TextAlignType newalign = TextAlignType.Left;
                    int aalign = GetAsInteger();
                    if ((aalign & MetaFile.AlignmentFlags_AlignRight) > 0)
                        newalign = TextAlignType.Right;
                    else
                        if ((aalign & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                        newalign = TextAlignType.Center;
                    else
                            if ((aalign & MetaFile.AlignmentFlags_AlignHJustify) > 0)
                        newalign = TextAlignType.Justify;
                    areport.Alignment = newalign;
                    break;
                case "VALIGNMENT":
                    TextAlignVerticalType vnewalign = TextAlignVerticalType.Top;
                    int valign = GetAsInteger();
                    if ((valign & MetaFile.AlignmentFlags_AlignBottom) > 0)
                        vnewalign = TextAlignVerticalType.Bottom;
                    else
                        if ((valign & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                        vnewalign = TextAlignVerticalType.Center;
                    areport.VAlignment = vnewalign;
                    break;
                case "WORDWRAP":
                    areport.WordWrap = GetAsBool();
                    break;
                case "SINGLELINE":
                    areport.SingleLine = GetAsBool();
                    break;
                case "BIDIMODES":
                    break;
                case "MULTIPAGE":
                    areport.MultiPage = GetAsBool();
                    break;
                case "PRINTSTEP":
                    areport.PrintStep = (PrintStepType)GetAsInteger();
                    break;
                case "PAPERSOURCE":
                    areport.PaperSource = GetAsInteger();
                    break;
                case "DUPLEX":
                    areport.Duplex = GetAsInteger();
                    break;
                case "FORCEPAPERNAME":
                    areport.ForcePaperName = GetAsString();
                    break;
                case "LINESPERINCH":
                    areport.LinesPerInch = (short)GetAsInteger();
                    break;
                case "PDFCONFORMANCE":
                    areport.PDFConformance = (PDFConformanceType)GetAsInteger();
                    break;
                case "PDFCOMPRESSED":
                    areport.PDFCompressed = GetAsBool();
                    break;
                case "DOCAUTHOR":
                    areport.DocAuthor = GetAsString();
                    break;
                case "DOCCREATOR":
                    areport.DocCreator = GetAsString();
                    break;
                case "DOCPRODUCER":
                    areport.DocProducer = GetAsString();
                    break;
                case "DOCSUBJECT":
                    areport.DocSubject = GetAsString();
                    break;
                case "DOCTITLE":
                    areport.DocTitle = GetAsString();
                    break;
                case "DOCCREATIONDATE":
                    areport.DocCreationDate = GetAsString();
                    break;
                case "DOCMODIFICATIONDATE":
                    areport.DocModificationDate = GetAsString();
                    break;
                case "DOCKEYWORDS":
                    areport.DocKeywords = GetAsString();
                    break;
                case "DOCXMPCONTENT":
                    areport.DocXMPContent = GetAsString();
                    break;
                default:
                    if (propname[0] != '/')
                        throw new NamedException("Property not supported in Report: " + propname, propname);
                    break;
            }
        }
        private void ReadPropSubReport(SubReport subrep)
        {
            switch (propname)
            {
                case "ALIAS":
                    subrep.Alias = GetAsString();
                    break;
                case "PARENTSUBREPORT":
                    subrep.ParentSub = GetAsString().ToUpper();
                    break;
                case "PARENTSECTION":
                    subrep.ParentSec = GetAsString().ToUpper();
                    break;
                case "PRINTONLYIFDATAAVAILABLE":
                    subrep.PrintOnlyIfDataAvailable = GetAsBool();
                    break;
                case "REOPENONPRINT":
                    subrep.ReOpenOnPrint = GetAsBool();
                    break;
                case "NAME":
                    subrep.Name = GetAsString();
                    break;
                default:
                    if (propname[0] != '/')
                        throw new NamedException("Property not supported in SubReport: " + propname, propname);
                    break;
            }
        }
        private PrintPosItem CreateComponent()
        {
            PrintPosItem aresult;
            switch (propvalue)
            {
                case "TRPEXPRESSION":
                    aresult = new ExpressionItem();
                    break;
                case "TRPLABEL":
                    aresult = new LabelItem();
                    break;
                case "TRPCHART":
                    aresult = new ChartItem();
                    break;
                case "TRPSHAPE":
                    aresult = new ShapeItem();
                    break;
                case "TRPIMAGE":
                    aresult = new ImageItem();
                    break;
                case "TRPBARCODE":
                    aresult = new BarcodeItem();
                    break;
                default:
                    throw new NamedException("Class not supported:" + propvalue, propvalue);
            }
            aresult.Report = areport;
            return (aresult);
        }
        private void BinToStream(Stream astream)
        {
            int alen = System.Convert.ToInt32(propsize);
            if (alen == 0)
                return;
            string bin2 = propvalue;
            byte[] abufdest = new byte[alen];
            int readed;
            readed = StringUtil.HexToBytes(bin2, abufdest);
            if (readed != alen)
                throw new UnNamedException("Expected: " + propsize + " Found: " + readed.ToString());
            astream.Write(abufdest, 0, readed);
            astream.Seek(0, System.IO.SeekOrigin.Begin);
        }
        private void ReadPropSection(Section sec)
        {
            try
            {
                switch (propname)
                {
                    case "CHANGEEXPRESSION":
                        sec.ChangeExpression = GetAsString();
                        break;
                    case "BEGINPAGEEXPRESSION":
                        sec.BeginPageExpression = GetAsString();
                        break;
                    case "BEGINPAGE":
                        sec.BeginPage = GetAsBool();
                        break;
                    case "SKIPEXPREV":
                        sec.SkipExpreV = GetAsString();
                        break;
                    case "SKIPEXPREH":
                        sec.SkipExpreH = GetAsString();
                        break;
                    case "SKIPTOPAGEEXPRE":
                        sec.SkipToPageExpre = GetAsString();
                        break;
                    case "BACKEXPRESSION":
                        sec.BackExpression = GetAsString();
                        break;
                    case "PRINTCONDITION":
                        sec.PrintCondition = GetAsString();
                        break;
                    case "DOAFTERPRINT":
                        sec.DoAfterPrint = GetAsString();
                        break;
                    case "DOBEFOREPRINT":
                        sec.DoBeforePrint = GetAsString();
                        break;
                    case "WIDTH":
                        sec.Width = GetAsInteger();
                        break;
                    case "HEIGHT":
                        sec.Height = GetAsInteger();
                        break;
                    case "SUBREPORT":
                        sec.SubReportName = GetAsString().ToUpper();
                        break;
                    case "GROUPNAME":
                        sec.GroupName = GetAsString();
                        break;
                    case "CHANGEBOOL":
                        sec.ChangeBool = GetAsBool();
                        break;
                    case "PAGEREPEAT":
                        sec.PageRepeat = GetAsBool();
                        break;
                    case "FORCEPRINT":
                        sec.ForcePrint = GetAsBool();
                        break;
                    case "SKIPPAGE":
                        sec.SkipPage = GetAsBool();
                        break;
                    case "ALIGNBOTTOM":
                        sec.AlignBottom = GetAsBool();
                        break;
                    case "SYNCWIDTH":
                        sec.SyncWidth = GetAsBool();
                        break;
                    case "SECTIONTYPE":
                        sec.SectionType = (SectionType)GetAsInteger();
                        break;
                    case "AUTOEXPAND":
                        sec.AutoExpand = GetAsBool();
                        break;
                    case "AUTOCONTRACT":
                        sec.AutoContract = GetAsBool();
                        break;
                    case "HORZDESP":
                        sec.HorzDesp = GetAsBool();
                        break;
                    case "VERTDESP":
                        sec.VertDesp = GetAsBool();
                        break;
                    case "EXTERNALFILENAME":
                        sec.ExternalFilename = GetAsString();
                        break;
                    case "EXTERNALCONNECTION":
                        sec.ExternalConnection = GetAsString();
                        break;
                    case "EXTERNALTABLE":
                        sec.ExternalTable = GetAsString();
                        break;
                    case "EXTERNALFIELD":
                        sec.ExternalField = GetAsString();
                        break;
                    case "EXTERNALSEARCHFIELD":
                        sec.ExternalSearchField = GetAsString();
                        break;
                    case "EXTERNALSEARCHVALUE":
                        sec.ExternalSearchValue = GetAsString();
                        break;
                    case "STREAMFORMAT":
                        sec.StreamFormat = (StreamFormatType)GetAsInteger();
                        break;
                    case "CHILDSUBREPORT":
                        sec.ChildSubReportName = GetAsString().ToUpper();
                        break;
                    case "SKIPRELATIVEH":
                        sec.SkipRelativeH = GetAsBool();
                        break;
                    case "SKIPRELATIVEV":
                        sec.SkipRelativeV = GetAsBool();
                        break;
                    case "SKIPTYPE":
                        sec.SkipType = (SkipType)GetAsInteger();
                        break;
                    case "ININUMPAGE":
                        sec.IniNumPage = GetAsBool();
                        break;
                    case "GLOBAL":
                        sec.Global = GetAsBool();
                        break;
                    case "BACKSTYLE":
                        sec.BackStyle = (BackStyleType)GetAsInteger();
                        break;
                    case "DPIRES":
                        sec.dpires = GetAsInteger();
                        break;
                    case "DRAWSTYLE":
                        sec.DrawStyle = (ImageDrawStyleType)GetAsInteger();
                        break;
                    case "CACHEDIMAGE":
                        if (propvalue != "False")
                            sec.SharedImage = (SharedImageType)GetAsInteger();
                        break;
                    case "STREAM":
                        BinToStream(sec.Stream);
                        break;
                    case "NAME":
                        sec.Name = GetAsString();
                        break;
                    default:
                        if (propname[0] != '/')
                            throw new NamedException("Property not suported in Section:" + propname, propname);
                        break;
                }
            }
            catch (Exception)
            {

            }
        }
        private void ReadPropDBInfo(DatabaseInfo dbitem)
        {
            switch (propname)
            {
                case "CONFIGFILE":
                    dbitem.ConfigFile = GetAsString();
                    break;
                case "LOADPARAMS":
                    dbitem.LoadParams = GetAsBool();
                    break;
                case "LOADDRIVERPARAMS":
                    //					dbitem.LoadDriverParams = GetAsBool();
                    break;
                case "LOGINPROMPT":
                    //					dbitem.LoginPrompt = GetAsBool();
                    break;
                case "PROVIDERFACTORY":
                    dbitem.ProviderFactory = GetAsString();
                    break;
                case "DRIVER":
                    dbitem.Driver = (DriverType)GetAsInteger();
                    break;
                case "DOTNETDRIVER":
                    dbitem.DotNetDriver = (DotNetDriverType)GetAsInteger();
                    break;
                case "REPORTTABLE":
                    dbitem.ReportTable = GetAsString();
                    break;
                case "REPORTSEARCHFIELD":
                    dbitem.ReportSearchField = GetAsString();
                    break;
                case "REPORTFIELD":
                    dbitem.ReportField = GetAsString();
                    break;
                case "REPORTGROUPSTABLE":
                    dbitem.ReportGroupsTable = GetAsString();
                    break;
                case "ADOCONNECTIONSTRING":
                    dbitem.ConnectionString = GetAsString();
                    break;
                case "NAME":
                    dbitem.Name = GetAsString();
                    break;
                default:
                    if (propname[0] != '/')
                        throw new NamedException("Property not suported in Databaseinfo:" + propname, propname);
                    break;
            }
        }
        private void ReadPropDataInfo(DataInfo ditem)
        {
            switch (propname)
            {
                case "DATABASEALIAS":
                    ditem.DatabaseAlias = GetAsString();
                    break;
                case "NAME":
                    ditem.Name = GetAsString();
                    break;
                case "SQL":
                    ditem.SQL = GetAsString();
                    break;
                case "DATASOURCE":
                    ditem.DataSource = GetAsString();
                    break;
                case "SQLEXPLANATION":
                    ditem.SQLExplanation = GetAsString();
                    break;
                case "SQLEXPLANATIONERROR":
                    ditem.SQLExplanationError = GetAsString();
                    break;
                case "HUBSCHEMAID":
                    ditem.HubSchemaId = GetAsInteger();
                    break;
                case "SCHEMANAME":
                    ditem.SchemaName = GetAsString();
                    break;
                case "MYBASEFILENAME":
                    ditem.MyBaseFilename = GetAsString();
                    break;
                case "MYBASEFIELDS":
                    ditem.MyBaseFields = GetAsString();
                    break;
                case "MYBASEINDEXFIELDS":
                    ditem.MyBaseIndexFields = GetAsString();
                    break;
                case "MYBASEMASTERFIELDS":
                    ditem.MyBaseMasterFields = GetAsString();
                    break;
                case "BDEINDEXFIELDS":
                    ditem.BDEIndexFields = GetAsString();
                    break;
                case "BDEINDEXNAME":
                    ditem.BDEIndexName = GetAsString();
                    break;
                case "BDETABLE":
                    ditem.BDETable = GetAsString();
                    break;
                case "BDETYPE":
                    ditem.BDEType = (DatasetType)GetAsInteger();
                    break;
                case "BDEFILTER":
                    ditem.BDEFilter = GetAsString();
                    break;
                case "BDEMASTERFIELDS":
                    ditem.BDEMasterFields = GetAsString();
                    break;
                case "BDEFIRSTRANGE":
                    ditem.BDEFirstRange = GetAsString();
                    break;
                case "BDELASTRANGE":
                    ditem.BDELastRange = GetAsString();
                    break;
                case "DATAUNIONS":
                    FillStrings(ditem.DataUnions);
                    break;
                case "GROUPUNION":
                    ditem.GroupUnion = GetAsBool();
                    break;
                case "PARALLELUNION":
                    ditem.ParallelUnion = GetAsBool();
                    break;
                case "OPENONSTART":
                    ditem.OpenOnStart = GetAsBool();
                    break;
                default:
                    if (propname[0] != '/')
                        throw new NamedException("Property not suported in Datainfo:" + propname, propname);
                    break;
            }
        }
        private void ReadPropParam(Param aparam)
        {
            switch (propname)
            {
                case "DESCRIPTION":
                    aparam.Descriptions = GetAsString();
                    break;
                case "HINT":
                    aparam.Hints = GetAsString();
                    break;
                case "ERRORMESSAGE":
                    aparam.ErrorMessages = GetAsString();
                    break;
                case "VALIDATION":
                    aparam.Validation = GetAsString();
                    break;
                case "SEARCH":
                    aparam.Search = GetAsString();
                    break;
                case "VISIBLE":
                    aparam.Visible = GetAsBool();
                    break;
                case "ISREADONLY":
                    aparam.IsReadOnly = GetAsBool();
                    break;
                case "NEVERVISIBLE":
                    aparam.NeverVisible = GetAsBool();
                    break;
                case "ALLOWNULLS":
                    aparam.AllowNulls = GetAsBool();
                    break;
                case "PARAMTYPE":
                    aparam.ParamType = (ParamType)GetAsInteger();
                    break;
                case "DATASETS":
                    FillStrings(aparam.Datasets);
                    break;
                case "ITEMS":
                    FillStrings(aparam.Items);
                    break;
                case "VALUES":
                    FillStrings(aparam.Values);
                    break;
                case "SELECTED":
                    FillStrings(aparam.Selected);
                    break;
                case "LOOKUPDATASET":
                    aparam.LookupDataset = GetAsString();
                    break;
                case "SEARCHPARAM":
                    aparam.SearchParam = GetAsString();
                    break;
                case "SEARCHDATASET":
                    aparam.SearchDataset = GetAsString();
                    break;
                case "VALUE":
                    ReadParamValue(aparam);
                    break;
                case "INTNAME":
                    aparam.Name = GetAsString();
                    break;
                default:
                    if (propname[0] != '/')
                        throw new NamedException("Property not suported in Param:" + propname, propname);
                    break;
            }
        }

        private void ReadParamValue(Param aparam)
        {
            try
            {
                aparam.Value = ReadParamValueByType(aparam.ParamType);
            }
            catch (FormatException)
            {
                if (!string.Equals(proptype, "String", StringComparison.OrdinalIgnoreCase))
                    throw;

                RepairStringSerializedParamValue(aparam);
            }
        }

        private Variant ReadParamValueByType(ParamType paramType)
        {
            switch (paramType)
            {
                case ParamType.String:
                case ParamType.ExpreA:
                case ParamType.ExpreB:
                case ParamType.Subst:
                case ParamType.SubstExpre:
                case ParamType.List:
                case ParamType.SubsExpreList:
                case ParamType.InitialValue:
                case ParamType.Unknown:
                    return GetAsString();
                case ParamType.Integer:
                    return GetAsInteger();
                case ParamType.Double:
                    return GetAsDouble();
                case ParamType.Currency:
                    return GetAsDouble();
                case ParamType.Date:
                case ParamType.Time:
                case ParamType.DateTime:
                    return GetAsDateTime();
                case ParamType.Bool:
                    return GetAsBool();
                default:
                    return GetAsString();
            }
        }

        private void RepairStringSerializedParamValue(Param aparam)
        {
            string stringValue = GetAsString();
            if (TryParseDateLikeParamValue(stringValue, out Variant repairedValue, out ParamType repairedType))
            {
                aparam.ParamType = repairedType;
                aparam.Value = repairedValue;
                return;
            }

            aparam.ParamType = ParamType.String;
            aparam.Value = stringValue;
        }

        private static bool TryParseDateLikeParamValue(string stringValue, out Variant repairedValue, out ParamType repairedType)
        {
            repairedValue = new Variant();
            repairedType = ParamType.Unknown;

            if (string.IsNullOrWhiteSpace(stringValue))
                return false;

            string[] formats = new[]
            {
                "yyyy-MM-dd",
                "HH:mm:ss",
                "yyyy-MM-ddTHH:mm:ss",
                "yyyy-MM-ddTHH:mm:ss.fff",
                "yyyy-MM-ddTHH:mm:ss.fffffff"
            };

            if (!DateTime.TryParseExact(stringValue, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
                return false;

            repairedType = InferDateLikeParamType(stringValue);
            repairedValue = parsedDate;
            return true;
        }

        private static ParamType InferDateLikeParamType(string stringValue)
        {
            if (stringValue.IndexOf('T') >= 0)
                return ParamType.DateTime;

            if (stringValue.IndexOf(':') >= 0)
                return ParamType.Time;

            return ParamType.Date;
        }
        private void ReadCompProp(PrintPosItem comp)
        {
            bool assigned = false;
            switch (propname)
            {
                case "PRINTCONDITION":
                    comp.PrintCondition = GetAsString();
                    assigned = true;
                    break;
                case "DOAFTERPRINT":
                    comp.DoAfterPrint = GetAsString();
                    assigned = true;
                    break;
                case "ANNOTATION":
                    comp.AnnotationExpression = GetAsString();
                    assigned = true;
                    break;
                case "DOBEFOREPRINT":
                    comp.DoBeforePrint = GetAsString();
                    assigned = true;
                    break;
                case "WIDTH":
                    comp.Width = GetAsInteger();
                    assigned = true;
                    break;
                case "HEIGHT":
                    comp.Height = GetAsInteger();
                    assigned = true;
                    break;
                case "POSX":
                    comp.PosX = GetAsInteger();
                    assigned = true;
                    break;
                case "POSY":
                    comp.PosY = GetAsInteger();
                    assigned = true;
                    break;
                case "ALIGN":
                    comp.Align = (PrintItemAlign)GetAsInteger();
                    assigned = true;
                    break;
                case "NAME":
                    comp.Name = GetAsString();
                    assigned = true;
                    break;
            }
            if (assigned)
                return;
            if (comp is PrintItemText)
            {
                PrintItemText compt = (PrintItemText)comp;
                switch (propname)
                {
                    case "WFONTNAME":
                        compt.WFontName = GetAsString();
                        assigned = true;
                        break;
                    case "LFONTNAME":
                        compt.LFontName = GetAsString();
                        assigned = true;
                        break;
                    case "TYPE1FONT":
                        compt.Type1Font = (PDFFontType)GetAsInteger();
                        assigned = true;
                        break;
                    case "FONTSIZE":
                        compt.FontSize = (short)GetAsInteger();
                        compt.FontSizeHundredths = GetHundredths();
                        assigned = true;
                        break;
                    case "FONTROTATION":
                        compt.FontRotation = (short)GetAsInteger();
                        assigned = true;
                        break;
                    case "FONTSTYLE":
                        compt.FontStyle = GetAsInteger();
                        assigned = true;
                        break;
                    case "FONTCOLOR":
                        compt.FontColor = GetAsInteger();
                        assigned = true;
                        break;
                    case "BACKCOLOR":
                        compt.BackColor = GetAsInteger();
                        assigned = true;
                        break;
                    case "TRANSPARENT":
                        compt.Transparent = GetAsBool();
                        assigned = true;
                        break;
                    case "CUTTEXT":
                        compt.CutText = GetAsBool();
                        assigned = true;
                        break;
                    case "ALIGNMENT":
                        TextAlignType newalign = TextAlignType.Left;
                        int aalign = GetAsInteger();
                        if ((aalign & MetaFile.AlignmentFlags_AlignRight) > 0)
                            newalign = TextAlignType.Right;
                        else
                            if ((aalign & MetaFile.AlignmentFlags_AlignHCenter) > 0)
                            newalign = TextAlignType.Center;
                        else
                                if ((aalign & MetaFile.AlignmentFlags_AlignHJustify) > 0)
                            newalign = TextAlignType.Justify;
                        compt.Alignment = newalign;
                        assigned = true;
                        break;
                    case "VALIGNMENT":
                        TextAlignVerticalType vnewalign = TextAlignVerticalType.Top;
                        int valign = GetAsInteger();
                        if ((valign & MetaFile.AlignmentFlags_AlignBottom) > 0)
                            vnewalign = TextAlignVerticalType.Bottom;
                        else
                            if ((valign & MetaFile.AlignmentFlags_AlignVCenter) > 0)
                            vnewalign = TextAlignVerticalType.Center;
                        compt.VAlignment = vnewalign;
                        assigned = true;
                        break;
                    case "WORDWRAP":
                        compt.WordWrap = GetAsBool();
                        assigned = true;
                        break;
                    case "ISHTML":
                        compt.IsHtml = GetAsBool();
                        assigned = true;
                        break;
                    case "SINGLELINE":
                        compt.SingleLine = GetAsBool();
                        assigned = true;
                        break;
                    case "WORDBREAK":
                        compt.WordBreak = GetAsBool();
                        assigned = true;
                        break;
                    case "INTERLINE":
                        compt.InterLine = GetAsInteger();
                        assigned = true;
                        break;
                    case "BIDIMODES":
                        // Every language, as Delphi reads it (BidiModes.Text): written after BIDIMODE, so it wins
                        compt.BidiModes = DelphiTextToStrings(GetAsString());
                        assigned = true;
                        break;
                    case "BIDIMODE":
                        // Mode of the current language (Delphi TRpBidiMode: 0 No, 1 Partial, 2 Full)
                        switch (GetAsInteger())
                        {
                            case 1:
                                compt.BidiMode = BidiModeType.Partial;
                                break;
                            case 2:
                                compt.BidiMode = BidiModeType.Full;
                                break;
                            default:
                                compt.BidiMode = BidiModeType.No;
                                break;
                        }
                        assigned = true;
                        break;
                    case "MULTIPAGE":
                        compt.MultiPage = GetAsBool();
                        assigned = true;
                        break;
                    case "PRINTSTEP":
                        compt.PrintStep = (PrintStepType)GetAsInteger();
                        assigned = true;
                        break;
                }
            }
            if (assigned)
                return;
            if (comp is LabelItem)
            {
                LabelItem compl = (LabelItem)comp;
                switch (propname)
                {
                    case "WIDETEXT":
                        FillStringsNoTrim(compl.AllStrings);
                        assigned = true;
                        break;
                }
            }
            if (comp is ExpressionItem)
            {
                ExpressionItem compe = (ExpressionItem)comp;
                switch (propname)
                {
                    case "EXPRESSION":
                        compe.Expression = GetAsString();
                        assigned = true;
                        break;
                    case "AGINIVALUE":
                        compe.AgIniValue = GetAsString();
                        assigned = true;
                        break;
                    case "EXPORTEXPRESSION":
                        compe.ExportExpression = GetAsString();
                        assigned = true;
                        break;
                    case "DATATYPE":
                        compe.DataType = (ParamType)GetAsInteger();
                        assigned = true;
                        break;
                    case "DISPLAYFORMAT":
                        compe.DisplayFormat = GetAsString();
                        assigned = true;
                        break;
                    case "IDENTIFIER":
                        compe.Identifier = GetAsString();
                        assigned = true;
                        break;
                    case "GROUPNAME":
                        compe.GroupName = GetAsString();
                        assigned = true;
                        break;
                    case "AGGREGATE":
                        compe.Aggregate = (Aggregate)GetAsInteger();
                        assigned = true;
                        break;
                    case "AGTYPE":
                        compe.AgType = (AggregateType)GetAsInteger();
                        assigned = true;
                        break;
                    case "AUTOEXPAND":
                        compe.AutoExpand = GetAsBool();
                        assigned = true;
                        break;
                    case "AUTOCONTRACT":
                        compe.AutoContract = GetAsBool();
                        assigned = true;
                        break;
                    case "PRINTONLYONE":
                        compe.PrintOnlyOne = GetAsBool();
                        assigned = true;
                        break;
                    case "PRINTNULLS":
                        compe.PrintNulls = GetAsBool();
                        assigned = true;
                        break;
                    case "EXPORTDISPLAYFORMAT":
                        compe.ExportDisplayFormat = GetAsString();
                        assigned = true;
                        break;
                    case "EXPORTLINE":
                        compe.ExportLine = GetAsInteger();
                        assigned = true;
                        break;
                    case "EXPORTPOSITION":
                        compe.ExportPosition = GetAsInteger();
                        assigned = true;
                        break;
                    case "EXPORTSIZE":
                        compe.ExportSize = GetAsInteger();
                        assigned = true;
                        break;
                    case "EXPORTDONEWLINE":
                        compe.ExportDoNewLine = GetAsBool();
                        assigned = true;
                        break;
                }
            }
            if (assigned)
                return;
            if (comp is ShapeItem)
            {
                ShapeItem comps = (ShapeItem)comp;
                switch (propname)
                {
                    case "SHAPE":
                        comps.Shape = (ShapeType)GetAsInteger();
                        assigned = true;
                        break;
                    case "BRUSHSTYLE":
                        comps.BrushStyle = (BrushType)GetAsInteger();
                        assigned = true;
                        break;
                    case "BRUSHCOLOR":
                        comps.BrushColor = GetAsInteger();
                        assigned = true;
                        break;
                    case "PENSTYLE":
                        comps.PenStyle = (PenType)GetAsInteger();
                        assigned = true;
                        break;
                    case "PENCOLOR":
                        comps.PenColor = GetAsInteger();
                        assigned = true;
                        break;
                    case "PENWIDTH":
                        comps.PenWidth = GetAsInteger();
                        assigned = true;
                        break;
                }
            }
            if (assigned)
                return;
            if (comp is ImageItem)
            {
                ImageItem compi = (ImageItem)comp;
                switch (propname)
                {
                    case "EXPRESSION":
                        compi.Expression = GetAsString();
                        assigned = true;
                        break;
                    case "DPIRES":
                        compi.dpires = GetAsInteger();
                        assigned = true;
                        break;
                    case "DRAWSTYLE":
                        compi.DrawStyle = (ImageDrawStyleType)GetAsInteger();
                        assigned = true;
                        break;
                    case "CACHEDIMAGE":
                        if (propvalue != "False")
                            compi.SharedImage = (SharedImageType)GetAsInteger();
                        assigned = true;
                        break;
                    case "STREAM":
                        BinToStream(compi.Stream);
                        assigned = true;
                        break;
                    case "ROTATION":
                        compi.Rotation = (short)GetAsInteger();
                        assigned = true;
                        break;
                    case "COPYMODE":
                        compi.CopyMode = GetAsInteger();
                        assigned = true;
                        break;
                }
            }
            if (assigned)
                return;
            if (comp is BarcodeItem)
            {
                BarcodeItem compb = (BarcodeItem)comp;
                switch (propname)
                {
                    case "EXPRESSION":
                        compb.Expression = GetAsString();
                        assigned = true;
                        break;
                    case "MODUL":
                        compb.Modul = GetAsInteger();
                        assigned = true;
                        break;
                    case "RATIO":
                        compb.Ratio = GetAsDouble();
                        assigned = true;
                        break;
                    case "TYP":
                        compb.BarType = (BarcodeType)GetAsInteger();
                        assigned = true;
                        break;
                    case "CHECKSUM":
                        compb.Checksum = GetAsBool();
                        assigned = true;
                        break;
                    case "TRANSPARENT":
                        compb.Transparent = GetAsBool();
                        assigned = true;
                        break;
                    case "DISPLAYFORMAT":
                        compb.DisplayFormat = GetAsString();
                        assigned = true;
                        break;
                    case "ROTATION":
                        compb.Rotation = (short)GetAsInteger();
                        assigned = true;
                        break;
                    case "BCOLOR":
                        compb.BColor = GetAsInteger();
                        assigned = true;
                        break;
                    case "BACKCOLOR":
                        compb.BackColor = GetAsInteger();
                        assigned = true;
                        break;
                    case "NUMCOLUMNS":
                        compb.NumColumns = GetAsInteger();
                        assigned = true;
                        break;
                    case "NUMROWS":
                        compb.NumRows = GetAsInteger();
                        assigned = true;
                        break;
                    case "ECCLEVEL":
                        compb.ECCLevel = GetAsInteger();
                        assigned = true;
                        break;
                    case "TRUNCATED":
                        compb.Truncated = GetAsBool();
                        assigned = true;
                        break;
                }
            }
            if (assigned)
                return;
            if (comp is ChartItem)
            {
                ChartItem compc = (ChartItem)comp;
                switch (propname)
                {
                    case "VALUEEXPRESSION":
                        compc.ValueExpression = GetAsString();
                        assigned = true;
                        break;
                    case "VALUEXEXPRESSION":
                        compc.ValueXExpression = GetAsString();
                        assigned = true;
                        break;
                    case "GETVALUECONDITION":
                        compc.GetValueCondition = GetAsString();
                        assigned = true;
                        break;
                    case "CHANGESERIEEXPRESSION":
                        compc.ChangeSerieExpression = GetAsString();
                        assigned = true;
                        break;
                    case "CAPTIONEXPRESSION":
                        compc.CaptionExpression = GetAsString();
                        assigned = true;
                        break;
                    case "COLOREXPRESSION":
                        compc.ColorExpression = GetAsString();
                        assigned = true;
                        break;
                    case "SERIECOLOREXPRESSION":
                        compc.SerieColorExpression = GetAsString();
                        assigned = true;
                        break;
                    case "SERIECAPTION":
                        compc.SerieCaption = GetAsString();
                        assigned = true;
                        break;
                    case "CLEAREXPRESSION":
                        compc.ClearExpression = GetAsString();
                        assigned = true;
                        break;
                    case "IDENTIFIER":
                        compc.Identifier = GetAsString();
                        assigned = true;
                        break;
                    case "CHANGESERIEBOOL":
                        compc.ChangeSerieBool = GetAsBool();
                        assigned = true;
                        break;
                    case "CLEAREXPRESSIONBOOL":
                        compc.ClearExpressionBool = GetAsBool();
                        assigned = true;
                        break;
                    case "CHARTTYPE":
                        compc.ChartStyle = (ChartType)GetAsInteger();
                        assigned = true;
                        break;
                    case "DRIVER":
                        compc.Driver = (ChartDriver)GetAsInteger();
                        assigned = true;
                        break;
                    case "VIEW3D":
                        compc.View3d = GetAsBool();
                        assigned = true;
                        break;
                    case "VIEW3DWALLS":
                        compc.View3dWalls = GetAsBool();
                        assigned = true;
                        break;
                    case "PERSPECTIVE":
                        compc.Perspective = GetAsInteger();
                        assigned = true;
                        break;
                    case "ELEVATION":
                        compc.Elevation = GetAsInteger();
                        assigned = true;
                        break;
                    case "ROTATION":
                        compc.Rotation = GetAsInteger();
                        assigned = true;
                        break;
                    case "ZOOM":
                        compc.Zoom = GetAsInteger();
                        assigned = true;
                        break;
                    case "HORZOFFSET":
                        compc.HorzOffset = GetAsInteger();
                        assigned = true;
                        break;
                    case "VERTOFFSET":
                        compc.VertOffset = GetAsInteger();
                        assigned = true;
                        break;
                    case "TILT":
                        compc.Tilt = GetAsInteger();
                        assigned = true;
                        break;
                    case "ORTHOGONAL":
                        compc.Orthogonal = GetAsBool();
                        assigned = true;
                        break;
                    case "MULTIBAR":
                        compc.MultiBar = (BarType)GetAsInteger();
                        assigned = true;
                        break;
                    case "RESOLUTION":
                        compc.Resolution = GetAsInteger();
                        assigned = true;
                        break;
                    case "SHOWLEGEND":
                        compc.ShowLegend = GetAsBool();
                        assigned = true;
                        break;
                    case "SHOWHINT":
                        compc.ShowHint = GetAsBool();
                        assigned = true;
                        break;
                    case "MARKSTYLE":
                        compc.MarkStyle = GetAsInteger();
                        assigned = true;
                        break;
                    case "HORZFONTSIZE":
                        compc.HorzFontSize = GetAsInteger();
                        assigned = true;
                        break;
                    case "VERTFONTSIZE":
                        compc.VertFontSize = GetAsInteger();
                        assigned = true;
                        break;
                    case "HORZFONTROTATION":
                        compc.HorzFontRotation = GetAsInteger();
                        assigned = true;
                        break;
                    case "VERTFONTROTATION":
                        compc.VertFontRotation = GetAsInteger();
                        assigned = true;
                        break;
                    case "AUTORANGE":
                        compc.AutoRange = (Series.AutoRangeAxis)GetAsInteger();
                        assigned = true;
                        break;
                    case "YMIN":
                        compc.AxisYInitial = GetAsDouble();
                        assigned = true;
                        break;
                    case "YMAX":
                        compc.AxisYFinal = GetAsDouble();
                        assigned = true;
                        break;
                    case "SERIESCOLORS":
                        compc.SeriesColorsText = GetAsString();
                        assigned = true;
                        break;
                }
            }
            if (assigned)
                return;
            if (propname[0] != '/')
                throw new UnNamedException("Property not suported in " + compclass + ":" + propname);
        }
        // Delphi TStrings.Text: one item per line (CR LF, CR or LF), the line break that ends the last
        // line does not add an empty item
        private static Strings DelphiTextToStrings(string text)
        {
            Strings list = new Strings();
            int start = 0;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == (char)13 || c == (char)10)
                {
                    list.Add(text.Substring(start, i - start));
                    if (c == (char)13 && i + 1 < text.Length && text[i + 1] == (char)10)
                        i++;
                    start = i + 1;
                }
                i++;
            }
            if (start < text.Length)
                list.Add(text.Substring(start));
            return list;
        }
    }
    /// <summary>
    /// Class used to write a report template to a file (or stream) in xml format
    /// </summary>
    public class ReportWriter
    {
        const int C_MAXDATAWIDTH = 40;
        BaseReport areport;
        static NumberFormatInfo numberformat;
        static string ALPHACHARS;
        static object flag = 2;
        private static void AddRangeToSBuilder(StringBuilder sbuilder, char firstchar, char lastchar)
        {
            char current = firstchar;
            while (current <= lastchar)
            {
                sbuilder.Append(current);
                current = (char)(((int)current) + 1);
            }
        }
        static ReportWriter()
        {
            Monitor.Enter(flag);
            try
            {
                if (numberformat == null)
                {
                    numberformat = new NumberFormatInfo();
                    numberformat.NumberDecimalSeparator = ".";
                    numberformat.NumberGroupSeparator = "";
                    StringBuilder sbuilder = new StringBuilder();
                    AddRangeToSBuilder(sbuilder, '0', '9');
                    AddRangeToSBuilder(sbuilder, 'A', 'Z');
                    AddRangeToSBuilder(sbuilder, 'a', 'z');
                    sbuilder.Append("_ .()=;:");
                    ALPHACHARS = sbuilder.ToString();
                }
            }
            finally
            {
                Monitor.Exit(flag);
            }
        }
        /// <summary>
        /// Create the report reader instance, you must supply the report where the
        /// template will be loaded
        /// </summary>
        /// <param name="rp"></param>
        public ReportWriter(BaseReport rp)
        {
            areport = rp;
        }


        private static bool RpIsAlpha(char c)
        {
#if REPMAN_DOTNET1
			foreach (char a in ALPHACHARS)
			{
				if (a==c)
					return true;
			}
			return false;
#else
            return (ALPHACHARS.Contains(c.ToString()));
#endif
        }
        private static string RpBoolToStr(bool avalue)
        {
            if (avalue)
                return "True";
            else
                return "False";
        }
        private static string StringToRpString(String astring)
        {
            if (astring == null)
                astring = "";
            int alen = 0;
            string asubs;
            StringBuilder aresult = new StringBuilder();
            foreach (char c in astring)
            {
                if (RpIsAlpha(c))
                {
                    aresult.Append(c);
                    alen++;
                    if (alen > C_MAXDATAWIDTH)
                    {
                        alen = 0;
                        aresult.Append((char)13);
                        aresult.Append((char)10);
                    }
                }
                else
                {
                    asubs = '#' + ((int)c).ToString() + '#';
                    aresult.Append(asubs);
                    alen = alen + asubs.Length;
                    if (alen > C_MAXDATAWIDTH)
                    {
                        alen = 0;
                        aresult.Append((char)13);
                        aresult.Append((char)10);
                    }
                }
            }
            return aresult.ToString();
        }

        private static void WritePropertyS(string propname, string propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"String\">" + StringToRpString(propvalue) + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        private static void WritePropertyI(string propname, int propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"Integer\">" + propvalue.ToString() + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        // The whole points as always, and the hundredths of a point only when there are any
        private static void WriteFontSize(short size, short hundredths, Stream astream)
        {
            if (hundredths == 0)
                WritePropertyI("FONTSIZE", size, astream);
            else
                StreamUtil.SWriteLine(astream, "<FONTSIZE type=\"Integer\" " + ReportReader.HundredthsAttribute +
                    hundredths.ToString(CultureInfo.InvariantCulture) + "\">" + size.ToString(CultureInfo.InvariantCulture) + "</FONTSIZE>");
        }
        private static void WritePropertyBool(string propname, bool propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"Boolean\">" + RpBoolToStr(propvalue) + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        private static void WritePropertyB(string propname, Stream propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"Binary\" size=\"" + propvalue.Length.ToString() + "\">" +
                StringToRpString(StreamUtil.StreamToHex(propvalue)) + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        private static string RpDoubleToStr(double avalue)
        {
#if NETFRAMEWORK
            // .NET Framework writes 15 digits (0.30000000000000004 as 0.3); .NET Core 3.0 and later,
            // Delphi and TypeScript the shortest text that reads back as the same double
            string text = avalue.ToString("R", numberformat);
            double back;
            if (!double.TryParse(text, NumberStyles.Float, numberformat, out back) || !back.Equals(avalue))
                text = avalue.ToString("G17", numberformat);
            return text;
#else
            return avalue.ToString(numberformat);
#endif
        }
        private static void WritePropertyD(string propname, double propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"Double\">" +
                RpDoubleToStr(propvalue) + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        private static void WritePropertyDateTime(string propname, DateTime propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"DateTime\">" +
                RpDoubleToStr(DateUtil.DateTimeToDelphiDateTime(propvalue)) + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        private static void WritePropertyDate(string propname, DateTime propvalue, Stream astream)
        {
            string astring = "<" + propname + " type=\"DateTime\">" +
                RpDoubleToStr(DateUtil.DateTimeToDelphiDate(propvalue)) + "</" + propname + ">";
            StreamUtil.SWriteLine(astream, astring);
        }
        private void WriteReportPropsXML(BaseReport areport, Stream astream, StreamVersion version)
        {
            // Write UndoCue
            if ((version == StreamVersion.V2) && (areport.UndoCue != null))
            {
                if ((areport.UndoCue.UndoOperations.Count != 0) || (areport.UndoCue.RedoOperations.Count != 0))
                {
                    WriteUndoCue(astream, areport.UndoCue);
                }
            }
            WritePropertyS("WFONTNAME", areport.WFontName, astream);
            WritePropertyS("LFONTNAME", areport.LFontName, astream);
            WritePropertyBool("GRIDVISIBLE", areport.GridVisible, astream);
            WritePropertyBool("GRIDLINES", areport.GridLines, astream);
            WritePropertyBool("GRIDENABLED", areport.GridEnabled, astream);
            WritePropertyI("GRIDCOLOR", areport.GridColor, astream);
            WritePropertyI("GRIDWIDTH", areport.GridWidth, astream);
            WritePropertyI("GRIDHEIGHT", areport.GridHeight, astream);
            WritePropertyI("PAGEORIENTATION", (int)areport.PageOrientation, astream);
            WritePropertyI("PAGESIZE", (int)areport.PageSize, astream);
            WritePropertyI("PAGESIZEQT", areport.PageSizeIndex, astream);
            WritePropertyI("PAGEHEIGHT", areport.PageHeight, astream);
            WritePropertyI("PAGEWIDTH", areport.PageWidth, astream);
            WritePropertyI("CUSTOMPAGEHEIGHT", areport.CustomPageHeight, astream);
            WritePropertyI("CUSTOMPAGEWIDTH", areport.CustomPageWidth, astream);
            WritePropertyI("PAGEBACKCOLOR", (int)areport.PageBackColor, astream);
            WritePropertyI("PREVIEWSTYLE", (int)areport.AutoScale, astream);
            WritePropertyBool("PREVIEWMARGINS", areport.PreviewMargins, astream);
            WritePropertyI("PREVIEWWINDOW", (int)areport.PreviewWindow, astream);
            WritePropertyI("LEFTMARGIN", areport.LeftMargin, astream);
            WritePropertyI("TOPMARGIN", areport.TopMargin, astream);
            WritePropertyI("RIGHTMARGIN", areport.RightMargin, astream);
            WritePropertyI("BOTTOMMARGIN", areport.BottomMargin, astream);
            WritePropertyI("PRINTERSELECT", (int)areport.PrinterSelect, astream);
            WritePropertyI("LANGUAGE", areport.Language, astream);
            WritePropertyI("COPIES", areport.Copies, astream);
            WritePropertyBool("COLLATECOPIES", areport.CollateCopies, astream);
            WritePropertyBool("TWOPASS", areport.TwoPass, astream);
            WritePropertyI("PRINTERFONTS", (int)areport.PrinterFonts, astream);
            WritePropertyBool("PRINTONLYIFDATAAVAILABLE", areport.PrintOnlyIfDataAvailable, astream);
            WritePropertyI("STREAMFORMAT", (int)areport.StreamFormat, astream);
            WritePropertyBool("REPORTACTIONDRAWERBEFORE", areport.ActionBefore, astream);
            WritePropertyBool("REPORTACTIONDRAWERAFTER", areport.ActionAfter, astream);
            WritePropertyBool("PREVIEWABOUT", areport.PreviewAbout, astream);
            WritePropertyI("TYPE1FONT", (int)areport.Type1Font, astream);
            WriteFontSize(areport.FontSize, areport.FontSizeHundredths, astream);
            WritePropertyI("FONTROTATION", areport.FontRotation, astream);
            WritePropertyI("FONTSTYLE", areport.FontStyle, astream);
            WritePropertyI("FONTCOLOR", areport.FontColor, astream);
            WritePropertyI("BACKCOLOR", areport.BackColor, astream);
            WritePropertyBool("TRANSPARENT", areport.Transparent, astream);
            WritePropertyBool("CUTTEXT", areport.CutText, astream);
            int aalign = 0;
            switch (areport.Alignment)
            {
                case TextAlignType.Right:
                    aalign = MetaFile.AlignmentFlags_AlignRight;
                    break;
                case TextAlignType.Center:
                    aalign = MetaFile.AlignmentFlags_AlignHCenter;
                    break;
                case TextAlignType.Justify:
                    aalign = MetaFile.AlignmentFlags_AlignHJustify;
                    break;
            }
            WritePropertyI("ALIGNMENT", aalign, astream);
            aalign = 0;
            switch (areport.VAlignment)
            {
                case TextAlignVerticalType.Bottom:
                    aalign = MetaFile.AlignmentFlags_AlignBottom;
                    break;
                case TextAlignVerticalType.Center:
                    aalign = MetaFile.AlignmentFlags_AlignVCenter;
                    break;
            }
            WritePropertyI("VALIGNMENT", aalign, astream);
            WritePropertyBool("WORDWRAP", areport.WordWrap, astream);
            WritePropertyBool("SINGLELINE", areport.SingleLine, astream);
            //            WritePropertyS("BIDIMODES",areport.BidiModes.Text,astream);
            WritePropertyBool("MULTIPAGE", areport.MultiPage, astream);
            WritePropertyI("PRINTSTEP", (int)areport.PrintStep, astream);
            WritePropertyI("PAPERSOURCE", areport.PaperSource, astream);
            WritePropertyI("DUPLEX", areport.Duplex, astream);
            WritePropertyS("FORCEPAPERNAME", areport.ForcePaperName, astream);
            WritePropertyI("LINESPERINCH", areport.LinesPerInch, astream);
            if (areport.PDFConformance != PDFConformanceType.PDF_1_4)
                WritePropertyI("PDFCONFORMANCE", (int)areport.PDFConformance, astream);
            if (areport.PDFCompressed)
                WritePropertyBool("PDFCOMPRESSED", areport.PDFCompressed, astream);
            if (areport.DocAuthor != null && areport.DocAuthor.Length > 0)
                WritePropertyS("DOCAUTHOR", areport.DocAuthor, astream);
            if (areport.DocCreator != null && areport.DocCreator.Length > 0)
                WritePropertyS("DOCCREATOR", areport.DocCreator, astream);
            if (areport.DocProducer != null && areport.DocProducer.Length > 0)
                WritePropertyS("DOCPRODUCER", areport.DocProducer, astream);
            if (areport.DocSubject != null && areport.DocSubject.Length > 0)
                WritePropertyS("DOCSUBJECT", areport.DocSubject, astream);
            if (areport.DocTitle != null && areport.DocTitle.Length > 0)
                WritePropertyS("DOCTITLE", areport.DocTitle, astream);
            if (areport.DocCreationDate != null && areport.DocCreationDate.Length > 0)
                WritePropertyS("DOCCREATIONDATE", areport.DocCreationDate, astream);
            if (areport.DocModificationDate != null && areport.DocModificationDate.Length > 0)
                WritePropertyS("DOCMODIFICATIONDATE", areport.DocModificationDate, astream);
            if (areport.DocKeywords != null && areport.DocKeywords.Length > 0)
                WritePropertyS("DOCKEYWORDS", areport.DocKeywords, astream);
            if (areport.DocXMPContent != null && areport.DocXMPContent.Length > 0)
                WritePropertyS("DOCXMPCONTENT", areport.DocXMPContent, astream);
        }
        // Delphi TStrings.Text: every item followed by CR LF
        private static string StringsToDelphiText(Strings list)
        {
            StringBuilder text = new StringBuilder();
            foreach (string line in list)
            {
                text.Append(line);
                text.Append((char)13);
                text.Append((char)10);
            }
            return text.ToString();
        }
        // BIDIMODE only says whether the current language is right to left (as Delphi writes it): BIDIMODES,
        // that Delphi reads too, is written when it holds more than that (BidiFull, other languages)
        private static bool NeedsBidiModes(PrintItemText compt)
        {
            int current = compt.GetBidiLanguageIndex();
            bool rightToLeft = compt.RightToLeft;
            for (int i = 0; i < compt.BidiModes.Count; i++)
            {
                BidiModeType implied = (i == current && rightToLeft) ? BidiModeType.Partial : BidiModeType.No;
                if (!string.Equals(compt.BidiModes[i], PrintItemText.BidiModeToString(implied), StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
        private static void WriteComponentXML(PrintPosItem comp, Stream astream, StreamVersion version)
        {
            StreamUtil.SWriteLine(astream, "<COMPONENT>");

            WritePropertyS("NAME", comp.Name, astream);
            if (comp.ClassName.Length == 0)
            {
                throw new Exception("No ClassName providem for component with name: " + comp.Name);
            }
            WritePropertyS("CLASSNAME", comp.ClassName, astream);
            WritePropertyI("WIDTH", comp.Width, astream);
            WritePropertyI("HEIGHT", comp.Height, astream);
            WritePropertyS("PRINTCONDITION", comp.PrintCondition, astream);
            WritePropertyS("DOBEFOREPRINT", comp.DoBeforePrint, astream);
            WritePropertyS("DOAFTERPRINT", comp.DoAfterPrint, astream);
            if (comp.AnnotationExpression != null && comp.AnnotationExpression.Length > 0)
                WritePropertyS("ANNOTATION", comp.AnnotationExpression, astream);
            // CommonPos
            WritePropertyI("POSX", comp.PosX, astream);
            WritePropertyI("POSY", comp.PosY, astream);
            WritePropertyI("ALIGN", (int)comp.Align, astream);
            // Common text component
            if (comp is PrintItemText)
            {
                PrintItemText compt = (PrintItemText)comp;
                WritePropertyS("WFONTNAME", compt.WFontName, astream);
                WritePropertyS("LFONTNAME", compt.LFontName, astream);
                // As the Delphi xml writer: Partial when right to left (also BidiFull, kept by BIDIMODES)
                int bidi = 0;
                if (compt.RightToLeft)
                    bidi = 1;
                WritePropertyI("BIDIMODE", bidi, astream);
                WritePropertyI("TYPE1FONT", (int)compt.Type1Font, astream);
                WriteFontSize(compt.FontSize, compt.FontSizeHundredths, astream);
                WritePropertyI("FONTROTATION", compt.FontRotation, astream);
                WritePropertyI("FONTSTYLE", compt.FontStyle, astream);
                WritePropertyI("FONTCOLOR", compt.FontColor, astream);
                WritePropertyI("BACKCOLOR", compt.BackColor, astream);
                WritePropertyBool("TRANSPARENT", compt.Transparent, astream);

                WritePropertyBool("CUTTEXT", compt.CutText, astream);
                int aalign = 0;
                switch (compt.Alignment)
                {
                    case TextAlignType.Right:
                        aalign = MetaFile.AlignmentFlags_AlignRight;
                        break;
                    case TextAlignType.Center:
                        aalign = MetaFile.AlignmentFlags_AlignHCenter;
                        break;
                    case TextAlignType.Justify:
                        aalign = MetaFile.AlignmentFlags_AlignHJustify;
                        break;
                }
                WritePropertyI("ALIGNMENT", aalign, astream);
                aalign = 0;
                switch (compt.VAlignment)
                {
                    case TextAlignVerticalType.Bottom:
                        aalign = MetaFile.AlignmentFlags_AlignBottom;
                        break;
                    case TextAlignVerticalType.Center:
                        aalign = MetaFile.AlignmentFlags_AlignVCenter;
                        break;
                }
                WritePropertyI("VALIGNMENT", aalign, astream);
                WritePropertyI("INTERLINE", compt.InterLine, astream);
                WritePropertyBool("WORDWRAP", compt.WordWrap, astream);
                if (compt.IsHtml)
                    WritePropertyBool("ISHTML", compt.IsHtml, astream);
                WritePropertyBool("WORDBREAK", compt.WordBreak, astream);
                WritePropertyBool("SINGLELINE", compt.SingleLine, astream);
                if (NeedsBidiModes(compt))
                    WritePropertyS("BIDIMODES", StringsToDelphiText(compt.BidiModes), astream);
                WritePropertyBool("MULTIPAGE", compt.MultiPage, astream);
                WritePropertyI("PRINTSTEP", (int)compt.PrintStep, astream);
            }
            // TRpLabel
            if (comp is LabelItem)
            {
                LabelItem compl = (LabelItem)comp;
                // WIDETEXT no puede representar saltos de línea dentro de un idioma
                // (cada línea es un idioma): los CR residuales se eliminan y los LF
                // embebidos se sustituyen por espacio antes de unir con CRLF.
                Strings cleanStrings = new Strings();
                foreach (string lang in compl.AllStrings)
                    cleanStrings.Add(lang == null ? "" : lang.Replace("\r", "").Replace('\n', ' '));
                WritePropertyS("WIDETEXT", cleanStrings.Text, astream);
            }
            else
            // TRpExpression
            if (comp is ExpressionItem)
            {
                ExpressionItem compe = (ExpressionItem)comp;
                WritePropertyS("EXPRESSION", compe.Expression, astream);
                WritePropertyS("AGINIVALUE", compe.AgIniValue, astream);
                WritePropertyS("EXPORTEXPRESSION", compe.ExportExpression, astream);
                WritePropertyI("DATATYPE", (int)compe.DataType, astream);
                WritePropertyS("DISPLAYFORMAT", compe.DisplayFormat, astream);
                WritePropertyS("IDENTIFIER", compe.Identifier, astream);
                WritePropertyI("AGGREGATE", (int)compe.Aggregate, astream);
                WritePropertyS("GROUPNAME", compe.GroupName, astream);
                WritePropertyI("AGTYPE", (int)compe.AgType, astream);
                WritePropertyBool("AUTOEXPAND", compe.AutoExpand, astream);
                WritePropertyBool("AUTOCONTRACT", compe.AutoContract, astream);
                WritePropertyBool("PRINTONLYONE", compe.PrintOnlyOne, astream);
                WritePropertyBool("PRINTNULLS", compe.PrintNulls, astream);
                WritePropertyS("EXPORTDISPLAYFORMAT", compe.ExportDisplayFormat, astream);
                WritePropertyI("EXPORTLINE", compe.ExportLine, astream);
                WritePropertyI("EXPORTPOSITION", compe.ExportPosition, astream);
                WritePropertyI("EXPORTSIZE", compe.ExportSize, astream);
                WritePropertyBool("EXPORTDONEWLINE", compe.ExportDoNewLine, astream);
            }
            else
            // TRpShape            
            if (comp is ShapeItem)
            {
                ShapeItem comps = (ShapeItem)comp;
                WritePropertyI("SHAPE", (int)comps.Shape, astream);
                WritePropertyI("BRUSHSTYLE", (int)comps.BrushStyle, astream);
                WritePropertyI("BRUSHCOLOR", comps.BrushColor, astream);
                WritePropertyI("PENSTYLE", (int)comps.PenStyle, astream);
                WritePropertyI("PENCOLOR", comps.PenColor, astream);
                WritePropertyI("PENWIDTH", comps.PenWidth, astream);
            }
            else
            // TRpImage
            if (comp is ImageItem)
            {
                ImageItem compi = (ImageItem)comp;
                WritePropertyS("EXPRESSION", compi.Expression, astream);
                if (compi.Stream != null)
                    if (compi.Stream.Length > 0)
                    {
                        compi.Stream.Seek(0, SeekOrigin.Begin);
                        WritePropertyB("STREAM", compi.Stream, astream);
                    }
                WritePropertyI("ROTATION", compi.Rotation, astream);
                WritePropertyI("DRAWSTYLE", (int)compi.DrawStyle, astream);
                WritePropertyI("DPIRES", compi.dpires, astream);
                WritePropertyI("COPYMODE", compi.CopyMode, astream);
                WritePropertyI("CACHEDIMAGE", (int)compi.SharedImage, astream);
            }
            else
            // TRpChart
            if (comp is ChartItem)
            {
                ChartItem compc = (ChartItem)comp;
                WritePropertyS("VALUEEXPRESSION", compc.ValueExpression, astream);
                WritePropertyS("VALUEXEXPRESSION", compc.ValueXExpression, astream);
                WritePropertyS("GETVALUECONDITION", compc.GetValueCondition, astream);
                WritePropertyS("CHANGESERIEEXPRESSION", compc.ChangeSerieExpression, astream);
                WritePropertyS("CAPTIONEXPRESSION", compc.CaptionExpression, astream);
                WritePropertyS("COLOREXPRESSION", compc.ColorExpression, astream);
                WritePropertyS("SERIECOLOREXPRESSION", compc.SerieColorExpression, astream);
                WritePropertyS("SERIECAPTION", compc.SerieCaption, astream);
                WritePropertyS("CLEAREXPRESSION", compc.ClearExpression, astream);
                // The colors of the Delphi Series collection, not written by the Delphi xml writer (its
                // reader ignores this property)
                string seriesColors = compc.SeriesColorsText;
                if ((version > StreamVersion.V1) && (seriesColors.Length > 0))
                    WritePropertyS("SERIESCOLORS", seriesColors, astream);
                WritePropertyBool("CHANGESERIEBOOL", compc.ChangeSerieBool, astream);
                WritePropertyI("CHARTTYPE", (int)compc.ChartStyle, astream);
                WritePropertyS("IDENTIFIER", compc.Identifier, astream);
                WritePropertyBool("CLEAREXPRESSIONBOOL", compc.ClearExpressionBool, astream);
                WritePropertyI("DRIVER", (int)compc.Driver, astream);
                WritePropertyBool("VIEW3D", compc.View3d, astream);
                WritePropertyBool("VIEW3DWALLS", compc.View3dWalls, astream);
                WritePropertyI("PERSPECTIVE", compc.Perspective, astream);
                WritePropertyI("ELEVATION", compc.Elevation, astream);
                WritePropertyI("ROTATION", compc.Rotation, astream);
                WritePropertyI("ZOOM", compc.Zoom, astream);
                WritePropertyI("HORZOFFSET", compc.HorzOffset, astream);
                WritePropertyI("VERTOFFSET", compc.VertOffset, astream);
                WritePropertyI("TILT", compc.Tilt, astream);
                WritePropertyBool("ORTHOGONAL", compc.Orthogonal, astream);
                WritePropertyI("MULTIBAR", (int)compc.MultiBar, astream);
                WritePropertyI("RESOLUTION", compc.Resolution, astream);
                WritePropertyBool("SHOWLEGEND", compc.ShowLegend, astream);
                WritePropertyBool("SHOWHINT", compc.ShowHint, astream);
                WritePropertyI("MARKSTYLE", compc.MarkStyle, astream);
                WritePropertyI("HORZFONTSIZE", compc.HorzFontSize, astream);
                WritePropertyI("VERTFONTSIZE", compc.VertFontSize, astream);
                WritePropertyI("HORZFONTROTATION", compc.HorzFontRotation, astream);
                WritePropertyI("VERTFONTROTATION", compc.VertFontRotation, astream);
                WritePropertyI("AUTORANGE", (int)compc.AutoRange, astream);
                WritePropertyD("YMIN", compc.AxisYInitial, astream);
                WritePropertyD("YMAX", compc.AxisYFinal, astream);
            }
            else
            // TRpBarcode
            if (comp is BarcodeItem)
            {
                BarcodeItem compb = (BarcodeItem)comp;
                WritePropertyS("EXPRESSION", compb.Expression, astream);
                WritePropertyI("MODUL", compb.Modul, astream);
                WritePropertyD("RATIO", compb.Ratio, astream);
                WritePropertyI("TYP", (int)compb.BarType, astream);
                WritePropertyBool("CHECKSUM", compb.Checksum, astream);
                WritePropertyBool("TRANSPARENT", compb.Transparent, astream);
                WritePropertyS("DISPLAYFORMAT", compb.DisplayFormat, astream);
                WritePropertyI("ROTATION", compb.Rotation, astream);
                WritePropertyI("BCOLOR", compb.BColor, astream);
                WritePropertyI("BACKCOLOR", compb.BackColor, astream);
                WritePropertyI("NUMCOLUMNS", compb.NumColumns, astream);
                WritePropertyI("NUMROWS", compb.NumRows, astream);
                WritePropertyI("ECCLEVEL", compb.ECCLevel, astream);
                WritePropertyBool("TRUNCATED", compb.Truncated, astream);
            }
            StreamUtil.SWriteLine(astream, "</COMPONENT>");

        }
        private void WriteDatabaseInfoXML(DatabaseInfo dbinfo, Stream astream, StreamVersion version)
        {
            WritePropertyS("ALIAS", dbinfo.Alias, astream);
            if (version > StreamVersion.V1)
            {
                WritePropertyS("NAME", dbinfo.Name, astream);
            }
            if (!string.IsNullOrWhiteSpace(dbinfo.ConfigFile))
                WritePropertyS("CONFIGFILE", dbinfo.ConfigFile, astream);
            if (!dbinfo.LoadParams)
                WritePropertyBool("LOADPARAMS", dbinfo.LoadParams, astream);
            //            WritePropertyBool("LOADDRIVERPARAMS",dbinfo.LoadDriverParams,astream);
            //            WritePropertyBool("LOGINPROMPT",dbinfo.LoginPrompt,astream);
            WritePropertyI("DRIVER", (int)dbinfo.Driver, astream);
            WritePropertyS("REPORTTABLE", dbinfo.ReportTable, astream);
            WritePropertyS("REPORTSEARCHFIELD", dbinfo.ReportSearchField, astream);
            WritePropertyS("REPORTFIELD", dbinfo.ReportField, astream);
            WritePropertyS("REPORTGROUPSTABLE", dbinfo.ReportGroupsTable, astream);
            WritePropertyS("ADOCONNECTIONSTRING", dbinfo.ConnectionString, astream);
            WritePropertyI("DOTNETDRIVER", (int)dbinfo.DotNetDriver, astream);
            WritePropertyS("PROVIDERFACTORY", dbinfo.ProviderFactory, astream);
        }
        private void WriteDataInfoXML(DataInfo dinfo, Stream astream, StreamVersion version)
        {
            WritePropertyS("ALIAS", dinfo.Alias, astream);
            if (version>StreamVersion.V1)
            {
                WritePropertyS("NAME", dinfo.Name, astream);
            }
            WritePropertyS("DATABASEALIAS", dinfo.DatabaseAlias, astream);
            WritePropertyS("SQL", dinfo.SQL, astream);
            if (!string.IsNullOrWhiteSpace(dinfo.SQLExplanation))
                WritePropertyS("SQLEXPLANATION", dinfo.SQLExplanation, astream);
            if (!string.IsNullOrWhiteSpace(dinfo.SQLExplanationError))
                WritePropertyS("SQLEXPLANATIONERROR", dinfo.SQLExplanationError, astream);
            if (dinfo.HubSchemaId != 0)
                WritePropertyI("HUBSCHEMAID", (int)dinfo.HubSchemaId, astream);
            // Only with a name: an older reader fails on what it does not know, so only a report that uses it can
            if (!string.IsNullOrEmpty(dinfo.SchemaName))
                WritePropertyS("SCHEMANAME", dinfo.SchemaName, astream);
            WritePropertyS("DATASOURCE", dinfo.DataSource, astream);
            WritePropertyS("MYBASEFILENAME", dinfo.MyBaseFilename, astream);
            WritePropertyS("MYBASEFIELDS", dinfo.MyBaseFields, astream);
            WritePropertyS("MYBASEINDEXFIELDS", dinfo.MyBaseIndexFields, astream);
            WritePropertyS("MYBASEMASTERFIELDS", dinfo.MyBaseMasterFields, astream);
            WritePropertyS("BDEINDEXFIELDS", dinfo.BDEIndexFields, astream);
            WritePropertyS("BDEINDEXNAME", dinfo.BDEIndexName, astream);
            WritePropertyS("BDETABLE", dinfo.BDETable, astream);
            WritePropertyI("BDETYPE", (int)dinfo.BDEType, astream);
            WritePropertyS("BDEFILTER", dinfo.BDEFilter, astream);
            WritePropertyS("BDEMASTERFIELDS", dinfo.BDEMasterFields, astream);
            WritePropertyS("BDEFIRSTRANGE", dinfo.BDEFirstRange, astream);
            WritePropertyS("BDELASTRANGE", dinfo.BDELastRange, astream);
            WritePropertyS("DATAUNIONS", dinfo.DataUnions.Text, astream);
            WritePropertyBool("GROUPUNION", dinfo.GroupUnion, astream);
            WritePropertyBool("OPENONSTART", dinfo.OpenOnStart, astream);
            WritePropertyBool("PARALLELUNION", dinfo.ParallelUnion, astream);
        }
        private void WriteParamXML(Param aparam, Stream astream, StreamVersion version)
        {
            WritePropertyS("NAME", aparam.Alias, astream);
            if (version > StreamVersion.V1)
            {
                WritePropertyS("INTNAME", aparam.Name, astream);
            }
            WritePropertyS("DESCRIPTION", aparam.Descriptions, astream);
            WritePropertyS("HINT", aparam.Hints, astream);
            // Every language, as DESCRIPTION and HINT (ErrorMessage is the one of the current language)
            WritePropertyS("ERRORMESSAGE", aparam.ErrorMessages, astream);
            WritePropertyS("VALIDATION", aparam.Validation, astream);
            WritePropertyS("SEARCH", aparam.Search, astream);
            WritePropertyBool("VISIBLE", aparam.Visible, astream);
            WritePropertyBool("ISREADONLY", aparam.IsReadOnly, astream);
            WritePropertyBool("NEVERVISIBLE", aparam.NeverVisible, astream);
            WritePropertyBool("ALLOWNULLS", aparam.AllowNulls, astream);
            WritePropertyI("PARAMTYPE", (int)aparam.ParamType, astream);
            WritePropertyS("DATASETS", aparam.Datasets.Text, astream);
            WritePropertyS("ITEMS", aparam.Items.Text, astream);
            WritePropertyS("VALUES", aparam.Values.Text, astream);
            WritePropertyS("SELECTED", aparam.Selected.Text, astream);
            WritePropertyS("LOOKUPDATASET", aparam.LookupDataset, astream);
            WritePropertyS("SEARCHDATASET", aparam.SearchDataset, astream);
            WritePropertyS("SEARCHPARAM", aparam.SearchParam, astream);
            switch (aparam.ParamType)
            {
                case ParamType.String:
                case ParamType.ExpreA:
                case ParamType.ExpreB:
                case ParamType.Subst:
                case ParamType.SubstExpre:
                case ParamType.List:
                case ParamType.SubsExpreList:
                case ParamType.InitialValue:
                case ParamType.Unknown:
                    WritePropertyS("VALUE", aparam.Value.ToString(), astream);
                    break;
                case ParamType.Integer:
                    if (aparam.Value.VarType == VariantType.String)
                    {
                        if (DoubleUtil.IsNumeric(aparam.Value.ToString(), NumberStyles.Integer))
                        {
                            int valorInt = Convert.ToInt32(aparam.Value.ToString());
                            aparam.Value = valorInt;
                            WritePropertyI("VALUE", valorInt, astream);
                        }
                        else
                            WritePropertyS("VALUE", aparam.Value.ToString(), astream);
                    }
                    else
                        WritePropertyI("VALUE", aparam.Value, astream);
                    break;
                case ParamType.Double:
                    if (aparam.Value.VarType == VariantType.String)
                    {
                        if (DoubleUtil.IsNumeric(aparam.Value.ToString(), NumberStyles.Float))
                        {
                            double valorInt = Convert.ToDouble(aparam.Value.ToString());
                            aparam.Value = valorInt;
                            WritePropertyD("VALUE", valorInt, astream);
                        }
                        else
                            WritePropertyS("VALUE", aparam.Value.ToString(), astream);
                    }
                    else
                        WritePropertyD("VALUE", aparam.Value, astream);
                    break;
                case ParamType.Currency:
                    if (aparam.Value.VarType == VariantType.String)
                    {
                        if (DoubleUtil.IsNumeric(aparam.Value.ToString(), NumberStyles.Currency))
                        {
                            double valorInt = Convert.ToDouble(aparam.Value.ToString());
                            aparam.Value = valorInt;
                            WritePropertyD("VALUE", valorInt, astream);
                        }
                        else
                            WritePropertyS("VALUE", aparam.Value.ToString(), astream);
                    }
                    else
                        WritePropertyD("VALUE", aparam.Value, astream);
                    break;
                case ParamType.Date:
                    WritePropertyDate("VALUE", aparam.Value, astream);
                    break;
                case ParamType.DateTime:
                case ParamType.Time:
                    WritePropertyDateTime("VALUE", aparam.Value, astream);
                    break;
                case ParamType.Bool:
                    WritePropertyBool("VALUE", aparam.Value, astream);
                    break;
            }

        }
        private void WriteSubReportXML(SubReport subrep, Stream astream)
        {
            WritePropertyS("NAME", subrep.Name, astream);
            WritePropertyS("ALIAS", subrep.Alias, astream);
            if (subrep.ParentSubReport != null)
                WritePropertyS("PARENTSUBREPORT", subrep.ParentSubReport.Name, astream);
            if (subrep.ParentSection != null)
                WritePropertyS("PARENTSECTION", subrep.ParentSection.Name, astream);
            WritePropertyBool("PRINTONLYIFDATAAVAILABLE", subrep.PrintOnlyIfDataAvailable, astream);
            WritePropertyBool("REOPENONPRINT", subrep.ReOpenOnPrint, astream);
        }
        private void WriteSectionXML(Section asection, Stream astream, StreamVersion  version)
        {
            StreamUtil.SWriteLine(astream, "<SECTION>");

            WritePropertyS("NAME", asection.Name, astream);
            WritePropertyI("WIDTH", asection.Width, astream);
            WritePropertyI("HEIGHT", asection.Height, astream);
            WritePropertyS("PRINTCONDITION", asection.PrintCondition, astream);
            WritePropertyS("DOBEFOREPRINT", asection.DoBeforePrint, astream);
            WritePropertyS("DOAFTERPRINT", asection.DoAfterPrint, astream);
            if (asection.SubReport != null)
                WritePropertyS("SUBREPORT", asection.SubReport.Name, astream);
            WritePropertyS("GROUPNAME", asection.GroupName, astream);
            WritePropertyS("CHANGEEXPRESSION", asection.ChangeExpression, astream);
            WritePropertyS("BEGINPAGEEXPRESSION", asection.BeginPageExpression, astream);
            // Saved by Delphi in its own format but not by its xml writer (its reader ignores this property)
            if ((version > StreamVersion.V1) && asection.BeginPage)
                WritePropertyBool("BEGINPAGE", asection.BeginPage, astream);
            WritePropertyS("SKIPEXPREV", asection.SkipExpreV, astream);
            WritePropertyS("SKIPEXPREH", asection.SkipExpreH, astream);
            WritePropertyS("SKIPTOPAGEEXPRE", asection.SkipToPageExpre, astream);
            WritePropertyS("BACKEXPRESSION", asection.BackExpression, astream);
            WritePropertyBool("CHANGEBOOL", asection.ChangeBool, astream);
            WritePropertyBool("PAGEREPEAT", asection.PageRepeat, astream);
            WritePropertyBool("FORCEPRINT", asection.ForcePrint, astream);
            WritePropertyBool("SKIPPAGE", asection.SkipPage, astream);
            WritePropertyBool("ALIGNBOTTOM", asection.AlignBottom, astream);
            WritePropertyI("SECTIONTYPE", (int)asection.SectionType, astream);
            WritePropertyBool("AUTOEXPAND", asection.AutoExpand, astream);
            WritePropertyBool("AUTOCONTRACT", asection.AutoContract, astream);
            WritePropertyBool("HORZDESP", asection.HorzDesp, astream);
            WritePropertyBool("VERTDESP", asection.VertDesp, astream);
            WritePropertyS("EXTERNALFILENAME", asection.ExternalFilename, astream);
            WritePropertyS("EXTERNALCONNECTION", asection.ExternalConnection, astream);
            WritePropertyS("EXTERNALTABLE", asection.ExternalTable, astream);
            WritePropertyS("EXTERNALFIELD", asection.ExternalField, astream);
            WritePropertyS("EXTERNALSEARCHFIELD", asection.ExternalSearchField, astream);
            WritePropertyS("EXTERNALSEARCHVALUE", asection.ExternalSearchValue, astream);
            WritePropertyI("STREAMFORMAT", (int)asection.StreamFormat, astream);
            if (asection.ChildSubReport != null)
            {
                WritePropertyS("CHILDSUBREPORT", asection.ChildSubReport.Name, astream);
            }
            WritePropertyBool("SKIPRELATIVEH", asection.SkipRelativeH, astream);
            WritePropertyBool("SKIPRELATIVEV", asection.SkipRelativeV, astream);
            WritePropertyI("SKIPTYPE", (int)asection.SkipType, astream);
            WritePropertyBool("ININUMPAGE", asection.IniNumPage, astream);
            WritePropertyBool("GLOBAL", asection.Global, astream);
            WritePropertyI("DPIRES", asection.dpires, astream);
            WritePropertyI("CACHEDIMAGE", (int)asection.SharedImage, astream);
            WritePropertyI("BACKSTYLE", (int)asection.BackStyle, astream);
            WritePropertyI("DRAWSTYLE", (int)asection.DrawStyle, astream);
            if (asection.Stream != null)
            {
                if (asection.Stream.Length > 0)
                {
                    asection.Stream.Seek(0, SeekOrigin.Begin);
                    WritePropertyB("STREAM", asection.Stream, astream);
                }
            }
            if (version>StreamVersion.V1)
            {
                WritePropertyBool("SYNCWIDTH", asection.SyncWidth, astream);
            }
            foreach (PrintPosItem aitem in asection.Components)
            {
                WriteComponentXML(aitem, astream, version);
            }
            StreamUtil.SWriteLine(astream, "</SECTION>");

        }
        /// <summary>
        /// Serializes a list of <see cref="PrintPosItem"/> components into an XML string
        /// wrapped inside a <c>&lt;SECTION&gt;</c> element.
        /// </summary>
        /// <param name="nitems">The components to serialize.</param>
        /// <returns>An XML string representing the supplied components.</returns>
        public static string WriteComponents(List<PrintPosItem> nitems)
        {
            string nresult = "";
            using (MemoryStream astream = new MemoryStream())
            {
                StreamUtil.SWriteLine(astream, "<SECTION>");
                foreach (PrintPosItem aitem in nitems)
                {
                    WriteComponentXML(aitem, astream, StreamVersion.V2);
                }
                StreamUtil.SWriteLine(astream, "</SECTION>");
                byte[] acontent = astream.ToArray();
                nresult = StreamUtil.ByteArrayToString(acontent, acontent.Length);
            }
            return nresult;
        }
        /// <summary>
        /// Save the report template to a stream, in xml format
        /// </summary>
        /// <param name="astream">The destination stream.</param>
        /// <param name="streamVersion">The version of the stream format to write.</param>
        public void SaveToStream(Stream astream, StreamVersion streamVersion = StreamVersion.V2)
        {
            // Check if the format should be compressed
            if (areport.StreamFormat == StreamFormatType.XMLZlib)
            {
#if REPMAN_ZLIB
                ICSharpCode.SharpZipLib.Zip.Compression.Deflater inf = new ICSharpCode.SharpZipLib.Zip.Compression.Deflater();
                ICSharpCode.SharpZipLib.Zip.Compression.Streams.DeflaterOutputStream zstream = new ICSharpCode.SharpZipLib.Zip.Compression.Streams.DeflaterOutputStream(astream, inf, 131072);
                try
                {
                    IntSaveToStream(zstream, streamVersion);
                }
                finally
                {
                    zstream.Finish();
                }
#else
				throw new Exception("REPMAN_ZLIB not defined. ZLib compression not supported");
#endif

            }
            else
                IntSaveToStream(astream, streamVersion);
        }
        private void IntSaveToStream(Stream astream, StreamVersion version)
        {
            // Write header
            string astring = "<?xml version=\"1.0\" standalone=\"no\"?>";
            StreamUtil.SWriteLine(astream, astring);
            astring = "<!DOCTYPE REPORT_MANAGER_2>";
            StreamUtil.SWriteLine(astream, astring);
            // Write XML Report properties
            astring = "<REPORT>";
            StreamUtil.SWriteLine(astream, astring);
            WriteReportPropsXML(areport, astream, version);



            foreach (DatabaseInfo dbinfo in areport.DatabaseInfo)
            {
                astring = "<DATABASEINFO>";
                StreamUtil.SWriteLine(astream, astring);
                WriteDatabaseInfoXML(dbinfo, astream, version);
                astring = "</DATABASEINFO>";
                StreamUtil.SWriteLine(astream, astring);
            }
            // Write datainfo list
            foreach (DataInfo dinfo in areport.DataInfo)
            {
                astring = "<DATAINFO>";
                StreamUtil.SWriteLine(astream, astring);
                WriteDataInfoXML(dinfo, astream, version);
                astring = "</DATAINFO>";
                StreamUtil.SWriteLine(astream, astring);
            }
            // Write parameter list
            foreach (Param aparam in areport.Params)
            {
                astring = "<PARAMETER>";
                StreamUtil.SWriteLine(astream, astring);
                WriteParamXML(aparam, astream, version);
                astring = "</PARAMETER>";
                StreamUtil.SWriteLine(astream, astring);
            }
            // Write subreports
            foreach (SubReport asubrep in areport.SubReports)
            {
                astring = "<SUBREPORT>";
                StreamUtil.SWriteLine(astream, astring);
                WriteSubReportXML(asubrep, astream);
                foreach (Section asection in asubrep.Sections)
                {
                    WriteSectionXML(asection, astream, version);
                }
                astring = "</SUBREPORT>";
                StreamUtil.SWriteLine(astream, astring);
            }
            // Write Embedded files
            foreach (EmbeddedFile efile in areport.EmbeddedFiles)
            {
                astring = "<EMBEDDEDFILE>";
                StreamUtil.SWriteLine(astream, astring);
                WritePropertyS("FILENAME", efile.FileName, astream);
                WritePropertyS("MIMETYPE", efile.MimeType, astream);
                WritePropertyS("DESCRIPTION", efile.Description, astream);
                WritePropertyS("CREATIONDATE", efile.CreationDate, astream);
                WritePropertyS("MODIFICATIONDATE", efile.ModificationDate, astream);
                WritePropertyI("RELATIONSHIP", (int)efile.AFRelationShip, astream);
                // A file without contents (made by code) is written empty
                if (efile.Stream == null)
                    WritePropertyB("STREAM", new MemoryStream(), astream);
                else
                {
                    efile.Stream.Seek(0, SeekOrigin.Begin);
                    WritePropertyB("STREAM", efile.Stream, astream);
                }
                astring = "</EMBEDDEDFILE>";
                StreamUtil.SWriteLine(astream, astring);
            }
            astring = "</REPORT>";
            StreamUtil.SWriteLine(astream, astring);
        }
        /// <summary>
        /// Write undo cue in json format as binary embedded in xml
        /// </summary>
        /// <param name="astream"></param>
        /// <param name="undoCue"></param>
        private void WriteUndoCue(Stream astream, UndoCue undoCue)
        {
            string jsonCue = Newtonsoft.Json.JsonConvert.SerializeObject(undoCue);
            byte[] bytes = UTF8Encoding.UTF8.GetBytes(jsonCue);
            using (new MemoryStream(bytes))
            {
                WritePropertyB("BINCUE", new MemoryStream(bytes), astream);
            }
        }

        /// <summary>
        /// Save the report template to a file, in xml report template format
        /// </summary>
        /// <param name="afilename">The name of the file to save to.</param>
        /// <param name="version">The version of the stream format to write.</param>
        public void SaveToFile(string afilename, StreamVersion version)
        {
            FileStream astream = new FileStream(afilename, System.IO.FileMode.Create,
                System.IO.FileAccess.Write);
            try
            {
                SaveToStream(astream, version);
            }
            finally
            {
                astream.Close();
            }
        }
    }
    /// <summary>
    /// Identifies the version of the report stream/serialization format, selecting between
    /// the legacy layout (V1) and the current format (V2) when saving a report.
    /// </summary>
    public enum StreamVersion
    {
        /// <summary>
        /// Legacy stream format (V1).
        /// </summary>
        V1,
        /// <summary>
        /// Current stream format (V2).
        /// </summary>
        V2
    };

}