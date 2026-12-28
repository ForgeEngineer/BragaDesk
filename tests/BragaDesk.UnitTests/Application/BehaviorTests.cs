using BragaDesk.Application.Behaviors;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Companies.Queries.GetCompanies;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.UnitTests.Application;

public sealed class BehaviorTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();

    [Fact]
    public async Task Validation_failure_becomes_a_validation_result_and_skips_the_handler()
    {
        var behavior = new ValidationBehavior<GetCompaniesQuery, Result<PagedResult<CompanyDto>>>(
            [new GetCompaniesQueryValidator()]);
        var query = new GetCompaniesQuery(new PaginationRequest { SortBy = "nope" });
        var handlerCalled = false;

        var result = await behavior.Handle(query, _ => { handlerCalled = true; return Task.FromResult(Ok()); }, default);

        Assert.False(handlerCalled);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal(ErrorCodes.Validation, result.Error.Code);
        Assert.Contains("sortBy", result.Error.FieldErrors!.Keys);
    }

    [Fact]
    public async Task Valid_request_reaches_the_handler()
    {
        var behavior = new ValidationBehavior<GetCompaniesQuery, Result<PagedResult<CompanyDto>>>(
            [new GetCompaniesQueryValidator()]);

        var result = await behavior.Handle(
            new GetCompaniesQuery(new PaginationRequest { SortBy = "NAME" }), _ => Task.FromResult(Ok()), default);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Read_only_account_blocks_mutating_commands()
    {
        var behavior = new ReadOnlyGuardBehavior<MutatingTestCommand, Result>(new FixedReadOnly(true));

        var result = await behavior.Handle(new MutatingTestCommand(), _ => Task.FromResult(Result.Success()), default);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal(ErrorCodes.AccountReadOnly, result.Error.Code);
    }

    [Fact]
    public async Task Read_only_account_still_allows_commands_marked_allowed()
    {
        var behavior = new ReadOnlyGuardBehavior<AllowedTestCommand, Result>(new FixedReadOnly(true));

        var result = await behavior.Handle(new AllowedTestCommand(), _ => Task.FromResult(Result.Success()), default);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Writable_account_allows_mutating_commands()
    {
        var behavior = new ReadOnlyGuardBehavior<MutatingTestCommand, Result>(new FixedReadOnly(false));

        var result = await behavior.Handle(new MutatingTestCommand(), _ => Task.FromResult(Result.Success()), default);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(AccountModules.SupplierManagement)]
    [InlineData(AccountModules.None)]
    public async Task Module_guard_returns_not_found_when_the_account_lacks_the_module(AccountModules modules)
    {
        var behavior = new ModuleGuardBehavior<GetCompaniesQuery, Result<PagedResult<CompanyDto>>>(
            new FixedTenant(AccountId), new FixedAccounts(modules));

        var result = await behavior.Handle(new GetCompaniesQuery(new PaginationRequest()), _ => Task.FromResult(Ok()), default);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }

    [Fact]
    public async Task Module_guard_returns_not_found_when_the_account_does_not_exist()
    {
        var behavior = new ModuleGuardBehavior<GetCompaniesQuery, Result<PagedResult<CompanyDto>>>(
            new FixedTenant(AccountId), new FixedAccounts(null));

        var result = await behavior.Handle(new GetCompaniesQuery(new PaginationRequest()), _ => Task.FromResult(Ok()), default);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }

    [Fact]
    public async Task Module_guard_passes_when_the_account_has_the_module()
    {
        var behavior = new ModuleGuardBehavior<GetCompaniesQuery, Result<PagedResult<CompanyDto>>>(
            new FixedTenant(AccountId),
            new FixedAccounts(AccountModules.CustomerManagement | AccountModules.SupplierManagement));

        var result = await behavior.Handle(new GetCompaniesQuery(new PaginationRequest()), _ => Task.FromResult(Ok()), default);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)] // removed, or no user at all
    public async Task Manager_guard_lets_only_a_manager_through(bool? isManager, bool passes)
    {
        var access = new FixedAccess(isManager is { } m ? new UserAccess(AccountId, m) : null);

        var result = await new ManagerGuardBehavior<ManagerTestCommand, Result>(new FixedTenant(AccountId, AccountId), access)
            .Handle(new ManagerTestCommand(), _ => Task.FromResult(Result.Success()), default);
        Assert.Equal(passes, result.IsSuccess);
        Assert.Equal(passes ? null : "Only a manager can test this.", result.Error?.Message);

        // What isn't marked asks nobody.
        Assert.True((await new ManagerGuardBehavior<MutatingTestCommand, Result>(new FixedTenant(AccountId), access)
            .Handle(new MutatingTestCommand(), _ => Task.FromResult(Result.Success()), default)).IsSuccess);
    }

    [ManagerOnly("test this")]
    private sealed record ManagerTestCommand : IRequest<Result>, IMutatingCommand;

    private sealed class FixedAccess(UserAccess? access) : IUserAccess
    {
        public Task<UserAccess?> FindAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(access);

        public Task<bool> IsOverAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private static Result<PagedResult<CompanyDto>> Ok() => PagedResult<CompanyDto>.Empty(new PaginationRequest());

    private sealed record MutatingTestCommand : IRequest<Result>, IMutatingCommand;

    private sealed record AllowedTestCommand : IRequest<Result>, IMutatingCommand, IAllowedWhenReadOnly;

    private sealed class FixedReadOnly(bool isReadOnly) : IReadOnlyModeChecker
    {
        public Task<bool> IsReadOnlyAsync(CancellationToken cancellationToken) => Task.FromResult(isReadOnly);
    }

    private sealed class FixedTenant(Guid? accountId, Guid? userId = null) : ITenantContext
    {
        public Guid? AccountId => accountId;

        public Guid? UserId => userId;
    }

    private sealed class FixedAccounts(AccountModules? modules) : IAccountRepository
    {
        public Task<AccountModules?> GetModulesAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult(modules);

        public Task<AccountSummary?> GetSummaryAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult(modules is { } m ? new AccountSummary(accountId, "Account", m) : null);

        public Task<BragaDesk.Domain.Entities.Account?> GetAsync(Guid accountId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Not used by the behavior tests.");

        public Task<string?> GetTimeZoneIdAsync(Guid accountId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Not used by the behavior tests.");
    }
}
