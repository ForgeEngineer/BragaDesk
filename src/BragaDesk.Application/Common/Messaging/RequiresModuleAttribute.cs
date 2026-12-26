using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Common.Messaging;

/// <summary>
/// Put on a command or query that belongs to a module. <c>ModuleGuardBehavior</c> returns NotFound
/// when the caller's account lacks the module.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class RequiresModuleAttribute(AccountModules module) : Attribute
{
    public AccountModules Module { get; } = module;
}
