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
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;

namespace Reportman.Reporting
{
    /// <summary>
    /// A dataset definition could represent a table inside a database or
    /// a sql query, in .Net version, it's always a Query. <see cref="DataInfo"/>
    /// </summary>
    public enum DatasetType
    {
        /// <summary>The DataInfo will open (execute) a query</summary>
        Query,
        /// <summary>The DataInfo will open a table inside a database</summary>
        Table
    };
    /// <summary>
    /// The DriverType is part of a report database information definition, indicating the technology to be used
    /// to connect to the database, in .Net version you can choose DotNet or DotNet2 depending on the version you 
    /// are using. <see cref="DatabaseInfo"/>
    /// </summary>
    public enum DriverType
    {
        /// <summary>Borland database driver optimized for using disconnected DataSets. Not available in .Net</summary>
        DBExpress = 0,
        /// <summary>In memory database driver, it can be used to read DataSets into memory for further processing</summary>
        /// <remarks>When used in .Net it's capable of reading DataSets</remarks>
        Mybase = 1,
        /// <summary>Borland Interbase Express database driver, can access also Firebird databases.
        /// Not available in .Net</summary>
        IBX = 2,
        /// <summary>Borland Database Engine database driver, can access Paradox,Dbase, and some SQL Databases in native mode.
        /// Not available in .Net</summary>
        BDE = 3,
        /// <summary>Borland Interface to Microsoft DAO, can access any OleDB (including Microsoft Jet) or ODBC databases.
        /// Not available in .Net</summary>
        ADO = 4,
        /// <summary>Database access objects to access Interbase or 4rd databases known as Interbase Objects.
        /// Not available in .Net</summary>
        IBO = 5,
        /// <summary>Opensource Database Objects to access multiple sql database technologies (zeoslib).
        /// Not available in .Net</summary>
        ZEOS = 6,
        /// <summary>Driver used to connect to databases in .Net 1.x, because no abstraction is provided in .Net 1.x, 
        /// you must select alse the driver (object instances) to be used. <see cref="DotNetDriverType"/>
        /// Available only in .Net 1.x, deprecated</summary>
        DotNet = 7,
        /// <summary>Driver used to connect to databases in .Net 2.x, it's used with ProviderFactory property inside
        /// DatabaseInfo to perform the connection<see cref="DatabaseInfo"/>
        /// Available only in .Net</summary>
        DotNet2 = 8,
        /// <summary>Driver used to connect to databases using Firedac Delphi/C++Buider drivers
        /// DatabaseInfo to perform the connection<see cref="DatabaseInfo"/>
        /// Not Available only in .Net</summary>
        Firedac = 9,
        /// <summary>Driver used to connect to databases via HTTP Agent API.
        /// Uses ApiKey or Bearer token authentication to execute SQL through a remote agent.
        /// Available in .Net</summary>
        HttpAgent = 10
    };
    /// <summary>
    /// The DotNetDriverType indicates the database provider to be used when you select DriverType.DotNet, that
    /// is .Net 1.x, in this versions of .Net there were no abstraction for Database access, so you must select
    /// and pre-link into your executable references to the database client library. 
    /// This type is not used in .Net 2.x because the functionality of database providers, 
    /// configured in machine.config or application.config<see cref="DatabaseInfo"/>
    /// </summary>
    public enum DotNetDriverType
    {
        /// <summary>OleDb .Net 1.x Data Provider</summary>
		OleDb,
        /// <summary>Odbc .Net 1.x Data Provider</summary>
        Odbc,
        /// <summary>Firebird for .Net 1.x Data Provider</summary>
        Firebird,
        /// <summary>SqlServer .Net 1.x Data Provider</summary>
        Sql,
        /// <summary>PostgreSql .Net 1.x Data Provider</summary>
        PostgreSql,
        /// <summary>MySql .Net 1.x Data Provider</summary>
        MySql,
        /// <summary>SQLite .Net 1.x Data Provider</summary>
        SQLite,
        /// <summary>Oracle .Net 1.x Data Provider</summary>
        Oracle,
        /// <summary>DB2 .Net 1.x Data Provider</summary>
        DB2,
        /// <summary>Sybase .Net 1.x Data Provider</summary>
        Sybase,
        /// <summary>SqlCE .Net 1.x Data Provider</summary>
        SqlCE
    };
    /// <summary>
    /// DatabaseInfo stores information about database connectivity, a Report have a collection
    /// of connection definitions. Each connection can use diferent connectivity technology 
    /// (database providers). <see cref="Report"/><see cref="DatabaseInfos"/>
    /// </summary>
	public class DatabaseInfo : ReportItem, ICloneable
    {
        /// <summary>The invariant name for the Firebird ADO.NET database provider client library.</summary>
        public static string FIREBIRD_PROVIDER2 = "FirebirdSql.Data.FirebirdClient";
        /// <summary>The invariant name for the MySql ADO.NET database provider client library.</summary>
        public static string MYSQL_PROVIDER = "MySql.Data.MySqlClient";
        /// <summary>The invariant name for the SQLite ADO.NET database provider client library.</summary>
        public static string SQLITE_PROVIDER = "System.Data.SQLite";
        /// <summary>
        /// The name the hosts register Microsoft.Data.Sqlite with (designer, printreport, Reportman
        /// Server), used for the SQLite connections of the Delphi engine (see <see cref="IsEngineSqlite"/>).
        /// </summary>
        public static string SQLITECORE_PROVIDER = "SQLiteCore";
        private System.Data.IDbConnection FConnection;
        private System.Data.IDbConnection FExternalConnection;
        private System.Data.IDbTransaction IntTransaction;
        /// <summary>
        /// Obtain current active transaction to execute querys
        /// </summary>
        ///
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public System.Data.IDbTransaction CurrentTransaction
        {
            get
            {
                if (Transaction != null)
                    return Transaction;
                else
                    return IntTransaction;
            }
        }

