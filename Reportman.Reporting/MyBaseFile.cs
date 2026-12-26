#region Copyright
/*
 *  Report Manager:  Database Reporting tool for .Net and Mono
 *
 *     This Source Code Form is subject to the terms of the Mozilla
 *     Public License, v. 2.0. If a copy of the MPL was not distributed
 *     with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
 *
 *  Copyright (c) 1994 - 2026 Toni Martir (toni@reportman.es)
 *  All Rights Reserved.
*/
#endregion

using Reportman.Drawing;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;

namespace Reportman.Reporting
{
    /// <summary>
    /// Reads the files of a dataset of the MyBase connection as the Delphi engine does: the XML of a
    /// TClientDataSet (DATAPACKET 2.0, rpfdmidas.inc) and text files, with a definition of their fields
    /// or with separated values (rpdatatext.pas).
    /// </summary>
    internal static class MyBaseFile
    {
        /// <summary>
        /// The rows of a file.
        /// </summary>
        /// <param name="alias">The alias of the dataset, for the errors</param>
        /// <param name="basePath">The path of the connection, written before the names of the files</param>
        /// <param name="fileName">MyBaseFilename of the dataset</param>
        /// <param name="fieldsFile">MyBaseFields of the dataset: the definition of the fields of a text
        /// file, "," for separated values, or empty for an XML file</param>
        /// <param name="reportFolder">The folder of the report, where a relative file is also looked for</param>
        public static DataTable Load(string alias, string basePath, string fileName, string fieldsFile, string reportFolder)
        {
            Evaluator.CheckDatasetFile(alias);
            if (fieldsFile.Length > 0)
            {
                string textFile = Find(alias, basePath + fileName, reportFolder, false);
                string definition = basePath + fieldsFile;
                if (definition.StartsWith(",", StringComparison.Ordinal))
                    return LoadSeparated(textFile);
                return LoadText(Find(alias, definition, reportFolder, false), textFile);
            }
            string xmlFile = Find(alias, basePath + fileName, reportFolder, true);
            return LoadXml(alias, xmlFile);
        }

        // The file as it is written, or in the folder of the report. A binary file of Windows (.cds) is
        // replaced by the XML with its name, as the FPC engine does
        private static string Find(string alias, string fileName, string reportFolder, bool xml)
        {
            string name = fileName;
            if (Path.DirectorySeparatorChar == '/')
                name = name.Replace('\\', '/');
            List<string> candidates = new List<string>();
            bool binary = string.Equals(Path.GetExtension(name), ".cds", StringComparison.OrdinalIgnoreCase);
            string xmlName = Path.ChangeExtension(name, ".xml");
            if (xml && binary)
                candidates.Add(xmlName);
            candidates.Add(name);
            if (xml && !binary)
                candidates.Add(xmlName);
            if (!string.IsNullOrEmpty(reportFolder) && !Path.IsPathRooted(name))
            {
                int count = candidates.Count;
                for (int i = 0; i < count; i++)
                    candidates.Add(Path.Combine(reportFolder, candidates[i]));
            }
            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            throw new NamedException("The file " + Path.GetFullPath(name) + " of the dataset " + alias + " was not found", alias);
        }

        // ---------- text files ------------------------------------------------------------------------

        private class TextField
        {
            public string Name;
            public int Begin;
            public int Size;
            public bool Trim;
            public int DataType;
            public int BeginPrecision;
            public int Precision;
            public int YearPos, YearSize, MonthPos, MonthSize, DayPos, DaySize;
            public int HourPos, HourSize, MinPos, MinSize, SecPos, SecSize;
        }

        // TFieldType of Delphi, the numbers saved in the definition of the fields
        private const int FtString = 1;
        private const int FtInteger = 3;
        private const int FtBoolean = 5;
        private const int FtCurrency = 7;
        private const int FtDate = 9;
        private const int FtTime = 10;
        private const int FtDateTime = 11;
        private const int FtMemo = 16;

