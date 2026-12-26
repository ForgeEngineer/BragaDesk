using BragaDesk.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace BragaDesk.UnitTests.Infrastructure;

public sealed class PasswordPolicyTests
{
    [Fact]
    public void Identity_options_are_strong_with_lockout_and_unique_email()
    {
        var options = new IdentityOptions();

        IdentitySetup.Configure(options);

        Assert.Equal(12, options.Password.RequiredLength);
        Assert.True(options.Password.RequireUppercase);
        Assert.True(options.Password.RequireLowercase);
        Assert.True(options.Password.RequireDigit);
        Assert.True(options.Password.RequireNonAlphanumeric);
        Assert.True(options.Password.RequiredUniqueChars >= 5);

        Assert.True(options.Lockout.AllowedForNewUsers);
        Assert.Equal(5, options.Lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), options.Lockout.DefaultLockoutTimeSpan);

        Assert.True(options.User.RequireUniqueEmail);
    }

    [Theory]
    [InlineData("Sh0rt!")]                 // too short
    [InlineData("alllowercase-123")]       // no upper case
    [InlineData("ALLUPPERCASE-123")]       // no lower case
    [InlineData("No-Digits-Here-At-All")]  // no digit
    [InlineData("NoSymbols12345")]         // no symbol
    [InlineData("Aa1!Aa1!Aa1!Aa1!")]       // only 4 distinct characters
    public async Task Weak_passwords_are_rejected(string password)
    {
        var result = await ValidateAsync(password);

        Assert.False(result.Succeeded);
    }

    [Theory]
    [InlineData("Corr3ct-Horse-Battery")]
    [InlineData("Juniper County NC 2026!")]
    public async Task Strong_passwords_are_accepted(string password)
    {
        var result = await ValidateAsync(password);

        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Code)));
    }

    private static Task<IdentityResult> ValidateAsync(string password)
    {
        var options = new IdentityOptions();
        IdentitySetup.Configure(options);
        var validator = new PasswordValidator<AppUser>();
        using var users = new UserManager<AppUser>(
            new NoStore(), MsOptions.Create(options), new PasswordHasher<AppUser>(),
            [], [validator], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
            null!, NullLogger<UserManager<AppUser>>.Instance);

        return validator.ValidateAsync(users, null!, password);
    }

    /// <summary>The password validator never touches the store; UserManager just needs one.</summary>
    private sealed class NoStore : IUserStore<AppUser>
    {
        public void Dispose()
        {
        }

        public Task<string> GetUserIdAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> GetUserNameAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task SetUserNameAsync(AppUser user, string? userName, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> GetNormalizedUserNameAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task SetNormalizedUserNameAsync(AppUser user, string? normalizedName, CancellationToken ct) => throw new NotSupportedException();
        public Task<IdentityResult> CreateAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task<AppUser?> FindByIdAsync(string userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<AppUser?> FindByNameAsync(string normalizedUserName, CancellationToken ct) => throw new NotSupportedException();
    }
}
