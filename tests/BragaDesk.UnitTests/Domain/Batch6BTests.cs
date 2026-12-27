using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

/// <summary>Batch 6B: start of a local day, who a deal is with, import notes, exceptions without their messages.</summary>
public sealed class Batch6BTests
{
    [Theory]
    [InlineData("2026-12-10", "America/New_York", "2026-12-10T05:00:00Z")]
    [InlineData("2026-07-10", "America/New_York", "2026-07-10T04:00:00Z")]
    [InlineData("2026-12-10", "Asia/Tokyo", "2026-12-09T15:00:00Z")]
    [InlineData("2026-03-08", "America/Havana", "2026-03-08T05:00:00Z")] // midnight is skipped: the day begins at 01:00
    [InlineData("2026-11-01", "America/Havana", "2026-11-01T04:00:00Z")] // midnight happens twice: the first one
    public void A_day_begins_at_local_midnight(string date, string zone, string expectedUtc)
    {
        var start = AccountCalendar.StartOfDay(DateOnly.Parse(date), zone);

        Assert.Equal(DateTime.Parse(expectedUtc).ToUniversalTime(), start);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
        Assert.Equal(DateOnly.Parse(date), AccountCalendar.Today(start, zone));
        Assert.Equal(DateOnly.Parse(date).AddDays(-1), AccountCalendar.Today(start.AddTicks(-1), zone));
    }

    [Theory]
    [InlineData("America/New_York")]
    [InlineData("Asia/Tokyo")]
    public void The_ends_of_the_calendar_do_not_overflow(string zone)
    {
        AccountCalendar.StartOfDay(DateOnly.MinValue, zone);
        AccountCalendar.StartOfDay(DateOnly.MaxValue, zone);
    }

    [Fact]
    public void A_deal_can_change_who_it_is_with_but_never_be_with_nobody()
    {
        var (company, person) = (Guid.NewGuid(), Guid.NewGuid());
        var deal = Deal.Create(Guid.NewGuid(), "Roof", company, null);

        deal.LinkTo(null, person);
        Assert.Equal((null, person), (deal.CompanyId, deal.PersonId));

        Assert.Throws<DomainException>(() => deal.LinkTo(null, null));
        Assert.Throws<DomainException>(() => deal.LinkTo(company, Guid.Empty));
        Assert.Equal((null, person), (deal.CompanyId, deal.PersonId));
    }

    [Fact]
    public void Only_an_import_note_is_marked_as_imported()
    {
        var (account, company) = (Guid.NewGuid(), Guid.NewGuid());
        var note = Activity.CreateImportNote(account, DateTime.UtcNow, "Why contact: met at the fair", company);

        Assert.Equal((ActivityType.Note, ActivityDirection.Internal, true, company), (note.Type, note.Direction, note.IsImported, note.CompanyId));
        Assert.False(Activity.Create(account, ActivityType.Note, ActivityDirection.Internal, DateTime.UtcNow, "Mine", company).IsImported);
    }

    [Fact]
    public void A_logged_exception_has_its_types_and_place_but_never_its_message()
    {
        string text;
        try
        {
            try
            {
                throw new DomainException("secret one");
            }
            catch (DomainException inner)
            {
                throw new InvalidOperationException("secret two", inner);
            }
        }
        catch (InvalidOperationException ex)
        {
            text = SafeException.Describe(ex);
        }

        Assert.StartsWith("System.InvalidOperationException <- BragaDesk.Domain.Common.DomainException", text);
        Assert.Contains(nameof(A_logged_exception_has_its_types_and_place_but_never_its_message), text);
        Assert.DoesNotContain("secret", text);
    }
}
