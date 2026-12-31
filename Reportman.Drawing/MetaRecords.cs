using System;
using System.IO;

namespace Reportman.Drawing
{
    /// <summary>
    /// The records of the objects of a page of a metafile. Every engine writes the ones it has in
    /// memory, and they are not the same (31-12-2026):
    /// <list type="bullet">
    /// <item>66 bytes, without annotations: Delphi before 2025, and this engine (versions 2.4 and 3.0)</item>
    /// <item>74 bytes, with annotations: Delphi in 2025 (version 3.0), and this engine (4.0 and 4.1)</item>
    /// <item>75 bytes, and with the HTML flag at the end: Delphi since 2026 (versions 3.0 and 4.1)</item>
    /// </list>
    /// In a text, Delphi writes the alignment in four bytes and this engine in two, so what is after it is
    /// two bytes further. The mark of the page, that was zero and nobody looked at, says now how they are
    /// written; without it (a metafile of an older version) it is found out from the version and from the
    /// records themselves, as rpmetafile.pas and rpmf.ts do.
    /// </summary>
    internal sealed class MetaRecords
    {
        private const int MARK_RECORDS = 0x524D0000;
        private const int MARK_WIDE = 0x0100;
        private const int MAX_POOL_SIZE = 0x4000000;
        private const int MAX_TWIPS = 2000000;
        /// <summary>The bytes of a record of the Delphi engine since 2026.</summary>
        public const int RECORD_SIZE_DELPHI = 75;

        /// <summary>The bytes of each record.</summary>
        public int Size { get; private set; }
        /// <summary>Whether the alignment of a text takes four bytes, as Delphi writes it.</summary>
        public bool Wide { get; private set; }
        /// <summary>The version of the layout of the records, 3 without annotations or 4 with them.</summary>
        public int Version { get { return Size == MetaObject.RECORD_SIZE_3 ? 3 : 4; } }
        /// <summary>The records, one after another.</summary>
        public byte[] Data { get; private set; }

        /// <summary>The mark of a page written by this engine.</summary>
        /// <param name="version">The version of the layout, 3 or 4.</param>
        /// <returns>The mark.</returns>
        public static int MarkOf(int version)
        {
            return MARK_RECORDS | MetaObject.GetRECORD_SIZE(version);
        }

        /// <summary>Reads the records of a page, whichever engine wrote them.</summary>
        /// <param name="source">The stream, at the first record.</param>
        /// <param name="mark">The mark of the page.</param>
        /// <param name="count">How many records there are.</param>
        /// <param name="version">The version of the metafile.</param>
        /// <returns>The records.</returns>
        public static MetaRecords Read(ReadAheadStream source, int mark, int count, MetaFile.MetaFileVersion version)
        {
            var result = new MetaRecords { Data = new byte[0], Size = MetaObject.RECORD_SIZE_3 };
            if (count == 0)
                return result;
            if ((mark & unchecked((int)0xFFFF0000)) == MARK_RECORDS)
            {
                result.Size = mark & 0xFF;
                result.Wide = (mark & MARK_WIDE) != 0;
                if (result.Size != MetaObject.RECORD_SIZE_3 && result.Size != MetaObject.RECORD_SIZE_4 && result.Size != RECORD_SIZE_DELPHI)
                    throw new Exception(Translator.TranslateStr(523));
            }
            else
                result.FindOut(source, count, version);
            result.ReadUntil(source, count * result.Size);
            if (result.Data.Length > count * result.Size)
            {
                byte[] records = new byte[count * result.Size];
                Array.Copy(result.Data, records, records.Length);
                source.GiveBack(result.Data, records.Length);
                result.Data = records;
            }
            return result;
        }

