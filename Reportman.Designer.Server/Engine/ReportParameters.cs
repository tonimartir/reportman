using System.Globalization;
using System.Text.Json;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>One option of a list or multiple-selection parameter: what is shown and what is assigned.</summary>
public sealed record ParameterOption(string Text, string Value);

/// <summary>
/// A parameter as a form outside Report Manager shows it, with what Report Manager's own forms use:
/// its type, label and hint in the report's language, whether it may be left empty, whether it is
/// read-only, its options and its default value. Only the parameters the user sees (Visible and not
/// NeverVisible), in the report's order.
/// </summary>
public sealed class ParameterDescription
{
    /// <summary>The parameter's alias: the name it has in the SQL and in expressions, and the key to post back.</summary>
    public string Name { get; init; } = "";
    /// <summary>The engine's <see cref="ParamType"/> number (the same in Delphi and in the web model).</summary>
    public int Type { get; init; }
    public string TypeName { get; init; } = "";
    public string Description { get; init; } = "";
    public string Hint { get; init; } = "";
    /// <summary>The message to show when its validation fails.</summary>
    public string ErrorMessage { get; init; } = "";
    /// <summary>
    /// The default: null, a string, a number or a boolean. Dates go as ISO text (yyyy-MM-dd, HH:mm:ss or
    /// yyyy-MM-ddTHH:mm:ss, by type); a list, as the value of its option.
    /// </summary>
    public object? Value { get; init; }
    public bool AllowNulls { get; init; }
    public bool ReadOnly { get; init; }
    /// <summary>
    /// Its value goes into the SQL as text or is evaluated as an expression (substitution and
    /// expression types): whoever only runs reports may not change it (see <see cref="ReportParameters"/>).
    /// </summary>
    public bool FreeText { get; init; }
    /// <summary>Whether the caller may change it: not read-only, and not free text unless they design.</summary>
    public bool Editable { get; init; }
    /// <summary>The options of a list or multiple-selection parameter, a lookup dataset's rows already in.</summary>
    public IReadOnlyList<ParameterOption> Options { get; init; } = [];
    /// <summary>The selected values of a multiple-selection parameter (all of them when the report keeps none).</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];
    /// <summary>It has a search dataset (Report Manager's «…» button). Not offered yet: shown for information.</summary>
    public bool HasSearch { get; init; }
}

/// <summary>Why a posted parameter value was refused, for the host to say in its own language.</summary>
public enum ParameterProblem
{
    /// <summary>No visible parameter has that name.</summary>
    Unknown,
    /// <summary>Read-only, or free text for a caller who does not design.</summary>
    NotEditable,
    /// <summary>Empty and the parameter does not allow it.</summary>
    Required,
    /// <summary>The value is not of the parameter's type.</summary>
    WrongType,
    /// <summary>The value is not one of the list's options.</summary>
    NotAnOption,
    /// <summary>The report's own validation said no: the message is the report's.</summary>
    Validation,
}

/// <summary>A posted parameter value was refused. <see cref="Exception.Message"/> is in English (or the report's, for a validation).</summary>
public sealed class ParameterException : Exception
{
    public ParameterException(string parameter, ParameterProblem problem, string message) : base(message)
    {
        Parameter = parameter;
        Problem = problem;
    }

    public string Parameter { get; }
    public ParameterProblem Problem { get; }
}

/// <summary>
/// Report Manager's parameters for a form that is not Report Manager's: describes them (the default of
/// an initial expression already evaluated, the options of a lookup dataset already read) and applies
/// the posted values the way the engine expects them, then runs the report's own validations.
///
/// What it refuses, and why it is not left to the form: a value for a parameter the user does not see
/// or may not change; a list value that is not one of its options (a substitution parameter puts its
/// value in the SQL as text); and, for whoever only runs reports, a new value for a parameter whose
/// value goes into the SQL as text or is evaluated as an expression — that would be writing SQL.
///
/// The report must have its connections bound (<see cref="ReportDocumentService.BindConnections"/>
/// or the host's own) before describing or applying: a lookup dataset is opened through them.
/// </summary>
public static class ReportParameters
{
    private static bool IsFreeText(ParamType type) =>
        type is ParamType.Subst or ParamType.SubstExpre or ParamType.ExpreA or ParamType.ExpreB;

    private static bool HasOptions(ParamType type) =>
        type is ParamType.List or ParamType.SubsExpreList or ParamType.Multiple;

