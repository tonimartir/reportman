using System.Data;
using System.Globalization;
using Reportman.Drawing;
using Reportman.Reporting;

// THE INDEX FIELDS AND THE SUMS OF THE UNIONS OF DATASETS (22-12-2026).
//
// - The index fields (MyBaseIndexFields) take "FIELD DESC" and "FIELD ASC", the sort of a DataView:
//   until November the text went to the DataView as it was, and since the unions are built as the
//   Delphi engine builds them it was looked for as the name of a column and failed. Order, grouped
//   union, parallel union and master/detail.
// - A grouped union adds the values of the rows with the same index fields: numbers and times are
//   added, texts joined, a date moves by a number of days. Two dates, two images or two identifiers
//   have no sum: the first value stays (two dates failed with an invalid cast).
//
// The TypeScript engine has the same checks (reportman-engine, test/union.test.ts) and Delphi those
// of the sums (tests/union_test of the Delphi repository).

namespace UnionTest
{
    static class Program
    {
        static int failures;

        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) Console.WriteLine("[PASS] " + name);
            else { Console.WriteLine("[FAIL] " + name + (detail.Length > 0 ? " -> " + detail : "")); failures++; }
        }

        // The result of an action as text, or its error
        static string Try(Func<string> action)
        {
            try { return action(); }
            catch (Exception e) { return "ERROR " + e.GetType().Name + ": " + e.Message; }
        }

        static void CheckText(string name, string expected, Func<string> action)
        {
            string value = Try(action);
            Check(value == expected, name, value + ", expected " + expected);
        }

        static void CheckError(string name, string part, Func<string> action)
        {
            string value = Try(action);
            Check(value.StartsWith("ERROR ") && value.Contains(part), name, value + ", expected an error with " + part);
        }

        static DataTable Table(string columns, params object[][] rows)
        {
            DataTable table = new DataTable();
            foreach (string column in columns.Split(','))
            {
                string[] parts = column.Split(':');
                Type type = parts[1] == "bytes" ? typeof(byte[]) : Type.GetType("System." + parts[1], true);
                table.Columns.Add(parts[0], type);
            }
            foreach (object[] row in rows)
                table.Rows.Add(row);
            return table;
        }

        static object[] Row(params object[] values) { return values; }

        static string Text(object value)
        {
            if (value == null || value == DBNull.Value) return "null";
            if (value is DateTime date) return date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (value is byte[] bytes) return Convert.ToHexString(bytes);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        class Memory
        {
            public readonly Report Report = new Report();
            public Memory()
            {
                DatabaseInfo database = new DatabaseInfo { Alias = "MEM", Driver = DriverType.Mybase, Report = Report };
                Report.DatabaseInfo.Add(database);
            }

            public DataInfo Add(string alias, DataTable table = null)
            {
                DataInfo info = new DataInfo { Alias = alias, DatabaseAlias = "MEM", Report = Report };
                if (table != null)
                    info.DataViewOverride = new DataView(table);
                Report.DataInfo.Add(info);
                return info;
            }

            public DataInfo Union(string index, params DataTable[] tables)
            {
                for (int i = 0; i < tables.Length; i++)
                    Add("T" + (i + 1), tables[i]);
                DataInfo union = Add("ALL");
                union.MyBaseIndexFields = index;
                for (int i = 0; i < tables.Length; i++)
                    union.DataUnions.Add("T" + (i + 1));
                return union;
            }
        }

        // The rows from the current one, as "1,a 2,b"
        static string Rows(DataInfo info)
        {
            List<string> rows = new List<string>();
            while (!info.Data.Eof)
            {
                rows.Add(string.Join(",", info.Data.CurrentRow.ItemArray.Select(Text)));
                info.Data.Next();
            }
            return string.Join(" ", rows);
        }

        static string Open(DataInfo info)
        {
            info.Connect();
            return Rows(info);
        }

        static DataTable Numbers1() { return Table("K:Int32,V:String", Row(1, "a"), Row(3, "b"), Row(2, "c"), Row(3, "d")); }
        static DataTable Numbers2() { return Table("K:Int32,V:String", Row(2, "e"), Row(4, "f")); }

        static void Order()
        {
            CheckText("Order K", "1,a 2,c 2,e 3,b 3,d 4,f", () => Open(new Memory().Union("K", Numbers1(), Numbers2())));
            CheckText("Order K DESC", "4,f 3,b 3,d 2,c 2,e 1,a", () => Open(new Memory().Union("K DESC", Numbers1(), Numbers2())));
            CheckText("Order k desc, with spaces", "4,f 3,b 3,d 2,c 2,e 1,a", () => Open(new Memory().Union(" k  desc ", Numbers1(), Numbers2())));
            CheckText("Order K ASC", "1,a 2,c 2,e 3,b 3,d 4,f", () => Open(new Memory().Union("K ASC", Numbers1(), Numbers2())));
            CheckText("Order K;V DESC", "1,a 2,e 2,c 3,d 3,b 4,f", () => Open(new Memory().Union("K;V DESC", Numbers1(), Numbers2())));
            CheckText("Order K DESC;V DESC", "4,f 3,d 3,b 2,e 2,c 1,a", () => Open(new Memory().Union("K DESC;V DESC", Numbers1(), Numbers2())));
            CheckText("Order V DESC;K", "6,b 5,B 4,a null,null", () => Open(new Memory().Union("V DESC;K DESC",
                Table("K:Int32,V:String", Row(null, null), Row(4, "a"), Row(5, "B"), Row(6, "b")))));
            // The names of the columns go first
            CheckText("A column named TOTAL DESC", "1,9 2,5", () => Open(new Memory().Union("TOTAL DESC",
                Table("TOTAL DESC:Int32,TOTAL:Int32", Row(2, 5), Row(1, 9)))));
            CheckText("A column named TOTAL DESC, descending", "2,5 1,9", () => Open(new Memory().Union("TOTAL DESC DESC",
                Table("TOTAL DESC:Int32,TOTAL:Int32", Row(1, 9), Row(2, 5)))));
            CheckText("A column named UNIT PRICE", "1 2", () => Open(new Memory().Union("UNIT PRICE",
                Table("UNIT PRICE:Int32", Row(2), Row(1)))));
            CheckError("An unknown field", "'NONE'", () => Open(new Memory().Union("NONE DESC", Numbers1())));
        }

        static void GroupedOrder()
        {
            DataTable first = Table("K:Int32,N:Int32", Row(1, 10), Row(2, 20));
            DataTable second = Table("K:Int32,N:Int32", Row(2, 5), Row(3, 7));
            CheckText("Grouped, K", "1,10 2,25 3,7", () =>
            {
                DataInfo union = new Memory().Union("K", first, second);
                union.GroupUnion = true;
                return Open(union);
            });
            CheckText("Grouped, K DESC", "3,7 2,25 1,10", () =>
            {
                DataInfo union = new Memory().Union("K DESC", first, second);
                union.GroupUnion = true;
                return Open(union);
            });
            // The rows of the first dataset go in the order of the index
            CheckText("Parallel, K DESC", "2,20,1,2,5 1,10,1,3,7", () =>
            {
                DataInfo union = new Memory().Union("K DESC", first, second);
                union.ParallelUnion = true;
                return Open(union);
            });
            CheckText("Parallel with common fields, K DESC", "3,null,1,7 2,20,1,5 1,10,0,null", () =>
            {
                Memory memory = new Memory();
                DataInfo union = memory.Union("K DESC", first, second);
                union.ParallelUnion = true;
                union.DataUnions.Clear();
                union.DataUnions.Add("T1-K");
                union.DataUnions.Add("T2-K");
                return Open(union);
            });
        }

        // The rows of the detail for each row of the master: "1: ... | 2: ..."
        static string Details(DataInfo master, DataInfo detail)
        {
            detail.Connect();
            List<string> result = new List<string>();
            while (!master.Data.Eof)
            {
                result.Add(Text(master.Data.CurrentRow[0]) + ": " + Rows(detail));
                master.Data.Next();
            }
            return string.Join(" | ", result);
        }

        static void MasterDetail()
        {
            const string expected = "2: 2,c 2,e | 3: 3,b 3,d | 9:  | 1: 1,a";
            foreach (string index in new string[] { "K", "K DESC", "k asc" })
            {
                CheckText("Detail of a union, " + index, expected, () =>
                {
                    Memory memory = new Memory();
                    DataInfo master = memory.Add("MASTER", Table("ID:Int32", Row(2), Row(3), Row(9), Row(1)));
                    DataInfo detail = memory.Union(index, Numbers1(), Numbers2());
                    detail.DataSource = "MASTER";
                    detail.MyBaseMasterFields = "ID";
                    return Details(master, detail);
                });
            }
            CheckText("Detail of a union, K DESC;V DESC", "2: 2,e 2,c | 3: 3,d 3,b", () =>
            {
                Memory memory = new Memory();
                DataInfo master = memory.Add("MASTER", Table("ID:Int32", Row(2), Row(3)));
                DataInfo detail = memory.Union("K DESC;V DESC", Numbers1(), Numbers2());
                detail.DataSource = "MASTER";
                detail.MyBaseMasterFields = "ID";
                return Details(master, detail);
            });
            CheckText("Detail by two fields, K DESC;V", "2: 2,c | 3: 3,d", () =>
            {
                Memory memory = new Memory();
                DataInfo master = memory.Add("MASTER", Table("ID:Int32,NAME:String", Row(2, "c"), Row(3, "d")));
                DataInfo detail = memory.Union("K DESC;V", Numbers1(), Numbers2());
                detail.DataSource = "MASTER";
                detail.MyBaseMasterFields = "ID;NAME";
                return Details(master, detail);
            });
            foreach (string sort in new string[] { "", "K DESC" })
            {
                CheckText("Detail of a view of the host sorted by '" + sort + "', K DESC", "2: 2,c | 3: 3,b 3,d", () =>
                {
                    Memory memory = new Memory();
                    DataInfo master = memory.Add("MASTER", Table("ID:Int32", Row(2), Row(3)));
                    DataInfo detail = memory.Add("DETAIL", Numbers1());
                    detail.DataViewOverride.Sort = sort;
                    detail.DataSource = "MASTER";
                    detail.MyBaseMasterFields = "ID";
                    detail.MyBaseIndexFields = "K DESC";
                    return Details(master, detail);
                });
            }
        }

        // The sum of two values of a grouped union whose column has this type
        static string Sum(string type, object a, object b, string type2 = null)
        {
            DataInfo union = new Memory().Union("K", Table("K:Int32,V:" + type, Row(1, a)),
                Table("K:Int32,V:" + (type2 ?? type), Row(1, b)));
            union.GroupUnion = true;
            return Open(union).Substring(2);
        }

        static void Sums()
        {
            CheckText("Sum of integers", "5", () => Sum("Int32", 2, 3));
            CheckText("Sum of decimals", "5.75", () => Sum("Decimal", 2.5m, 3.25m));
            CheckText("Sum of doubles", "5.75", () => Sum("Double", 2.5, 3.25));
            CheckText("Sum of texts", "ab", () => Sum("String", "a", "b"));
            CheckText("Sum with a null", "3", () => Sum("Int32", null, 3));
            CheckText("Sum with a second null", "2", () => Sum("Int32", 2, null));
            CheckText("Sum of booleans", "True", () => Sum("Boolean", true, true));

            DateTime day = new DateTime(2026, 1, 10);
            CheckText("A date and a number of days", "2026-01-13 00:00:00", () => Sum("DateTime", day, 3, "Int32"));
            CheckText("Two dates", "2026-01-10 00:00:00", () => Sum("DateTime", day, new DateTime(2026, 2, 20)));
            CheckText("Two dates with time", "2026-01-10 08:30:00", () => Sum("DateTime", day.AddHours(8.5), day.AddHours(2)));
            CheckText("Two times", "10:15:00", () => Sum("TimeSpan", new TimeSpan(8, 0, 0), new TimeSpan(2, 15, 0)));
            CheckText("Two times of more than a day", "1.02:00:00", () => Sum("TimeSpan", new TimeSpan(20, 0, 0), new TimeSpan(6, 0, 0)));
            // The time columns of a MyBase file (30/12/1899) and those of a DateTime without a date
            DateTime ole = new DateTime(1899, 12, 30);
            CheckText("Two times of a MyBase file", "1899-12-30 10:15:00", () => Sum("DateTime", ole.AddHours(8), ole.AddHours(2.25)));
            CheckText("Two times without a date", "0001-01-01 10:15:00", () => Sum("DateTime", DateTime.MinValue.AddHours(8), DateTime.MinValue.AddHours(2.25)));
            CheckText("A date and a time", "2026-01-10 02:00:00", () => Sum("DateTime", day, ole.AddHours(2)));
            CheckText("Two times of a MyBase file, of more than a day", "1899-12-30 02:00:00", () => Sum("DateTime", ole.AddHours(20), ole.AddHours(6)));
            CheckText("A time and a date", "2026-01-10 02:00:00", () => Sum("DateTime", ole.AddHours(2), day));
            CheckText("An empty date of Delphi and a date", "2026-01-10 00:00:00", () => Sum("DateTime", ole, day));
            CheckText("Two times of Npgsql", "10:15", () => Sum("TimeOnly", new TimeOnly(8, 0), new TimeOnly(2, 15)));
            CheckText("Two dates of Npgsql", "01/10/2026", () => Sum("DateOnly", new DateOnly(2026, 1, 10), new DateOnly(2026, 2, 20)));
            CheckText("Two images", "0102", () => Sum("bytes", new byte[] { 1, 2 }, new byte[] { 3 }));
            CheckText("Two identifiers", "11111111-1111-1111-1111-111111111111", () => Sum("Guid",
                new Guid("11111111-1111-1111-1111-111111111111"), new Guid("22222222-2222-2222-2222-222222222222")));
        }

        static int Main()
        {
            CultureInfo.CurrentCulture = new CultureInfo("es-ES");
            Order();
            GroupedOrder();
            MasterDetail();
            Sums();
            Console.WriteLine(failures == 0 ? "ALL OK" : failures + " FAILED");
            return failures == 0 ? 0 : 1;
        }
    }
}
