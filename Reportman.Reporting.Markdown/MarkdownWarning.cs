using System;

namespace Reportman.Reporting.Markdown
{
    /// <summary>
    /// Something in the Markdown that the conversion could not render as written (an unsupported construct,
    /// a missing image, an unknown front matter key…). The document is still produced.
    /// </summary>
    public sealed class MarkdownWarning
    {
        /// <summary>Creates a warning.</summary>
        /// <param name="line">1-based line of the Markdown source, 0 when it is not tied to a line.</param>
        /// <param name="message">What happened, in English.</param>
        public MarkdownWarning(int line, string message)
        {
            Line = line;
            Message = message ?? "";
        }

        /// <summary>1-based line of the Markdown source, 0 when it is not tied to a line.</summary>
        public int Line { get; }

        /// <summary>What happened.</summary>
        public string Message { get; }

        /// <inheritdoc/>
        public override string ToString()
        {
            return Line > 0 ? "line " + Line + ": " + Message : Message;
        }
    }

    /// <summary>
    /// The Markdown cannot be converted: an invalid front matter value, for example. Carries the line.
    /// </summary>
    public sealed class MarkdownFormatException : Exception
    {
        /// <summary>Creates the exception.</summary>
        /// <param name="line">1-based line of the Markdown source, 0 when unknown.</param>
        /// <param name="message">What is wrong, in English.</param>
        public MarkdownFormatException(int line, string message)
            : base(line > 0 ? "line " + line + ": " + message : message)
        {
            Line = line;
        }

        /// <summary>1-based line of the Markdown source, 0 when unknown.</summary>
        public int Line { get; }
    }
}