    /// <summary>The parameters the user sees, with their defaults and options.</summary>
    /// <param name="canEditFreeText">The caller designs reports: substitution and expression parameters are editable.</param>
    public static IReadOnlyList<ParameterDescription> Describe(Report report, bool canEditFreeText)
    {
        report.UpdateInitialValues();
        var result = new List<ParameterDescription>();
        foreach (Param p in report.Params)
        {
            if (!p.UserVisible) continue;
            PrepareOptions(p);
            var freeText = IsFreeText(p.ParamType);
            result.Add(new ParameterDescription
            {
                Name = p.Alias,
                Type = (int)p.ParamType,
                TypeName = p.ParamType.ToString(),
                Description = p.Description ?? "",
                Hint = p.Hint ?? "",
                ErrorMessage = p.ErrorMessage ?? "",
                Value = p.ParamType switch
                {
                    ParamType.Multiple => null,
                    // A list keeps its choice as an option value or, from older designers, as its index.
                    ParamType.List or ParamType.SubsExpreList when p.Value.IsInteger() && (int)p.Value >= 0 && (int)p.Value < p.Values.Count
                        => p.Values[(int)p.Value],
                    _ => ToJsonValue(p.Value, p.ParamType),
                },
                AllowNulls = p.AllowNulls,
                ReadOnly = p.IsReadOnly,
                FreeText = freeText,
                Editable = !p.IsReadOnly && (!freeText || canEditFreeText),
                Options = HasOptions(p.ParamType)
                    ? p.Items.Cast<string>().Zip(p.Values.Cast<string>(), (text, value) => new ParameterOption(text, value)).ToList()
                    : [],
                Selected = p.ParamType == ParamType.Multiple ? p.Selected.Cast<string>().ToList() : [],
                HasSearch = !string.IsNullOrEmpty(p.SearchDataset),
            });
        }
        return result;
    }

    /// <summary>
    /// Assigns the posted values and runs the report's validations. Parameters not posted keep their
    /// defaults (the same <see cref="Describe"/> gives). Throws <see cref="ParameterException"/> at the
    /// first value refused or validation failed.
    /// </summary>
    /// <param name="values">By parameter alias (any case): null, string, number, boolean, or an array of strings for a multiple selection.</param>
    /// <param name="canEditFreeText">The caller designs reports (see <see cref="Describe"/>).</param>
    public static void Apply(Report report, IReadOnlyDictionary<string, JsonElement>? values, bool canEditFreeText)
    {
        report.UpdateInitialValues();
        var visible = new Dictionary<string, Param>(StringComparer.OrdinalIgnoreCase);
        foreach (Param p in report.Params)
        {
            if (!p.UserVisible) continue;
            visible[p.Alias] = p;
            PrepareOptions(p);
        }

        foreach (var (name, value) in values ?? new Dictionary<string, JsonElement>())
        {
            if (!visible.TryGetValue(name, out var p))
                throw new ParameterException(name, ParameterProblem.Unknown, "The report has no parameter " + name + " to fill in.");
            if (p.IsReadOnly || (IsFreeText(p.ParamType) && !canEditFreeText))
                throw new ParameterException(p.Alias, ParameterProblem.NotEditable, "The parameter " + p.Alias + " cannot be changed.");
            Assign(p, value);
        }

        var failed = report.CheckParameters();
        if (failed.Length > 0)
        {
            var p = report.Params[failed];
            var message = p?.ErrorMessage;
            throw new ParameterException(failed, ParameterProblem.Validation,
                string.IsNullOrWhiteSpace(message) ? "The value of " + failed + " is not valid." : message);
        }
    }

    /// <summary>
    /// Leaves the report with the values its parameters form would start from — an initial expression
    /// evaluated, a lookup read, «all» in a multiple selection that keeps none — without asking anybody
    /// anything: what the designer's preview runs with.
    /// </summary>
    public static void ApplyDefaults(Report report)
    {
        report.UpdateInitialValues();
        foreach (Param p in report.Params)
        {
            if (p.UserVisible) PrepareOptions(p);
            // What a dataset binds is LastValue, which only a run sets (InitializeParams). Outside one —
            // the SQL editor's data, the expression tester— it was whatever the report was saved with.
            if (p.ParamType != ParamType.ExpreB) p.LastValue = p.ListValue;
        }
    }

    /// <summary>The options from the lookup dataset, and «all» for a multiple selection that keeps none.</summary>
    private static void PrepareOptions(Param p)
    {
        if (!HasOptions(p.ParamType)) return;
        if (!string.IsNullOrEmpty(p.LookupDataset)) p.UpdateLookupValues();
        if (p.ParamType == ParamType.Multiple && p.Selected.Count == 0) p.SelectAllValues();
    }

