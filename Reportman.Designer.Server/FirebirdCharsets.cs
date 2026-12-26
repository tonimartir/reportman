using System.Collections;
using System.Data.Common;
using System.Text;

namespace Reportman.Designer.Server;

/// <summary>
/// FIREBIRD AND ITS CHARACTER SETS. A connection with «Charset=WIN1252» (or any set but UTF8) failed with «Cannot
/// transliterate character between character sets». The rules:
/// <list type="number">
/// <item><b>The code pages</b> (WIN1252, ISO8859_1, DOS850…) do not come with .NET (Core): <see cref="RegisterCodePages"/>
/// BEFORE the first Firebird connection of the process is opened. FirebirdClient builds its table of character sets once, on
/// that first Open (its Charset class swallows the failure), so a set whose encoding was missing then is gone for the life of
/// the process: «Charset=WIN1252» fails with «Invalid character set specified» even after registering.</item>
/// <item><b>The catalog is UTF8.</b> «Cannot transliterate…» is the SERVER's: it converts every text it sends to the set of the
/// connection, and a text that does not fit in it cannot be sent. Firebird keeps its catalog (names, comments, sources) in
/// UTF8, so with WIN1252 one comment with «→», «✓» or «Ł» was enough: the «Tables» and «Columns» collections of FirebirdClient
/// read the comments. What only reads the catalog opens its connection in UTF8: <see cref="ForCatalog"/>.</item>
/// <item><b>A read of data</b> keeps the set of the connection, which is what says how a text of a NONE column (raw bytes, the
/// Delphi databases) is read; if the server cannot send its result in it (a UTF8 column, or the catalog, with a character
/// outside the set), <see cref="ReadAsync{T}"/> reads it again in UTF8, which holds every character. One case no set can read
/// whole: a NONE column with bytes of WIN1252 and, in the same query, a UTF8 text outside it (WIN1252: the server fails; UTF8:
/// the NONE column comes as «Mu�oz»; NONE: the text BLOBs come broken). The data is preferred, with «�» in the
/// NONE column, not an error.</item>
/// </list>
/// Generic: it knows Firebird by its provider (FirebirdSql.*) and by the error the server gives, without FirebirdClient.
/// </summary>
internal static class FirebirdCharsets
{
    public const string Utf8 = "UTF8";

    /// <summary>isc_transliteration_failed: «Cannot transliterate character between character sets».</summary>
    public const int TransliterationFailed = 335544565;

    private const string FbException = "FirebirdSql.Data.FirebirdClient.FbException";

    /// <summary>Rule 1. Safe to call more than once.</summary>
    public static void RegisterCodePages() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Whether <paramref name="factory"/> is FirebirdClient's.</summary>
    public static bool IsFirebird(DbProviderFactory? factory) =>
        factory != null && (factory.GetType().FullName ?? "").StartsWith("FirebirdSql.", StringComparison.Ordinal);

    /// <summary>
    /// The character set of a Firebird connection string, or null when <paramref name="factory"/> is not Firebird's.
    /// Without one it is FirebirdClient's default, UTF8.
    /// </summary>
    public static string? CharsetOf(DbProviderFactory factory, string connectionString)
    {
        if (!IsFirebird(factory) || factory.CreateConnectionStringBuilder() is not { } builder) return null;
        var property = builder.GetType().GetProperty("Charset");
        if (property == null) return null;
        builder.ConnectionString = connectionString ?? "";
        var charset = property.GetValue(builder) as string;
        return string.IsNullOrEmpty(charset) ? Utf8 : charset;
    }

    /// <summary>
    /// <paramref name="connectionString"/> with <paramref name="charset"/> in place of its character set; unchanged when
    /// <paramref name="factory"/> is not Firebird's. Through FirebirdClient's builder: it knows the synonyms of the key.
    /// </summary>
    public static string WithCharset(DbProviderFactory factory, string connectionString, string charset)
    {
        if (!IsFirebird(factory) || factory.CreateConnectionStringBuilder() is not { } builder) return connectionString;
        var property = builder.GetType().GetProperty("Charset");
        if (property == null) return connectionString;
        builder.ConnectionString = connectionString ?? "";
        property.SetValue(builder, charset);
        return builder.ConnectionString;
    }

    /// <summary>Rule 2: the connection string to read the catalog with: in UTF8 for Firebird, unchanged otherwise.</summary>
    public static string ForCatalog(DbProviderFactory factory, string connectionString) =>
        IsUtf8(CharsetOf(factory, connectionString)) ? connectionString : WithCharset(factory, connectionString, Utf8);

    /// <summary>Whether a Firebird connection string is not in UTF8 already: with UTF8 a read that failed would fail again.</summary>
    public static bool CanReadInUtf8(DbProviderFactory factory, string connectionString) =>
        CharsetOf(factory, connectionString) is { } charset && !IsUtf8(charset);

    private static bool IsUtf8(string? charset) =>
        charset == null
        || string.Equals(charset, Utf8, StringComparison.OrdinalIgnoreCase)
        || string.Equals(charset, "UNICODE_FSS", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Rule 3. A read through <paramref name="connectionString"/>: <paramref name="read"/> gets the character set to open the
    /// connection with (null: the one of the connection string) and, if the server could not send its result in the set of a
    /// Firebird connection, it runs again in UTF8.
    /// </summary>
    public static async Task<T> ReadAsync<T>(DbProviderFactory factory, string connectionString, Func<string?, Task<T>> read)
    {
        try
        {
            return await read(null).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransliterationFailure(ex) && CanReadInUtf8(factory, connectionString))
        {
            return await read(Utf8).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether the error, or one inside it, is the server's transliteration failure: an FbException with that code among its
    /// errors (the first one may be «arithmetic exception, numeric overflow, or string truncation»).
    /// </summary>
    public static bool IsTransliterationFailure(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException)
        {
            if (ex.GetType().FullName != FbException) continue;
            if (ex.GetType().GetProperty("Errors")?.GetValue(ex) is not IEnumerable errors) continue;
            foreach (var error in errors)
                if (error?.GetType().GetProperty("Number")?.GetValue(error) is int number && number == TransliterationFailed)
                    return true;
        }
        return false;
    }
}
