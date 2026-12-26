using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace BragaDesk.Infrastructure.Identity;

public sealed class RegistrationPolicy(IOptions<AuthOptions> options) : IRegistrationPolicy
{
    public bool IsRegistrationAllowed => options.Value.AllowRegistration;

    public int PasswordMinLength => IdentitySetup.PasswordMinLength;
}
