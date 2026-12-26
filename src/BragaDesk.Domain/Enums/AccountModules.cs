namespace BragaDesk.Domain.Enums;

/// <summary>
/// Modules an Account has: plain settings.
/// Endpoints of a module the Account lacks return 404.
/// </summary>
[Flags]
public enum AccountModules
{
    None = 0,
    CustomerManagement = 1 << 0,
    SupplierManagement = 1 << 1,
}