        /// <summary>
        /// Gets a list of localized description labels for the supported database drivers.
        /// </summary>
        /// <returns>A list of driver description strings.</returns>
        public static List<string> GetDriverDescriptions()
        {
            List<string> alist = new List<string>
            {
                "Borland DBExpress",
                "B.MyBase and text files",
                "Interbase Express",
                "Borland Database Engine",
                "Microsoft DAO",
                "Interbase Objects",
                "Zeos Database Objects",
                "Dot Net Connection",
                "Dot Net 2 Connection",
                "Firedac",
                "Http Agent"
            };
            return alist;
        }
        /// <summary>
        /// You can assign a transaction, so this transaction will be used instead a default created one
        /// </summary>
        public System.Data.IDbTransaction Transaction;
        /// <summary>
        /// You can assign a Connection, so this connection will be used, if you provide a connection, 
        /// all the settings inside DatabaseInfo related to perform connection will be ignored and all
        /// querys will be executed against the provided connection
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public System.Data.IDbConnection Connection
        {
            get
            {
                if (FExternalConnection != null)
                    return FExternalConnection;
                else
                    return FConnection;
            }
            set
            {
                if (value == null)
                {
                    FConnection = null;
                    FExternalConnection = null;
                }
                else
                {
                    if (FConnection != value)
                    {
                        FExternalConnection = value;
                    }
                }
            }
        }
        /// <summary>
        /// Gets or sets an optional custom SQL command executor interface used to override standard database client execution.
        /// </summary>
        public IDbCommandExecuter SqlExecuter;
        /// <summary>
        /// Gets the class name identifier for the ReportItem serialization.
        /// </summary>
        /// <returns>A string identifier.</returns>
        protected override string GetClassName()
        {
            return "TRPDATABASEINFOITEM";
        }
        /// <summary>
        /// Clone the DatabaseInfo item
        /// </summary>
        /// <returns>A new DatabaseInfo item with same data as the original</returns>
		public object Clone()
		{
			DatabaseInfo ninfo = new DatabaseInfo();
			ninfo.Report = Report;
			ninfo.Alias = Alias;
			ninfo.Driver = Driver;
			ninfo.ProviderFactory = ProviderFactory;
			ninfo.ReportTable = ReportTable;
			ninfo.ReportSearchField = ReportSearchField;
			ninfo.Name = Name;
			ninfo.ReportField = ReportField;
			ninfo.ReportGroupsTable = ReportGroupsTable;
			ninfo.ConnectionString = ConnectionString;
			ninfo.FExternalConnection = FExternalConnection;
			ninfo.Transaction = Transaction;
			ninfo.DotNetDriver = DotNetDriver;
			ninfo.TransIsolation = TransIsolation;
			// HttpAgent properties
            ninfo.ConfigFile = ConfigFile;
            ninfo.LoadParams = LoadParams;
			ninfo.HttpAgentBaseUrl = HttpAgentBaseUrl;
			ninfo.HttpAgentApiKey = HttpAgentApiKey;
			ninfo.HttpAgentToken = HttpAgentToken;
			ninfo.HttpAgentHubDatabaseId = HttpAgentHubDatabaseId;
			return ninfo;
		}
        /// <summary>
        /// Clone the DatabaseInfo item
        /// </summary>
        /// <param name="areport">Report to assign to the item</param>
        /// <returns>A new DatabaseInfo item with same data as the original</returns>
        public DatabaseInfo Clone(Report areport)
        {
            DatabaseInfo ninfo = (DatabaseInfo)Clone();
            ninfo.Report = areport;
            return ninfo;
        }
        /// <summary>DatabaseInfo item name</summary>
        public string Alias { get; set; }
        /// <summary>DatabaseInfo driver type</summary>
        public DriverType Driver { get; set; }
        /// <summary>Provider factory, only for .Net 2.x driver</summary>
        public string ProviderFactory { get; set; }
        /// <summary>Report table name when loading report items from a connection</summary>
        public string ReportTable { get; set; }
        /// <summary>Report search field when loading report items from a connection</summary>
        public string ReportSearchField { get; set; }
        /// <summary>Report field when loading report items from a connection</summary>
        public string ReportField { get; set; }
        /// <summary>Report groups table when loading report items from a connection</summary>
        public string ReportGroupsTable { get; set; }
        /// <summary>Connection string, for ADO and .Net drivers</summary>
        public string ConnectionString { get; set; }
        /// <summary>Optional DBX connection configuration file override.</summary>
        public string ConfigFile { get; set; }
        /// <summary>Load connection parameters from the configured/public DBX connection file.</summary>
        public bool LoadParams { get; set; } = true;
        /// <summary>DotNet driver type</summary>
        public DotNetDriverType DotNetDriver { get; set; }
        /// <summary>
        /// Base URL for HttpAgent API (e.g., "https://aiapi.reportman.es")
        /// </summary>
#if DEBUG
        public string HttpAgentBaseUrl { get; set; } = "https://api.reportman.es:7006";
#else
    public string HttpAgentBaseUrl { get; set; } = "https://aiapi.reportman.es";
#endif
        /// <summary>
        /// API Key for HttpAgent authentication (alternative to Token)
        /// </summary>
        public string HttpAgentApiKey { get; set; }
        /// <summary>
        /// Bearer token for HttpAgent authentication (alternative to ApiKey)
        /// </summary>
        public string HttpAgentToken { get; set; }
        /// <summary>
        /// Install id the HttpAgent token is bound to (the API validates Bearer + install id together).
        /// </summary>
        public string HttpAgentInstallId { get; set; }
        /// <summary>
        /// The Reportman AI session of the host (the designer's login), for the HttpAgent connections that have
        /// neither an API key nor a token: it returns the Bearer token, or "" without a session. Null (printreport,
        /// a server) is no session. Without key nor session the request goes without credentials: the example
        /// databases of the Hub answer to everybody, the Hub refuses the others with a clear error, as the
        /// Delphi engine does.
        /// </summary>
        public static Func<string> HttpAgentSessionToken { get; set; }
        /// <summary>The install id the token of <see cref="HttpAgentSessionToken"/> is bound to; null for none.</summary>
        public static Func<string> HttpAgentSessionInstallId { get; set; }
        /// <summary>
        /// Hub Database Id for HttpAgent - identifies the database on the remote agent
        /// </summary>
        public long HttpAgentHubDatabaseId { get; set; }
        /// <summary>
        /// Default isolation level if a transaction have not assigned, all the querys related
        /// to this connection will run inside the same transaction
        /// </summary>
        public System.Data.IsolationLevel TransIsolation;
        /// <summary>
        /// Constructor
        /// </summary>
		public DatabaseInfo()
            : base()
        {
            Driver = DriverType.DotNet2;
            ReportTable = "REPMAN_REPORTS";
            ReportGroupsTable = "REPMAN_GROUPS";
            ReportSearchField = "REPORT_NAME";
            ReportField = "REPORT";
            Alias = "";
            this.ProviderFactory = "";
            ReportTable = ""; ReportSearchField = ""; ReportField = ""; ReportGroupsTable = "";
            ConnectionString = "";
            ConfigFile = "";
            //TransIsolation = System.Data.IsolationLevel.ReadCommitted;
            TransIsolation = System.Data.IsolationLevel.RepeatableRead;
        }