        private void FindOut(ReadAheadStream source, int count, MetaFile.MetaFileVersion version)
        {
            ReadUntil(source, count * MetaObject.RECORD_SIZE_3);
            if (version <= MetaFile.MetaFileVersion.MetaVersion2_4 ||
                (version == MetaFile.MetaFileVersion.MetaVersion3_0 && AreRecords(count, MetaObject.RECORD_SIZE_3)))
            {
                Size = MetaObject.RECORD_SIZE_3;
                Wide = version <= MetaFile.MetaFileVersion.MetaVersion2_4 && AreWideTexts(count);
                return;
            }
            Size = RECORD_SIZE_DELPHI;
            if (version == MetaFile.MetaFileVersion.MetaVersion4_0)
                Size = MetaObject.RECORD_SIZE_4;
            else if (count > 1)
            {
                if (!AreRecords(count, RECORD_SIZE_DELPHI) && AreRecords(count, MetaObject.RECORD_SIZE_4))
                    Size = MetaObject.RECORD_SIZE_4;
            }
            else
            {
                // A single record does not say where it ends, but the size of the pool is after it. With
                // records of 74 bytes this reads one more
                ReadUntil(source, RECORD_SIZE_DELPHI + 4);
                if (!IsPoolSize(RECORD_SIZE_DELPHI))
                    Size = MetaObject.RECORD_SIZE_4;
            }
            // Delphi writes the version 3.0, and this engine the 4.0 and the 4.1
            Wide = Size == RECORD_SIZE_DELPHI || version == MetaFile.MetaFileVersion.MetaVersion3_0;
        }

        private void ReadUntil(ReadAheadStream source, int total)
        {
            int have = Data.Length;
            if (total <= have)
                return;
            byte[] data = new byte[total];
            Array.Copy(Data, data, have);
            source.ReadExact(data, have, total - have);
            Data = data;
        }

        private int Int(int index)
        {
            return Data[index] | (Data[index + 1] << 8) | (Data[index + 2] << 16) | (Data[index + 3] << 24);
        }

        // Where the fields of its type begin in a record: after its place, its annotation and its type
        private static int Fields(int size)
        {
            return size == MetaObject.RECORD_SIZE_3 ? MetaObject.RECORD_OFFSET_3 : MetaObject.RECORD_OFFSET_4;
        }

        private bool IsKind(int index)
        {
            return (uint)Int(index) <= 255;
        }

        // Whether what is at a position can be a record of a size. What is not read yet does not count
        private bool IsRecord(int index, int size)
        {
            int fields = index + Fields(size);
            if (fields + 26 > Data.Length)
                return true;
            for (int i = 0; i < 4; i++)
                if (Math.Abs((long)Int(index + i * 4)) > MAX_TWIPS)
                    return false;
            switch ((MetaObjectType)Data[fields - 1])
            {
                case MetaObjectType.Text:
                    // The text and the names of its two fonts: a name is never empty
                    for (int i = 0; i < 3; i++)
                    {
                        int position = Int(fields + i * 8);
                        int length = Int(fields + i * 8 + 4);
                        if (position < 1 || length < 0 || position > MAX_POOL_SIZE || length > MAX_POOL_SIZE)
                            return false;
                        if (i == 2 && (length == 0 || length > 1000))
                            return false;
                    }
                    return Data[fields + 24] + Data[fields + 25] * 256 <= 1638;
                case MetaObjectType.Draw:
                    return IsKind(fields) && IsKind(fields + 4) && IsKind(fields + 12);
                case MetaObjectType.Image:
                    return IsKind(fields + 4);
                case MetaObjectType.Polygon:
                    return IsKind(fields) && IsKind(fields + 8);
                case MetaObjectType.Export:
                case MetaObjectType.Barcode:
                    return Int(fields) >= 0 && Int(fields + 4) >= 0;
                default:
                    return false;
            }
        }

        private bool AreRecords(int count, int size)
        {
            for (int i = 0; i < count; i++)
                if (!IsRecord(i * size, size))
                    return false;
            return true;
        }