    private static void Assign(Param p, JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || (value.ValueKind == JsonValueKind.String && value.GetString()!.Length == 0 && p.ParamType != ParamType.String))
        {
            if (!p.AllowNulls)
                throw new ParameterException(p.Alias, ParameterProblem.Required, "The parameter " + p.Alias + " cannot be empty.");
            if (p.ParamType == ParamType.Multiple) p.Selected.Clear();
            else p.Value = new Variant();
            return;
        }

        switch (p.ParamType)
        {
            case ParamType.Multiple:
            {
                if (value.ValueKind != JsonValueKind.Array) throw WrongType(p, "a list of values");
                var chosen = new List<string>();
                foreach (var item in value.EnumerateArray())
                {
                    var text = item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText();
                    if (p.Values.IndexOf(text) < 0)
                        throw new ParameterException(p.Alias, ParameterProblem.NotAnOption, "«" + text + "» is not one of the options of " + p.Alias + ".");
                    if (!chosen.Contains(text)) chosen.Add(text);
                }
                if (chosen.Count == 0 && !p.AllowNulls)
                    throw new ParameterException(p.Alias, ParameterProblem.Required, "Choose at least one option of " + p.Alias + ".");
                p.Selected.Clear();
                foreach (var text in chosen) p.Selected.Add(text);
                return;
            }
            case ParamType.List:
            case ParamType.SubsExpreList:
            {
                var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
                if (p.Values.IndexOf(text) < 0)
                    throw new ParameterException(p.Alias, ParameterProblem.NotAnOption, "«" + text + "» is not one of the options of " + p.Alias + ".");
                p.Value = text;
                return;
            }
            case ParamType.Integer:
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var l)) { p.Value = l; return; }
                if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) { p.Value = l; return; }
                throw WrongType(p, "a whole number");
            case ParamType.Double:
                if (TryDecimal(value, out var d)) { p.Value = (double)d; return; }
                throw WrongType(p, "a number");
            case ParamType.Currency:
                if (TryDecimal(value, out d)) { p.Value = d; return; }
                throw WrongType(p, "an amount");
            case ParamType.Bool:
                if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) { p.Value = value.GetBoolean(); return; }
                if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var b)) { p.Value = b; return; }
                throw WrongType(p, "true or false");
            case ParamType.Date:
                if (TryDate(value, ["yyyy-MM-dd"], out var date)) { p.Value = date.Date; return; }
                throw WrongType(p, "a date (yyyy-MM-dd)");
            case ParamType.Time:
                if (TryDate(value, ["HH:mm:ss", "HH:mm"], out date)) { p.Value = new DateTime(1899, 12, 30) + date.TimeOfDay; return; }
                throw WrongType(p, "a time (HH:mm)");
            case ParamType.DateTime:
                if (TryDate(value, ["yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd"], out date)) { p.Value = date; return; }
                throw WrongType(p, "a date and time (yyyy-MM-ddTHH:mm)");
            default:
                // String, Unknown and the free-text types: the text as written.
                p.Value = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
                return;
        }
    }

    private static ParameterException WrongType(Param p, string expected) =>
        new(p.Alias, ParameterProblem.WrongType, "The parameter " + p.Alias + " needs " + expected + ".");

    private static bool TryDecimal(JsonElement value, out decimal result)
    {
        if (value.ValueKind == JsonValueKind.Number) return value.TryGetDecimal(out result);
        result = 0;
        return value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryDate(JsonElement value, string[] formats, out DateTime result)
    {
        result = default;
        return value.ValueKind == JsonValueKind.String
            && DateTime.TryParseExact(value.GetString(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
    }

    /// <summary>A parameter's value as the form reads it: dates in ISO text by type, numbers as numbers.</summary>
    private static object? ToJsonValue(Variant value, ParamType type)
    {
        if (value.IsNull) return null;
        switch (value.VarType)
        {
            case VariantType.Boolean: return (bool)value;
            case VariantType.Integer:
            case VariantType.Long:
            case VariantType.Byte: return Convert.ToInt64(value.AsObject(), CultureInfo.InvariantCulture);
            case VariantType.Double: return (double)value;
            case VariantType.Decimal: return Convert.ToDecimal(value.AsObject(), CultureInfo.InvariantCulture);
            case VariantType.DateTime:
                var date = (DateTime)value;
                return type switch
                {
                    ParamType.Time => date.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    ParamType.DateTime => date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                    _ => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                };
            default:
                return value.AsString;
        }
    }
}