        private string GetDbxConnectionConfigFilename()
        {
            if (!string.IsNullOrWhiteSpace(ConfigFile))
                return ConfigFile;
            // The shared file (or the one of a self-test, DbxDirectConnections.OverridePath)
            return DbxDirectConnections.ExistingPath();
        }

        /// <summary>
        /// The password of a connection of this computer (<see cref="DbxDirectConnections"/>) that cannot be deciphered
        /// here: ciphered by another Windows user, or outside Windows. The host asks the user and returns it, or null
        /// to cancel (the connection then fails saying it needs its password). Once the connection opens with it, it
        /// is saved ciphered for this Windows user in the same section, so it is asked only the first time. Null (no
        /// host that can ask: printreport, a server) opens the connection without it.
        /// </summary>
        public static Func<DbxPasswordRequest, string> DirectConnectionPassword { get; set; }

        // The passwords asked in this process that could not be saved ciphered (outside Windows): asked once
        private static readonly Dictionary<string, string> AskedPasswords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The connection of this computer this connection stands for: a report connection that only keeps its alias
        /// (no provider factory nor connection string, as the designer saves one chosen from the connections file) and
        /// a <c>DriverName=ADO.NET</c> section of the connections file with that name. Null otherwise.
        /// </summary>
        public DbxDirectConnection FindDirectConnectionFromConfig()
        {
            if (!LoadParams || string.IsNullOrWhiteSpace(Alias))
                return null;
            if (Driver == DriverType.HttpAgent || Driver == DriverType.Mybase || Driver == DriverType.IBX)
                return null;
            if (!string.IsNullOrEmpty(ProviderFactory) || !string.IsNullOrEmpty(ConnectionString))
                return null;
            string configFilename = GetDbxConnectionConfigFilename();
            if (string.IsNullOrWhiteSpace(configFilename) || !File.Exists(configFilename))
                return null;
            return DbxDirectConnections.FindDirect(Alias, configFilename);
        }

        // The password the user gives for a ciphered one this Windows user cannot read
        private string AskDirectPassword(DbxDirectConnection direct, string name, List<KeyValuePair<string, string>> toSave)
        {
            string key = direct.FileName + "|" + direct.Alias + "|" + name;
            lock (AskedPasswords)
            {
                string known;
                if (AskedPasswords.TryGetValue(key, out known))
                    return known;
            }
            Func<DbxPasswordRequest, string> ask = DirectConnectionPassword;
            if (ask == null)
                return null;
            string password = ask(new DbxPasswordRequest
            {
                Alias = direct.Alias,
                ParameterName = name,
                ProviderFactory = direct.ProviderFactory,
                FileName = direct.FileName
            });
            if (password == null)
            {
                // "The connection %s needs its password."
                string message = Translator.TranslateStr(2075);
                if (string.IsNullOrEmpty(message) || message == "XXXXXXX")
                    message = "The connection %s needs its password.";
                throw new NamedException(message.Replace("%s", direct.Alias), Alias);
            }
            string secret = DbxDirectConnections.Protect(password);
            if (secret != null)
                toSave.Add(new KeyValuePair<string, string>(name, secret));
            else
                lock (AskedPasswords)
                    AskedPasswords[key] = password;
            return password;
        }

