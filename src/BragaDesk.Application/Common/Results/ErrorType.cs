namespace BragaDesk.Application.Common.Results;

/// <summary>Kinds of business error. The API maps each to one HTTP status.</summary>
public enum ErrorType
{
    NotFound,
    Validation,
    Conflict,
    Forbidden,
    LimitReached,

    /// <summary>The caller could not be identified (bad credentials, invalid refresh token). Maps to 401.</summary>
    Unauthorized,

    /// <summary>An outside service this needs did not help (the AI provider). Maps to 503.</summary>
    Unavailable,
}
