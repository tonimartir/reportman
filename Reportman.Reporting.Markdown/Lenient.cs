using System.Text;
using System.Text.RegularExpressions;

namespace Reportman.Reporting.Markdown
{
    /// <summary>
    /// What people (and language models) write that CommonMark does not accept, read as they meant it. Deterministic, and
    /// never inside fenced code.
    /// </summary>
    internal static class Lenient
    {
        // ![alt](destination "optional title"): the destination may not contain spaces unless it is written <like this>.
        static readonly Regex Image = new Regex(@"(!\[[^\]\r\n]*\]\()([^)<>\r\n]+?)(\s+""[^""\r\n]*""|\s+'[^'\r\n]*')?\)",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// An image file name with spaces (![Chart](Sales of May.png)) is not an image for CommonMark, and the line is printed
        /// as text: its destination is wrapped in angle brackets (![Chart](&lt;Sales of May.png&gt;)), which CommonMark accepts.
        /// </summary>
        public static string ImageDestinations(string body)
        {
            if (body.IndexOf("![", System.StringComparison.Ordinal) < 0)
                return body;
            var sb = new StringBuilder(body.Length + 16);
            string fence = null;
            foreach (string line in body.Split('\n'))
            {
                if (sb.Length > 0)
                    sb.Append('\n');
                string trimmed = line.TrimStart(' ');
                if (fence != null)
                {
                    if (trimmed.StartsWith(fence, System.StringComparison.Ordinal))
                        fence = null;
                    sb.Append(line);
                    continue;
                }
                if (trimmed.StartsWith("```", System.StringComparison.Ordinal) || trimmed.StartsWith("~~~", System.StringComparison.Ordinal))
                {
                    fence = trimmed.Substring(0, 3);
                    sb.Append(line);
                    continue;
                }
                sb.Append(Image.Replace(line, m =>
                {
                    string destination = m.Groups[2].Value.Trim();
                    if (destination.IndexOf(' ') < 0 && destination.IndexOf('\t') < 0)
                        return m.Value;
                    return m.Groups[1].Value + "<" + destination + ">" + m.Groups[3].Value + ")";
                }));
            }
            return sb.ToString();
        }
    }
}