        private static int IniInteger(DbxIniDocument ini, string section, string key, int defaultValue)
        {
            int result;
            if (int.TryParse(ini.GetValue(section, key, "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
                return result;
            return defaultValue;
        }

        private static Type TextType(int dataType)
        {
            switch (dataType)
            {
                case FtInteger:
                    return typeof(int);
                case FtBoolean:
                    return typeof(bool);
                case FtCurrency:
                    return typeof(decimal);
                case FtDate:
                case FtTime:
                case FtDateTime:
                    return typeof(DateTime);
                default:
                    return typeof(string);
            }
        }

        private static DataTable LoadText(string definitionFile, string textFile)
        {
            DbxIniDocument ini = DbxIniDocument.Load(definitionFile);
            char separator = (char)IniInteger(ini, "RECORDCONFIG", "RECORDSEPARATOR", 10);
            char ignored = (char)IniInteger(ini, "RECORDCONFIG", "IGNORERECORDSEPARATOR", 13);
            int count = Math.Max(1, IniInteger(ini, "RECORDCONFIG", "FIELDCOUNT", 1));
            DataTable table = new DataTable();
            table.Columns.Add("LNUMBER", typeof(int));
            List<TextField> fields = new List<TextField>();
            for (int i = 1; i <= count; i++)
            {
                string section = "FIELD" + i.ToString(CultureInfo.InvariantCulture);
                TextField field = new TextField();
                field.Name = ini.GetValue(section, "FIELDNAME", section);
                field.Begin = IniInteger(ini, section, "BEGINPOSITION", 1);
                field.Size = IniInteger(ini, section, "SIZE", 0);
                field.Trim = IniInteger(ini, section, "TRIM", 1) != 0;
                field.DataType = IniInteger(ini, section, "DATATYPE", FtMemo);
                field.BeginPrecision = IniInteger(ini, section, "BEGINPRECISION", 0);
                field.Precision = IniInteger(ini, section, "PRECISION", 0);
                field.YearPos = IniInteger(ini, section, "YEARPOS", 0);
                field.YearSize = IniInteger(ini, section, "YEARSIZE", 0);
                field.MonthPos = IniInteger(ini, section, "MONTHPOS", 0);
                field.MonthSize = IniInteger(ini, section, "MONTHSIZE", 0);
                field.DayPos = IniInteger(ini, section, "DAYPOS", 0);
                field.DaySize = IniInteger(ini, section, "DAYSIZE", 0);
                field.HourPos = IniInteger(ini, section, "HOURPOS", 0);
                field.HourSize = IniInteger(ini, section, "HOURSIZE", 0);
                field.MinPos = IniInteger(ini, section, "MINPOS", 0);
                field.MinSize = IniInteger(ini, section, "MINSIZE", 0);
                field.SecPos = IniInteger(ini, section, "SECPOS", 0);
                field.SecSize = IniInteger(ini, section, "SECSIZE", 0);
                fields.Add(field);
                table.Columns.Add(field.Name, TextType(field.DataType));
            }
            int number = 0;
            foreach (string line in ReadLines(textFile, separator, ignored))
            {
                if (line.Length == 0)
                    continue;
                number++;
                DataRow row = table.NewRow();
                row[0] = number;
                for (int i = 0; i < fields.Count; i++)
                    row[i + 1] = TextValue(fields[i], line);
                table.Rows.Add(row);
            }
            return table;
        }

        // Copy of Delphi: the position starts at 1, and what is out of the text is ignored
        private static string Copy(string text, int begin, int size)
        {
            if (begin < 1)
                begin = 1;
            if (begin > text.Length || size <= 0)
                return "";
            return text.Substring(begin - 1, Math.Min(size, text.Length - begin + 1));
        }

        private static int CopyInteger(string text, int begin, int size)
        {
            return int.Parse(Copy(text, begin, size), NumberStyles.Integer, CultureInfo.InvariantCulture);
        }

        private static object TextValue(TextField field, string line)
        {
            switch (field.DataType)
            {
                case FtDate:
                case FtTime:
                case FtDateTime:
                    try
                    {
                        // The day zero of Delphi, for the hours without a date
                        DateTime value = new DateTime(1899, 12, 30);
                        if (field.DataType != FtTime)
                            value = new DateTime(CopyInteger(line, field.YearPos, field.YearSize),
                                CopyInteger(line, field.MonthPos, field.MonthSize), CopyInteger(line, field.DayPos, field.DaySize));
                        if (field.DataType != FtDate)
                            value = value.Add(new TimeSpan(CopyInteger(line, field.HourPos, field.HourSize),
                                CopyInteger(line, field.MinPos, field.MinSize), CopyInteger(line, field.SecPos, field.SecSize)));
                        return value;
                    }
                    catch (FormatException)
                    {
                        return DBNull.Value;
                    }
                    catch (OverflowException)
                    {
                        return DBNull.Value;
                    }
                    catch (ArgumentException)
                    {
                        return DBNull.Value;
                    }
            }
            string text = Copy(line, field.Begin, field.Size == 0 ? line.Length : field.Size);
            if (field.Trim)
                text = text.Trim();
            if (text.Length == 0)
                return DBNull.Value;
            switch (field.DataType)
            {
                case FtInteger:
                    return int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case FtBoolean:
                    bool result;
                    if (bool.TryParse(text, out result))
                        return result;
                    return double.Parse(text, NumberStyles.Float, CultureInfo.CurrentCulture) != 0;
                case FtCurrency:
                    decimal amount = decimal.Parse(text, NumberStyles.Number, CultureInfo.CurrentCulture);
                    if (field.BeginPrecision > 0 && field.Precision > 0)
                    {
                        string decimals = Copy(line, field.BeginPrecision, field.Precision).Trim();
                        if (decimals.Length > 0)
                            amount = amount + decimal.Parse("0." + decimals, NumberStyles.Number, CultureInfo.InvariantCulture);
                    }
                    return amount;
                case FtString:
                case FtMemo:
                    return text;
                default:
                    // The Delphi engine does not read the other types
                    return DBNull.Value;
            }
        }

        // Each byte is a character (Latin-1), as the Delphi engine reads them
        private static List<string> ReadLines(string fileName, char separator, char ignored)
        {
            string text = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(fileName));
            List<string> lines = new List<string>();
            StringBuilder line = new StringBuilder();
            int position = 0;
            while (position < text.Length)
            {
                char current = text[position];
                position++;
                if (current != separator)
                {
                    line.Append(current);
                    if (position < text.Length)
                        continue;
                }
                lines.Add(line.ToString());
                line.Length = 0;
                while (position < text.Length)
                {
                    current = text[position];
                    position++;
                    if (current != ignored)
                    {
                        line.Append(current);
                        break;
                    }
                }
            }
            return lines;
        }

        private static DataTable LoadSeparated(string textFile)
        {
            DataTable table = new DataTable();
            table.Columns.Add("LNUMBER", typeof(int));
            bool first = true;
            int number = 0;
            foreach (string line in ReadLines(textFile, '\n', '\r'))
            {
                List<string> values = SeparatedValues(line);
                if (first)
                {
                    for (int i = 0; i < values.Count; i++)
                        table.Columns.Add("FIELD" + (i + 1).ToString(CultureInfo.InvariantCulture), typeof(string));
                    first = false;
                }
                number++;
                DataRow row = table.NewRow();
                row[0] = number;
                for (int i = 0; i < values.Count && i < table.Columns.Count - 1; i++)
                    row[i + 1] = values[i];
                table.Rows.Add(row);
            }
            return table;
        }

        // Values between quotes ("" is a quote), separated by commas
        private static List<string> SeparatedValues(string line)
        {
            List<string> values = new List<string>();
            int position = 0;
            while (position < line.Length)
            {
                StringBuilder value = new StringBuilder();
                while (position < line.Length)
                {
                    position++;
                    if (line[position - 1] == '"')
                        break;
                }
                if (!(position < line.Length && line[position] == '"'))
                {
                    while (position < line.Length)
                    {
                        char current = line[position];
                        position++;
                        if (current != '"')
                            value.Append(current);
                        else if (position < line.Length)
                        {
                            if (line[position] != '"')
                                break;
                            position++;
                            value.Append(current);
                        }
                    }
                }
                values.Add(value.ToString());
                while (position < line.Length)
                {
                    position++;
                    if (line[position - 1] == ',')
                        break;
                }
            }
            return values;
        }

        // ---------- XML of TClientDataSet -------------------------------------------------------------

        private class XmlField
        {
            public int Column;
            public string FieldType;
            public string SubType;
        }

        private static DataTable LoadXml(string alias, string fileName)
        {
            string xml = DecodeText(File.ReadAllBytes(fileName));
            int start = 0;
            while (start < xml.Length && xml[start] <= ' ')
                start++;
            if (start >= xml.Length || xml[start] != '<')
                throw new NamedException("The data file " + Path.GetFullPath(fileName) + " of the dataset " + alias
                    + " is in the binary format of Windows (MIDAS): save it as XML (TClientDataSet.SaveToFile with dfXML)", alias);
            int fieldsBegin = xml.IndexOf("<FIELDS>", StringComparison.Ordinal);
            int fieldsEnd = xml.IndexOf("</FIELDS>", StringComparison.Ordinal);
            if (xml.IndexOf("<DATAPACKET", StringComparison.Ordinal) < 0 || fieldsBegin < 0 || fieldsEnd <= fieldsBegin)
                throw new NamedException("The data file " + Path.GetFullPath(fileName) + " of the dataset " + alias
                    + " is not a MyBase file (DATAPACKET/FIELDS not found)", alias);
            DataTable table = new DataTable();
            Dictionary<string, XmlField> fields = new Dictionary<string, XmlField>(StringComparer.OrdinalIgnoreCase);
            int position = fieldsBegin + "<FIELDS>".Length;
            while (true)
            {
                Dictionary<string, string> attributes = NextTag(xml, "<FIELD", ref position, fieldsEnd);
                if (attributes == null)
                    break;
                string attributeName = Attribute(attributes, "attrname");
                if (attributeName.Length == 0)
                    continue;
                string fieldName = Attribute(attributes, "fieldname");
                if (fieldName.Length == 0)
                    fieldName = attributeName;
                XmlField field = new XmlField();
                field.FieldType = Attribute(attributes, "fieldtype").Trim().ToLowerInvariant();
                field.SubType = Attribute(attributes, "SUBTYPE").ToUpperInvariant();
                field.Column = table.Columns.Add(fieldName, XmlType(field)).Ordinal;
                fields[attributeName] = field;
            }
            int rowsBegin = xml.IndexOf("<ROWDATA", StringComparison.Ordinal);
            if (rowsBegin < 0)
                return table;
            int rowsEnd = xml.IndexOf("</ROWDATA>", StringComparison.Ordinal);
            if (rowsEnd < 0)
                rowsEnd = xml.Length;
            position = rowsBegin + "<ROWDATA".Length;
            while (true)
            {
                Dictionary<string, string> attributes = NextTag(xml, "<ROW", ref position, rowsEnd);
                if (attributes == null)
                    break;
                // The change log of TClientDataSet: the deleted records (2) and the original values of the
                // modified ones (1) are not data
                int state;
                if (int.TryParse(Attribute(attributes, "RowState"), NumberStyles.Integer, CultureInfo.InvariantCulture, out state)
                    && (state & 3) != 0)
                    continue;
                DataRow row = table.NewRow();
                foreach (KeyValuePair<string, string> attribute in attributes)
                {
                    XmlField field;
                    if (fields.TryGetValue(attribute.Key, out field))
                        row[field.Column] = XmlValue(field, attribute.Value);
                }
                table.Rows.Add(row);
            }
            return table;
        }

        private static string Attribute(Dictionary<string, string> attributes, string name)
        {
            string value;
            return attributes.TryGetValue(name, out value) ? value : "";
        }

        // The attributes of the next tag, null when there are no more before the end
        private static Dictionary<string, string> NextTag(string xml, string tag, ref int position, int end)
        {
            int begin = xml.IndexOf(tag, position, StringComparison.Ordinal);
            if (begin < 0 || begin >= end)
                return null;
            Dictionary<string, string> attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = begin + tag.Length;
            while (i < xml.Length)
            {
                while (i < xml.Length && xml[i] <= ' ')
                    i++;
                if (i >= xml.Length || xml[i] == '/' || xml[i] == '>')
                    break;
                int nameBegin = i;
                while (i < xml.Length && xml[i] > ' ' && xml[i] != '=' && xml[i] != '>')
                    i++;
                string name = xml.Substring(nameBegin, i - nameBegin);
                while (i < xml.Length && xml[i] != '=' && xml[i] != '>')
                    i++;
                if (i >= xml.Length || xml[i] == '>')
                    break;
                i++;
                while (i < xml.Length && xml[i] <= ' ')
                    i++;
                if (i >= xml.Length)
                    break;
                char quote = xml[i];
                i++;
                int valueEnd = xml.IndexOf(quote, i);
                if (valueEnd < 0)
                    valueEnd = xml.Length;
                attributes[name] = DecodeEntities(xml.Substring(i, valueEnd - i));
                i = Math.Min(valueEnd + 1, xml.Length);
            }
            position = Math.Min(i + 1, xml.Length);
            return attributes;
        }

        private static Type XmlType(XmlField field)
        {
            switch (field.FieldType)
            {
                case "i1":
                case "i2":
                    return typeof(short);
                case "i4":
                case "ui1":
                case "ui2":
                    return typeof(int);
                case "i8":
                case "ui4":
                    return typeof(long);
                case "r4":
                    return typeof(float);
                case "r8":
                    return field.SubType == "MONEY" ? typeof(decimal) : typeof(double);
                case "fixed":
                case "fixedfmt":
                    return typeof(decimal);
                case "boolean":
                    return typeof(bool);
                case "date":
                case "time":
                case "datetime":
                case "sqldatetime":
                    return typeof(DateTime);
                case "bin.hex":
                    if (field.SubType == "TEXT" || field.SubType == "WIDETEXT" || field.SubType == "TEXT.UNI")
                        return typeof(string);
                    return typeof(byte[]);
                default:
                    return typeof(string);
            }
        }

        private static object XmlValue(XmlField field, string value)
        {
            Type type = XmlType(field);
            if (type == typeof(string))
                return value;
            if (value.Length == 0)
                return DBNull.Value;
            switch (field.FieldType)
            {
                case "i1":
                case "i2":
                    return short.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case "i4":
                    return int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                // TClientDataSet writes the unsigned numbers with the sign of their bits
                case "ui1":
                    return (int)unchecked((byte)int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture));
                case "ui2":
                    return (int)unchecked((ushort)int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture));
                case "ui4":
                    return (long)unchecked((uint)long.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture));
                case "i8":
                    return long.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case "r4":
                    return float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
                case "r8":
                    if (type == typeof(decimal))
                        return decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
                    return double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
                case "fixed":
                case "fixedfmt":
                    return decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
                case "boolean":
                    return string.Equals(value, "TRUE", StringComparison.OrdinalIgnoreCase) || value == "1";
                case "date":
                    return XmlDate(value);
                case "time":
                    return new DateTime(1899, 12, 30).Add(XmlTime(value));
                case "datetime":
                case "sqldatetime":
                    int index = value.IndexOf('T');
                    if (index < 0)
                        return XmlDate(value);
                    return XmlDate(value.Substring(0, index)).Add(XmlTime(value.Substring(index + 1)));
                default:
                    return Convert.FromBase64String(value);
            }
        }