        // Whether the pool of the strings can have the size at a position, after a single record
        private bool IsPoolSize(int index)
        {
            int size = Int(index);
            if (size < 0 || size > MAX_POOL_SIZE || (size & 1) != 0)
                return false;
            if ((MetaObjectType)Data[MetaObject.RECORD_OFFSET_4 - 1] == MetaObjectType.Text)
                for (int i = 0; i < 3; i++)
                    if ((Int(MetaObject.RECORD_OFFSET_4 + i * 8) + (long)Int(MetaObject.RECORD_OFFSET_4 + i * 8 + 4) - 1) * 2 > size)
                        return false;
            return true;
        }

        // Whether the texts of records of 66 bytes, all of them read, have the alignment in four bytes
        private bool AreWideTexts(int count)
        {
            // This engine keeps the name of the Linux font after the text, and Delphi the one of the Windows font
            for (int i = 0; i < count; i++)
            {
                int fields = i * MetaObject.RECORD_SIZE_3 + MetaObject.RECORD_OFFSET_3;
                if ((MetaObjectType)Data[fields - 1] != MetaObjectType.Text)
                    continue;
                int last = Int(fields) + Int(fields + 4);
                bool linuxFirst = Int(fields + 8) == last;
                bool windowsFirst = Int(fields + 16) == last;
                if (linuxFirst != windowsFirst)
                    return windowsFirst;
            }
            bool wide = false;
            for (int i = 0; i < count; i++)
            {
                int fields = i * MetaObject.RECORD_SIZE_3 + MetaObject.RECORD_OFFSET_3;
                if ((MetaObjectType)Data[fields - 1] != MetaObjectType.Text)
                    continue;
                // The high part of the alignment is always zero: here this engine has the word wrap and
                // right to left. Then the word wrap, or the print step of this engine
                if (Data[fields + 44] != 0 || Data[fields + 45] != 0 || Data[fields + 46] > 1)
                    return false;
                // The print step of Delphi, a byte this engine did not use
                if (Data[fields + 48] != 0)
                    wide = true;
            }
            // Only the word wrap of Delphi, or a print step of 20 characters per inch: what this engine
            // wrote, if nothing says another thing
            return wide;
        }
    }

    /// <summary>
    /// A stream that can be given back what was read of more, to read it again: the ones a metafile comes
    /// from (compressed, or from a server) do not go back.
    /// </summary>
    internal sealed class ReadAheadStream
    {
        private readonly Stream source;
        private byte[] ahead = new byte[0];

        public ReadAheadStream(Stream source)
        {
            this.source = source;
        }

        /// <summary>Gives back the end of a buffer, from a position.</summary>
        /// <param name="buffer">What was read.</param>
        /// <param name="index">The first byte that was not needed.</param>
        public void GiveBack(byte[] buffer, int index)
        {
            byte[] all = new byte[buffer.Length - index + ahead.Length];
            Array.Copy(buffer, index, all, 0, buffer.Length - index);
            Array.Copy(ahead, 0, all, buffer.Length - index, ahead.Length);
            ahead = all;
        }

        /// <summary>Reads exactly a number of bytes, or fails as a page that is cut.</summary>
        /// <param name="buffer">Where to leave them.</param>
        /// <param name="index">The position of the first one.</param>
        /// <param name="count">How many.</param>
        public void ReadExact(byte[] buffer, int index, int count)
        {
            int taken = Math.Min(count, ahead.Length);
            if (taken > 0)
            {
                Array.Copy(ahead, 0, buffer, index, taken);
                byte[] rest = new byte[ahead.Length - taken];
                Array.Copy(ahead, taken, rest, 0, rest.Length);
                ahead = rest;
            }
            while (taken < count)
            {
                int read = source.Read(buffer, index + taken, count - taken);
                if (read <= 0)
                    throw new Exception(Translator.TranslateStr(522));
                taken += read;
            }
        }
    }
}
