namespace BragaDesk.Application.Common.Tags;

/// <summary>A tag in use and how many records have it (the filter list of the Companies and People screens).</summary>
public sealed record TagCount(string Tag, int Count);