        // yyyymmdd
        private static DateTime XmlDate(string value)
        {
            return new DateTime(CopyInteger(value, 1, 4), CopyInteger(value, 5, 2), CopyInteger(value, 7, 2));
        }

        // hh:mm:ss and the milliseconds without a separator
        private static TimeSpan XmlTime(string value)
        {
            string[] parts = value.Split(':');
            int hours = int.Parse(parts[0], CultureInfo.InvariantCulture);
            int minutes = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
            int seconds = 0;
            int milliseconds = 0;
            if (parts.Length > 2)
            {
                seconds = CopyInteger(parts[2], 1, 2);
                if (parts[2].Length > 2)
                    milliseconds = CopyInteger(parts[2], 3, 3);
            }
            return new TimeSpan(0, hours, minutes, seconds, milliseconds);
        }

        // UTF-8, where a byte that is not of a UTF-8 character is a Latin-1 one (RpMidasUtf8Lenient of the
        // Delphi engine): many files say UTF-8 and have some ANSI characters
        private static string DecodeText(byte[] bytes)
        {
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            int i = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                i = 3;
            StringBuilder text = new StringBuilder(bytes.Length);
            while (i < bytes.Length)
            {
                byte current = bytes[i];
                int count = 0;
                int code = current;
                if ((current & 0xE0) == 0xC0)
                {
                    count = 1;
                    code = current & 0x1F;
                }
                else if ((current & 0xF0) == 0xE0)
                {
                    count = 2;
                    code = current & 0x0F;
                }
                else if ((current & 0xF8) == 0xF0)
                {
                    count = 3;
                    code = current & 0x07;
                }
                bool valid = count > 0;
                for (int j = 1; valid && j <= count; j++)
                {
                    if (i + j >= bytes.Length || (bytes[i + j] & 0xC0) != 0x80)
                        valid = false;
                    else
                        code = (code << 6) | (bytes[i + j] & 0x3F);
                }
                if (valid && (code < 0x80 || (code >= 0xD800 && code <= 0xDFFF) || code > 0x10FFFF))
                    valid = false;
                if (!valid)
                {
                    text.Append((char)current);
                    i++;
                }
                else
                {
                    text.Append(char.ConvertFromUtf32(code));
                    i += count + 1;
                }
            }
            return text.ToString();
        }

