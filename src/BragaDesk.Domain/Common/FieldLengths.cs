namespace BragaDesk.Domain.Common;

/// <summary>Maximum lengths shared by several entities. Persistence configurations read the same values.</summary>
public static class FieldLengths
{
    public const int Name = 200;
    public const int Title = 200;
    public const int Url = 300;
    public const int Email = 254;
    public const int Phone = 50;
    public const int ShortText = 100;
    public const int Reason = 500;
    public const int LongText = 4000;
}