        // Saved once the provider accepted it (a mistyped password is asked again, not kept)
        private static void SaveAskedPasswordsOnOpen(DbConnection connection, DbxDirectConnection direct,
            List<KeyValuePair<string, string>> toSave)
        {
            if (toSave.Count == 0)
                return;
            StateChangeEventHandler handler = null;
            handler = delegate (object sender, StateChangeEventArgs e)
            {
                if (e.CurrentState != ConnectionState.Open)
                    return;
                connection.StateChange -= handler;
                foreach (KeyValuePair<string, string> secret in toSave)
                {
                    try
                    {
                        DbxDirectConnections.WriteSecret(direct.FileName, direct.Alias, secret.Key, secret.Value);
                    }
                    catch
                    {
                        // A file this user cannot write: the password is asked again next time
                    }
                }
            };
            connection.StateChange += handler;
        }

        private static long ReadInt64(DbxIniDocument iniFile, string sectionName, string valueName, long defaultValue)
        {
            string textValue = iniFile.GetValue(sectionName, valueName, "");
            if (string.IsNullOrWhiteSpace(textValue))
                return defaultValue;

            if (long.TryParse(textValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long result))
                return result;

            return defaultValue;
        }

        private static bool IsHttpAgentDriverName(string driverName)
        {
            return string.Equals(driverName, "Reportman AI Agent", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(driverName, "Reportman Agent", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(driverName, "Http Agent", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(driverName, "HttpAgent", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The value of a connection parameter stored in the report as a parameter, as the Delphi
        /// engine reads them: <c>ALIAS_DBPARAM_NAME</c>, or else <c>DBPARAM_NAME</c>.
        /// </summary>
        private string ReportDbParam(string name)
        {
            if (Report == null)
                return "";
            int index = Report.Params.IndexOf(Alias + "_DBPARAM_" + name);
            if (index < 0)
                index = Report.Params.IndexOf("DBPARAM_" + name);
            if (index < 0)
                return "";
            Variant value = Report.Params[index].Value;
            return value.IsNull ? "" : value.ToString().Trim();
        }

        /// <summary>
        /// The path of a MyBase connection, written before the names of its files: the DATABASE of its
        /// connection parameters in the report, or else of the connections file.
        /// </summary>
        internal string MyBasePath()
        {
            string path = ReportDbParam("DATABASE");
            if (path.Length > 0 || !LoadParams || string.IsNullOrWhiteSpace(Alias))
                return path;
            string configFilename = GetDbxConnectionConfigFilename();
            if (string.IsNullOrWhiteSpace(configFilename) || !File.Exists(configFilename))
                return "";
            return DbxIniDocument.Load(configFilename).GetValue(Alias, "DATABASE", "").Trim();
        }

        /// <summary>
        /// True for a SQLite connection of the Delphi engine (FireDAC, Zeos or dbExpress) whose
        /// parameters live in the report: <c>DBPARAM_DRIVERID=SQLite</c> (or <c>DBPARAM_DRIVERNAME</c>)
        /// and <c>DBPARAM_DATABASE</c>, as the sample reports do. The .Net engine opens it with
        /// Microsoft.Data.Sqlite, so the same report runs in the three engines and stays a FireDAC
        /// report when it is saved again.
        /// </summary>
        public bool IsEngineSqlite()
        {
            if (Driver != DriverType.Firedac && Driver != DriverType.ZEOS && Driver != DriverType.DBExpress
                && !(Driver == DriverType.DotNet2 && ProviderFactory.Length == 0))
                return false;
            string driverId = ReportDbParam("DRIVERID");
            if (driverId.Length == 0)
                driverId = ReportDbParam("DRIVERNAME");
            if (driverId.Length == 0)
                driverId = ReportDbParam("DATABASE PROTOCOL");
            return driverId.StartsWith("SQLITE", StringComparison.OrdinalIgnoreCase)
                && ReportDbParam("DATABASE").Length > 0;
        }

        /// <summary>
        /// A relative SQLite database (Data Source) is looked for in the folder of the report
        /// (<see cref="BaseReport.ReportFolder"/>), then in the current folder. A relative database of a
        /// report loaded from a file that is in neither raises an error: the provider would create an
        /// empty one and the report would only say that a table does not exist. An absolute name, and a
        /// relative one without a report folder, are left to the provider as before (it may create it).
        /// </summary>
        private string ResolveSqliteDataSource(string connectionString)
        {
            DbConnectionStringBuilder builder = new DbConnectionStringBuilder();
            builder.ConnectionString = connectionString;
            string key = null;
            foreach (string candidate in new string[] { "Data Source", "DataSource", "Filename" })
            {
                if (builder.ContainsKey(candidate))
                {
                    key = candidate;
                    break;
                }
            }
            if (key == null)
                return connectionString;
            string database = Convert.ToString(builder[key]);
            if (database.Length == 0 || database == ":memory:" || database.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || database.Contains("|DataDirectory|"))
                return connectionString;
            if (builder.ContainsKey("Mode") && string.Equals(Convert.ToString(builder["Mode"]), "Memory", StringComparison.OrdinalIgnoreCase))
                return connectionString;
            if (Path.IsPathRooted(database))
                return connectionString;
            string folder = Report == null ? "" : Report.ReportFolder;
            List<string> searched = new List<string>();
            if (!string.IsNullOrEmpty(folder))
            {
                string candidate = Path.GetFullPath(Path.Combine(folder, database));
                if (File.Exists(candidate))
                {
                    builder[key] = candidate;
                    return builder.ConnectionString;
                }
                searched.Add(candidate);
            }
            // Without the folder of a report, the provider creates it as before
            if (File.Exists(database) || string.IsNullOrEmpty(folder))
                return connectionString;
            searched.Add(Path.GetFullPath(database));
            // The text of the Delphi engine: "The SQLite database %s of the connection %s was not
            // found. Searched: %s"
            string message = Translator.TranslateStr(2019);
            foreach (string value in new string[] { database, Alias, string.Join(", ", searched) })
            {
                int index = message.IndexOf("%s", StringComparison.Ordinal);
                if (index >= 0)
                    message = message.Substring(0, index) + value + message.Substring(index + 2);
            }
            throw new NamedException(message, Alias);
        }

        private void ResolveHttpAgentDriverFromConfig()
        {
            if (!LoadParams || Driver == DriverType.HttpAgent || string.IsNullOrWhiteSpace(Alias))
                return;

            string configFilename = GetDbxConnectionConfigFilename();
            if (string.IsNullOrWhiteSpace(configFilename) || !File.Exists(configFilename))
                return;

            // The encoding of the file by the rule of DbxIniDocument (UTF-8 with BOM, or ANSI on Windows)
            DbxIniDocument iniFile = DbxIniDocument.Load(configFilename);
            string driverName = iniFile.GetValue(Alias, "DriverName", "").Trim();
            if (IsHttpAgentDriverName(driverName))
                Driver = DriverType.HttpAgent;
        }

        private void LoadHttpAgentConnectionParams()
        {
            if (!LoadParams || string.IsNullOrWhiteSpace(Alias))
                return;

            string configFilename = GetDbxConnectionConfigFilename();
            if (string.IsNullOrWhiteSpace(configFilename) || !File.Exists(configFilename))
                return;

            DbxIniDocument iniFile = DbxIniDocument.Load(configFilename);
            string apiKey = iniFile.GetValue(Alias, "ApiKey", "").Trim();
            string token = iniFile.GetValue(Alias, "Token", "").Trim();
            string baseUrl = iniFile.GetValue(Alias, "Url", "").Trim();
            if (string.IsNullOrWhiteSpace(baseUrl))
                baseUrl = iniFile.GetValue(Alias, "HttpAgentBaseUrl", "").Trim();

            if (string.IsNullOrWhiteSpace(HttpAgentApiKey) && !string.IsNullOrWhiteSpace(apiKey))
                HttpAgentApiKey = apiKey;

            if (HttpAgentHubDatabaseId == 0)
                HttpAgentHubDatabaseId = ReadInt64(iniFile, Alias, "HubDatabaseId", 0);

            if (!string.IsNullOrWhiteSpace(baseUrl))
                HttpAgentBaseUrl = baseUrl;

            if (string.IsNullOrWhiteSpace(HttpAgentToken) && string.IsNullOrWhiteSpace(HttpAgentApiKey) && !string.IsNullOrWhiteSpace(token))
                HttpAgentToken = token;
        }

        /// <summary>
        /// Without an API key nor a token, the session of the host (<see cref="HttpAgentSessionToken"/>) and the
        /// install id it is bound to, as the Delphi engine uses the session of the designer.
        /// </summary>
        private void ApplyHttpAgentSession()
        {
            if (!string.IsNullOrWhiteSpace(HttpAgentApiKey) || !string.IsNullOrWhiteSpace(HttpAgentToken))
                return;
            Func<string> tokenProvider = HttpAgentSessionToken;
            string token = tokenProvider != null ? tokenProvider() : "";
            if (string.IsNullOrWhiteSpace(token))
                return;
            HttpAgentToken = token;
            Func<string> installIdProvider = HttpAgentSessionInstallId;
            string installId = installIdProvider != null ? installIdProvider() : "";
            if (!string.IsNullOrWhiteSpace(installId))
                HttpAgentInstallId = installId;
        }

        /// <summary>
        /// Reads agent connection parameters (API key, base URL, database ID) from the configuration ini file, resolving them for this connection alias.
        /// </summary>
        public void ResolveHttpAgentConnectionParamsFromConfig()
        {
            ResolveHttpAgentDriverFromConfig();
            LoadHttpAgentConnectionParams();
        }

        /// <summary>
        /// Disconnect from database, also dispose any transaction
        /// </summary>
		public void DisConnect()
        {
            if (DriverType.Mybase == Driver)
                return;
            if (Connection != null)
            {
                if (IntTransaction != null)
                {
                    IntTransaction.Commit();
                    IntTransaction.Dispose();
                    IntTransaction = null;
                }
                if (FConnection != null)
                {
                    FConnection.Close();
                    FConnection.Dispose();
                    FConnection = null;
                }
            }
        }
        /// <summary>
        /// Disconnects undoing what was done since <see cref="Connect"/>: the default transaction is rolled back,
        /// not committed as <see cref="DisConnect"/> does. For statements nobody should be able to keep, such as
        /// the SQL an AI wrote that is only run to learn its columns.
        /// </summary>
        public void DisConnectRollingBack()
        {
            if (DriverType.Mybase == Driver)
                return;
            if (IntTransaction != null)
            {
                try
                {
                    IntTransaction.Rollback();
                }
                finally
                {
                    IntTransaction.Dispose();
                    IntTransaction = null;
                }
            }
            DisConnect();
        }
        /// <summary>
        /// The list of registered custom ADO.NET DbProviderFactory provider factories.
        /// </summary>
        public static SortedList<string, DbProviderFactory> CustomProviderFactories = new SortedList<string, DbProviderFactory>();
        /// <summary>
        /// Creates a new connection, not opened, with the provider factory and connection string
        /// <see cref="Connect"/> uses (including the report's ADOCONNECTIONSTRING parameters). It is
        /// owned by the caller, so it can read the database outside the report's own transaction,
        /// for example its catalog. For an HttpAgent connection (also one the connections file maps to the
        /// Agent) a <see cref="HubAgentConnection"/> with its Hub database and credentials (the API key, or the
        /// session of the host): its SQL and its catalog go through the API. Not available for Mybase connections.
        /// </summary>
        /// <returns>A closed connection with its connection string assigned.</returns>
        public DbConnection CreateDbConnection()
        {
            ResolveHttpAgentDriverFromConfig();
            if (Driver == DriverType.HttpAgent)
            {
                LoadHttpAgentConnectionParams();
                ApplyHttpAgentSession();
                return new HubAgentConnection
                {
                    BaseUrl = HttpAgentBaseUrl ?? "",
                    ApiKey = HttpAgentApiKey ?? "",
                    Token = HttpAgentToken ?? "",
                    InstallId = HttpAgentInstallId ?? "",
                    HubDatabaseId = HttpAgentHubDatabaseId,
                    ConnectionName = Alias ?? ""
                };
            }
            if (Driver == DriverType.Mybase)
                throw new NamedException("The connection " + Alias + " has no database provider", Alias);
            string UsedConnectionString = ConnectionString;
            if (Report != null)
            {
                int index = Report.Params.IndexOf("ADOCONNECTIONSTRING");
                if (index >= 0)
                    UsedConnectionString = Report.Params[index].Value.ToString();
                index = Report.Params.IndexOf(Alias + "_ADOCONNECTIONSTRING");
                if (index >= 0)
                    UsedConnectionString = Report.Params[index].Value.ToString();
            }

            if (Driver == DriverType.IBX)
                ProviderFactory = FIREBIRD_PROVIDER2;
            // The SQLite connection of a Delphi report (the samples) goes through Microsoft.Data.Sqlite,
            // without changing the report
            string usedFactory = ProviderFactory;
            // A connection of this computer: the report keeps only its alias, the connections file the rest
            DbxDirectConnection direct = null;
            if (IsEngineSqlite())
            {
                usedFactory = SQLITECORE_PROVIDER;
                DbConnectionStringBuilder builder = new DbConnectionStringBuilder();
                builder["Data Source"] = ReportDbParam("DATABASE");
                UsedConnectionString = builder.ConnectionString;
            }
            else if (usedFactory.Length == 0)
            {
                direct = FindDirectConnectionFromConfig();
                if (direct != null)
                    usedFactory = direct.ProviderFactory ?? "";
            }
            if (usedFactory.Length == 0)
                throw new UnNamedException("Provider factory not supplied");
            DbProviderFactory afactory = null;
            if (CustomProviderFactories.IndexOfKey(usedFactory) >= 0)
                afactory = CustomProviderFactories[usedFactory];
            if (afactory == null)
#if NETSTANDARD2_0
                throw new Exception("You must provide in .netstandard a DatabaseInfo.CustomProviderFactory for the name: " + usedFactory);
#else
                afactory = DbProviderFactories.GetFactory(usedFactory);
#endif
            if (afactory == null)
                throw new NamedException("System.Data.Common.DbProviderFactories Factory not found:" + usedFactory, DotNetDriver.ToString());
            // Its string with its password (deciphered, or asked to the host once), never kept in the report;
            // the report parameters ADOCONNECTIONSTRING still win
            List<KeyValuePair<string, string>> passwordsToSave = new List<KeyValuePair<string, string>>();
            if (direct != null && string.IsNullOrEmpty(UsedConnectionString))
                UsedConnectionString = DbxDirectConnections.BuildConnectionString(direct, afactory,
                    name => AskDirectPassword(direct, name, passwordsToSave));
            if (usedFactory == SQLITECORE_PROVIDER || usedFactory == SQLITE_PROVIDER)
                UsedConnectionString = ResolveSqliteDataSource(UsedConnectionString);
            UsedConnectionString = WithMultipleActiveResultSets(afactory, UsedConnectionString);
            DbConnection aconnection = afactory.CreateConnection();
            aconnection.ConnectionString = UsedConnectionString;
            if (direct != null)
                SaveAskedPasswordsOnOpen(aconnection, direct, passwordsToSave);
            return aconnection;
        }

        /// <summary>
        /// The connection string a SQL Server connection of a report is opened with. Without
        /// MultipleActiveResultSets SqlClient keeps one open reader per connection, and the engine keeps
        /// the reader of a dataset open while it opens another one on the same connection (a detail, a
        /// second dataset, a dataset opened on demand), which then fails with "There is already an open
        /// DataReader associated with this Connection". So MultipleActiveResultSets=True is added when the
        /// connection string does not set it; an explicit value, False included, is kept. Other providers
        /// (and an empty connection string) are returned unchanged.
        /// </summary>
        /// <param name="factory">The provider factory the connection is created with.</param>
        /// <param name="connectionString">The connection string of the report or of the host.</param>
        /// <returns>The connection string to open the connection with.</returns>
        public static string WithMultipleActiveResultSets(DbProviderFactory factory, string connectionString)
        {
            if (factory == null || string.IsNullOrWhiteSpace(connectionString))
                return connectionString;
            // Reportman.Reporting does not reference SqlClient: both providers are told by their factory
            string factoryName = factory.GetType().FullName;
            if (factoryName != "Microsoft.Data.SqlClient.SqlClientFactory" && factoryName != "System.Data.SqlClient.SqlClientFactory")
                return connectionString;
            DbConnectionStringBuilder builder = factory.CreateConnectionStringBuilder();
            if (builder == null)
                return connectionString;
            builder.ConnectionString = connectionString;
            // ShouldSerialize is true only for a keyword the string sets, under any of its synonyms
            // ("MultipleActiveResultSets", "Multiple Active Result Sets")
            if (builder.ShouldSerialize("MultipleActiveResultSets"))
                return connectionString;
            builder["MultipleActiveResultSets"] = true;
            return builder.ConnectionString;
        }

        // A password asked in this process (outside Windows) that did not open the connection is asked again
        private void ForgetAskedPasswords()
        {
            lock (AskedPasswords)
            {
                List<string> keys = new List<string>();
                foreach (string key in AskedPasswords.Keys)
                    if (key.IndexOf("|" + Alias + "|", StringComparison.OrdinalIgnoreCase) >= 0)
                        keys.Add(key);
                foreach (string key in keys)
                    AskedPasswords.Remove(key);
            }
        }
        /// <summary>
        /// Connect to the database
        /// </summary>
        public void Connect()
        {
            if (DriverType.Mybase == Driver)
                return;
            if (SqlExecuter != null)
                return;

            ResolveHttpAgentDriverFromConfig();

            // HttpAgent driver uses an Agent executor instead of a database
            // connection. On net48 (no WebRTC stack available) we keep the
            // legacy HttpAgentExecutor; on .NET 8+ we wrap it inside the
            // composite DirectAgentExecutor that tries the WebRTC DataChannel
            // first and falls back to HTTP transparently when negotiation
            // fails. UI consumers can read DirectAgentExecutor.LastConnectionMode
            // and subscribe to ConnectionModeChanged to paint a transport chip.
            if (Driver == DriverType.HttpAgent)
            {
                LoadHttpAgentConnectionParams();
                ApplyHttpAgentSession();
#if NET8_0_OR_GREATER
                SqlExecuter = new DirectAgentExecutor
                {
                    BaseUrl = HttpAgentBaseUrl,
                    ApiKey = HttpAgentApiKey,
                    Token = HttpAgentToken,
                    InstallId = HttpAgentInstallId,
                    HubDatabaseId = HttpAgentHubDatabaseId,
                    ConnectionName = Alias ?? ""
                };
#else
                SqlExecuter = new HttpAgentExecutor
                {
                    BaseUrl = HttpAgentBaseUrl,
                    ApiKey = HttpAgentApiKey,
                    Token = HttpAgentToken,
                    InstallId = HttpAgentInstallId,
                    HubDatabaseId = HttpAgentHubDatabaseId,
                    ConnectionName = Alias ?? ""
                };
#endif
                return;
            }

            if (Connection != null)
            {
                if (Transaction == null)
                    if (IntTransaction == null)
                        IntTransaction = Connection.BeginTransaction(TransIsolation);
                return;
            }
            DbConnection aconnection = CreateDbConnection();
            try
            {
                aconnection.Open();
            }
            catch
            {
                ForgetAskedPasswords();
                aconnection.Dispose();
                throw;
            }
            FConnection = aconnection;
            if (Transaction == null)
                IntTransaction = FConnection.BeginTransaction(TransIsolation);
            /*			switch (DotNetDriver)
                        {
#if REPMAN_OLEDB
                            case DotNetDriverType.OleDb:
                                System.Data.OleDb.OleDbConnection OleDbConn;
                                OleDbConn = new OleDbConnection(UsedConnectionString);
                                OleDbConn.Open();
                                FConnection = OleDbConn;
                                break;
#endif
#if REPMAN_ODBC
                            case DotNetDriverType.Odbc:
                                System.Data.Odbc.OdbcConnection OdbcConn;
                                OdbcConn = new OdbcConnection(UsedConnectionString);
                                OdbcConn.Open();
                                FConnection = OdbcConn;
                                break;
#endif
#if REPMAN_FIREBIRD
                            case DotNetDriverType.Firebird:
                                FbConnection fbconn = new FbConnection(UsedConnectionString);
                                fbconn.Open();
                                FConnection = fbconn;
                                break;
#endif
#if REPMAN_ORACLE
                            case DotNetDriverType.Oracle:
                                OracleConnection oraconn = new OracleConnection(UsedConnectionString);
                                oraconn.Open();
                                FConnection = oraconn;
                                break;
#endif
#if REPMAN_POSTGRESQL
                            case DotNetDriverType.PostgreSql:
                                Npgsql.NpgsqlConnection pgsqlconn=new Npgsql.NpgsqlConnection(UsedConnectionString);
                                pgsqlconn.Open();
                                FConnection=pgsqlconn;
                                break;
#endif
#if REPMAN_SQLITE
                            case DotNetDriverType.SQLite:
                                Mono.Data.SqliteClient.SqliteConnection sqliconn=new Mono.Data.SqliteClient.SqliteConnection(UsedConnectionString);
                                sqliconn.Open();
                                FConnection=sqliconn;
                                break;
#endif
#if REPMAN_SYBASE
                            case DotNetDriverType.Sybase:
                                Mono.Data.SybaseClient.SybaseConnection sybaseconn=new Mono.Data.SybaseClient.SybaseConnection(UsedConnectionString);
                                sybaseconn.Open();
                                FConnection=sybaseconn;
                                break;
#endif
#if REPMAN_DB2
                            case DotNetDriverType.DB2:
                                IBM.Data.DB2.DB2Connection db2conn=new IBM.Data.DB2.DB2Connection(UsedConnectionString);
                                db2conn.Open();
                                FConnection=db2conn;
                                break;
#endif
#if REPMAN_MYSQL
                            case DotNetDriverType.MySql:
                                MySql.Data.MySqlClient.MySqlConnection myconn=new MySql.Data.MySqlClient.MySqlConnection(UsedConnectionString);
                                myconn.Open();
                                FConnection=myconn;
                                break;
#endif
#if REPMAN_SQL
                            case DotNetDriverType.Sql:
                                SqlConnection sqconn = new SqlConnection(UsedConnectionString);
                                sqconn.Open();
                                FConnection = sqconn;
                                break;
#endif
#if REPMAN_SQLCE
                            case DotNetDriverType.SqlCE:
                                SqlCeConnection sqceconn=new SqlCeConnection(UsedConnectionString);
                                sqceconn.Open();
                                FConnection=sqceconn;
                                break;
#endif
                            default:
                                throw new NamedException("Database driver not supported:" + DotNetDriver.ToString(),DotNetDriver.ToString());
                        }
#if NETSTANDARD2_0
#else
                        if (Connection != null)
                            Transaction = Connection.BeginTransaction(TransIsolation);
#endif*/
        }
        /// <summary>
        /// Obrains a IDataReader from a sql sentence
        /// </summary>
        /// <param name="sqlsentence">A valid sql sentence</param>
        /// <param name="dataalias">Parameters related to this alias will be used</param>
        /// <param name="aparams">Report parameters</param>
        /// <param name="onlyexec">Execute only, not open the query</param>
        /// <returns>A valid IDataReader</returns>
		public IDataReader GetDataReaderFromSQL(string sqlsentence, string dataalias,
            Params aparams, bool onlyexec)
        {
            IDataReader adatareader = null;
            Connect();
            // As the commands of the datasets (DataInfo.Connect): through the Agent executor when the
            // connection is an Agent one, and inside the transaction of the connection (the implicit one
            // Connect began, or the external one); a command without it is refused by the providers
            // while that transaction is pending
            IDbCommand Command = SqlExecuter == null ? Connection.CreateCommand() : SqlExecuter.CreateCommand();
            Command.Transaction = CurrentTransaction;

            // Assign parameters, string substitution only
            for (int i = 0; i < aparams.Count; i++)
            {
                int index;
                Param aparam = aparams[i];
                switch (aparam.ParamType)
                {
                    case ParamType.Subst:
                    case ParamType.Multiple:
                        index = aparam.Datasets.IndexOf(dataalias);
                        if (index >= 0)
                            sqlsentence = sqlsentence.Replace(aparam.Search, aparam.Value);
                        break;
                    case ParamType.SubstExpre:
                    case ParamType.SubsExpreList:
                        int index2 = aparam.Datasets.IndexOf(Alias);
                        if (index2 >= 0)
                        {
                            using (Evaluator eval = new Evaluator())
                            {
                                // The expression is evaluated as those of its report
                                eval.DelphiMasks = (Report != null) && Report.ConvertedFromDelphi;
                                string nvalue = aparam.Value.ToString();
                                eval.Expression = nvalue;
                                nvalue = eval.Evaluate().ToString();

                                sqlsentence = sqlsentence.Replace(aparam.Search, nvalue);
                            }
                        }
                        break;
                }
            }
            Command.CommandText = sqlsentence;
            // Assign parameters
            for (int i = 0; i < aparams.Count; i++)
            {
                Param aparam = aparams[i];
                int index = aparam.Datasets.IndexOf(dataalias);
                if (index >= 0)
                {
                    if ((aparam.ParamType != ParamType.Subst) &&
                     (aparam.ParamType != ParamType.Multiple) &&
                     (aparam.ParamType != ParamType.SubstExpre) && (aparam.ParamType != ParamType.SubsExpreList))
                    {
                        System.Data.IDataParameter dbparam = Command.CreateParameter();
                        dbparam.ParameterName = "@" + DataInfo.SqlParameterName(sqlsentence, aparam.Alias);
                        dbparam.Direction = ParameterDirection.Input;
                        dbparam.DbType = ParameterDbType.For(Command, aparam.Value.GetDbType(), aparam.Value.AsObject());
                        dbparam.Value = aparam.Value;
                        Command.Parameters.Add(dbparam);
                    }
                }
            }
            if (SqlExecuter != null)
                return SqlExecuter.Open(Command).CreateDataReader();
            adatareader = Command.ExecuteReader();
            return adatareader;
        }
    }

}