        private static string DecodeEntities(string text)
        {
            if (text.IndexOf('&') < 0)
                return text;
            StringBuilder result = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                int end = text[i] == '&' ? text.IndexOf(';', i) : -1;
                if (end < 0 || end - i > 12)
                {
                    result.Append(text[i]);
                    i++;
                    continue;
                }
                string entity = text.Substring(i + 1, end - i - 1);
                int code;
                if (entity == "amp")
                    result.Append('&');
                else if (entity == "lt")
                    result.Append('<');
                else if (entity == "gt")
                    result.Append('>');
                else if (entity == "quot")
                    result.Append('"');
                else if (entity == "apos")
                    result.Append('\'');
                else if (entity.Length > 2 && entity[0] == '#' && (entity[1] == 'x' || entity[1] == 'X')
                    && int.TryParse(entity.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                    AppendCode(result, code);
                else if (entity.Length > 1 && entity[0] == '#'
                    && int.TryParse(entity.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out code))
                    AppendCode(result, code);
                else
                    result.Append(text, i, end - i + 1);
                i = end + 1;
            }
            return result.ToString();
        }

        // TClientDataSet writes a character out of the BMP as its two UTF-16 halves, one entity each
        private static void AppendCode(StringBuilder result, int code)
        {
            if (code > 0xFFFF && code <= 0x10FFFF)
                result.Append(char.ConvertFromUtf32(code));
            else
                result.Append((char)code);
        }
    }
}
