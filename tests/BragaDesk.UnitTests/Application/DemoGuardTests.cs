using BragaDesk.Application;
using BragaDesk.Application.Behaviors;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Demo;
using MediatR;

namespace BragaDesk.UnitTests.Application;

public sealed class DemoGuardTests
{
    private static readonly DemoMode Demo = new(true, 10);

    [Theory]
    [InlineData(true, "ok", null, "limit")]
    [InlineData(false, null, "ok", "throws")]
    public async Task Each_kind_of_request_goes_through_only_where_it_belongs(bool isDemo, string? only, string? never, string tooMany)
    {
        var mode = isDemo ? Demo : DemoMode.Off;
        var first = await Guard<OnlyThere>(mode).Handle(new OnlyThere(), _ => Task.FromResult(Result.Success()), default);
        Assert.Equal(only == "ok", first.IsSuccess);
        Assert.True(first.IsSuccess || first.Error!.Type == ErrorType.NotFound);

        var second = await Guard<NeverThere>(mode).Handle(new NeverThere(), _ => Task.FromResult(Result.Success()), default);
        Assert.Equal(never == "ok", second.IsSuccess);
        Assert.True(second.IsSuccess || (second.Error!.Code == DemoErrors.NotInDemoCode && second.Error.Message == "Because."));

        Task<Result> SaveAsync() => Guard<Normal>(mode).Handle(new Normal(), _ => throw new DemoLimitException("Too many."), default);
        if (tooMany == "limit")
        {
            var third = await SaveAsync();
            Assert.Equal((DemoErrors.LimitCode, "Too many."), (third.Error!.Code, third.Error.Message));
        }
        else
        {
            await Assert.ThrowsAsync<DemoLimitException>(SaveAsync);
        }
    }

    [Fact]
    public void Whatever_touches_the_connection_to_a_mailbox_never_happens_in_the_demo()
    {
        var marked = ApplicationAssembly.Reference.GetTypes().Where(t => t.IsDefined(typeof(NotInDemoAttribute), false)).Select(t => t.Name).Order();
        Assert.Equal(
            ["CheckMailboxCommand", "DisconnectMailboxCommand", "SaveMailboxCommand", "SendTestEmailCommand", "SuggestMailServersQuery", "TestMailboxCommand"], marked);
    }

    private static DemoGuardBehavior<T, Result> Guard<T>(DemoMode mode)
        where T : notnull => new(mode);

    [OnlyInDemo]
    private sealed record OnlyThere : IRequest<Result>;

    [NotInDemo("Because.")]
    private sealed record NeverThere : IRequest<Result>;

    private sealed record Normal : IRequest<Result>;
}
