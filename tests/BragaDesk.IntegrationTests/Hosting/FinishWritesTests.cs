using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Crm;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace BragaDesk.IntegrationTests.Hosting;

public sealed class FinishWritesTests
{
    [Fact]
    public async Task What_was_pressed_is_saved_also_when_the_page_is_closed_at_once()
    {
        var saving = new WaitsBeforeSaving();
        await using var factory = new BragaDeskApiFactory { Change = services => services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(saving)) };
        var api = await CrmApi.SignUpAsync(factory);
        using var page = new CancellationTokenSource();

        var pressed = api.Http.PostAsJsonAsync("/api/v1/companies", new { name = "Cobblewick", source = 7 }, page.Token);
        await saving.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await page.CancelAsync();
        await Task.Delay(300); // the server hears that nobody is there any more
        saving.GoOn.SetResult();
        await Task.WhenAny(pressed, Task.Delay(TimeSpan.FromSeconds(10))); // nobody looks at the answer

        for (var i = 0; i < 50 && await CountAsync() == 0; i++)
        {
            await Task.Delay(100);
        }

        Assert.Equal(1, await CountAsync());

        Task<int> CountAsync() => factory.QueryDbAsync(db => db.Companies.IgnoreQueryFilters().CountAsync(c => c.AccountId == api.AccountId));
    }

    private sealed class WaitsBeforeSaving : SaveChangesInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource GoOn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Company>().Any())
            {
                Reached.TrySetResult();
                await GoOn.Task;
            }

            return result;
        }
    }
}
