namespace Reportman.Designer.Server;

/// <summary>Thrown when the caller may not do something; the controllers answer 403.</summary>
public sealed class ForbiddenException : Exception
{
    public ForbiddenException(string message) : base(message) { }
}

/// <summary>
/// What the caller of the current request may do in the designer, as its host decides:
/// Reportman.Server by its groups and per-alias permissions, another host by its own roles. The
/// designer only asks; who the caller is and the rules are the host's, which registers this per
/// request (scoped) and reads the caller from the request its own way.
/// </summary>
public interface IDesignerAuthorization
{
    /// <summary>Runs the reports of the alias (designing includes running).</summary>
    bool CanRun(string alias);

    /// <summary>Changes the reports of the alias.</summary>
    bool CanDesign(string alias);

    /// <summary>Uses the designer's tools that belong to no alias: the AI, the SQL schema, an unsaved preview.</summary>
    bool IsDesigner();

    /// <summary>How the logs name the caller.</summary>
    string CallerName { get; }
}

/// <summary>The checks the designer's endpoints make, with the messages the callers get (403).</summary>
public static class DesignerAuthorizationChecks
{
    public static void RequireRun(this IDesignerAuthorization authorization, string alias)
    {
        if (!authorization.CanRun(alias)) throw new ForbiddenException("You cannot run the reports of alias " + alias + ".");
    }

    public static void RequireDesign(this IDesignerAuthorization authorization, string alias)
    {
        if (!authorization.CanDesign(alias)) throw new ForbiddenException("You cannot change the reports of alias " + alias + ".");
    }

    public static void RequireDesigner(this IDesignerAuthorization authorization)
    {
        if (!authorization.IsDesigner()) throw new ForbiddenException("Only the users who design reports can do this.");
    }
}
