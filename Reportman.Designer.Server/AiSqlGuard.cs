using System.Text;
using System.Text.RegularExpressions;

namespace Reportman.Designer.Server;

/// <summary>
/// Whether a SQL the AI wrote is only a read. The copilot's SQL is run here to learn its columns
/// automatically, without anybody reading it first: one
/// SELECT (or WITH) and nothing that changes data or structure, or it is not run at all. It is the first of
/// three locks; the statement is also only described (<c>SchemaOnly</c>) and its transaction rolled back.
/// </summary>
public static partial class AiSqlGuard
{
    [GeneratedRegex(@"\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|CREATE|TRUNCATE|GRANT|REVOKE|EXEC|EXECUTE|CALL|INTO)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Writes();

    /// <summary>Null when the SQL is a single read; otherwise why not, for the AI to rewrite it.</summary>
    public static string? WhyNotARead(string? sql)
    {
        var code = WithoutLiterals(sql ?? "").Trim();
        while (code.EndsWith(';')) code = code[..^1].TrimEnd();
        if (code.Length == 0) return "The SQL is empty.";
        if (code.Contains(';')) return "Only one statement can be checked: remove everything after the first ';'.";
        var first = Regex.Match(code, @"^\(*\s*([A-Za-z]+)").Groups[1].Value;
        if (!first.Equals("SELECT", StringComparison.OrdinalIgnoreCase) && !first.Equals("WITH", StringComparison.OrdinalIgnoreCase))
            return "Only a query (SELECT or WITH) can be checked, not " + first.ToUpperInvariant() + ".";
        var write = Writes().Match(code);
        return write.Success
            ? "A dataset only reads: the query cannot contain " + write.Value.ToUpperInvariant() + "."
            : null;
    }

    /// <summary>The SQL without its strings, quoted names and comments, which may say anything.</summary>
    private static string WithoutLiterals(string sql)
    {
        var result = new StringBuilder(sql.Length);
        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
                result.Append(' ');
                continue;
            }
            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 1;
                result.Append(' ');
                continue;
            }
            var close = c switch { '\'' => '\'', '"' => '"', '`' => '`', '[' => ']', _ => '\0' };
            if (close != '\0')
            {
                i++;
                while (i < sql.Length)
                {
                    if (sql[i] == close)
                    {
                        // A doubled quote is the quote itself, inside the literal.
                        if (close != ']' && i + 1 < sql.Length && sql[i + 1] == close) { i += 2; continue; }
                        break;
                    }
                    i++;
                }
                result.Append(" x ");
                continue;
            }
            result.Append(c);
        }
        return result.ToString();
    }
}
