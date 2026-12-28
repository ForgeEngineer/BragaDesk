using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace BragaDesk.Infrastructure.Identity;

public sealed class RegistrationPolicy(IOptions<AuthOptions> options, DemoMode demo) : IRegistrationPolicy
{
    public bool IsRegistrationAllowed => options.Value.AllowRegistration && !demo.IsOn; // the demo has a form of its own, with an end date

    public int PasswordMinLength => IdentitySetup.PasswordMinLength;
}
