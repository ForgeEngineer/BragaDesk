namespace BragaDesk.Application.Common.Validation;

/// <summary>
/// The <c>?inCharge=</c> filter of the lists: <c>me</c>, <c>nobody</c>, or a user's id. An id of another account matches
/// nothing, like every id in a list filter.
/// </summary>
/// <param name="UserId">Null: nobody.</param>
public readonly record struct InChargeChoice(Guid? UserId)
{
    public const string Me = "me";
    public const string Nobody = "nobody";
    public const string Message = "Use me, nobody or the id of a user.";

    public static bool IsValid(string? text) => string.IsNullOrEmpty(text) || Is(text, Me) || Is(text, Nobody) || Guid.TryParse(text, out _);

    /// <summary>Null: no filter.</summary>
    /// <param name="me">Without a user in the token, "me" matches nothing.</param>
    public static InChargeChoice? From(string? text, Guid? me) =>
        string.IsNullOrEmpty(text) ? null
        : Is(text, Nobody) ? new(null)
        : Is(text, Me) ? new(me ?? Guid.Empty)
        : new(Guid.TryParse(text, out var id) ? id : Guid.Empty);

    private static bool Is(string text, string word) => string.Equals(text, word, StringComparison.OrdinalIgnoreCase);
}
