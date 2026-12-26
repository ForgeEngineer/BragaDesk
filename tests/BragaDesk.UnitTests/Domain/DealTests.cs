using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

public sealed class DealTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();
    private static readonly Guid CompanyId = Guid.CreateVersion7();
    private static readonly Guid PersonId = Guid.CreateVersion7();
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    private static Deal NewDeal() => Deal.Create(AccountId, "Website redesign", CompanyId, null);

    [Fact]
    public void Create_sets_fields_and_starts_open_at_New()
    {
        var deal = Deal.Create(
            AccountId, "  Website redesign ", CompanyId, PersonId,
            value: 4500.50m, expiresOn: new DateOnly(2027, 1, 15), expectedCloseOn: new DateOnly(2027, 2, 1));

        Assert.Equal("Website redesign", deal.Title);
        Assert.Equal(DealStage.New, deal.Stage);
        Assert.True(deal.IsOpen);
        Assert.Equal(4500.50m, deal.Value);
        Assert.Equal(new DateOnly(2027, 1, 15), deal.ExpiresOn);
        Assert.Equal(new DateOnly(2027, 2, 1), deal.ExpectedCloseOn);
        Assert.Null(deal.WonUtc);
        Assert.Null(deal.LostUtc);
    }

    [Fact]
    public void Create_needs_a_company_or_a_person()
    {
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, "X", null, null));
        Assert.Equal(CompanyId, Deal.Create(AccountId, "X", CompanyId, null).CompanyId);
        Assert.Equal(PersonId, Deal.Create(AccountId, "X", null, PersonId).PersonId);
    }

    [Fact]
    public void Create_guards_account_title_and_ids()
    {
        Assert.Throws<DomainException>(() => Deal.Create(Guid.Empty, "X", CompanyId, null));
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, " ", CompanyId, null));
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, new string('a', Deal.TitleMaxLength + 1), CompanyId, null));
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, "X", Guid.Empty, null));
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, "X", CompanyId, Guid.Empty));
    }

    [Theory]
    [InlineData(DealStage.Won)]
    [InlineData(DealStage.Lost)]
    [InlineData((DealStage)0)]
    public void Create_only_accepts_an_open_stage(DealStage stage)
    {
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, "X", CompanyId, null, stage));
    }

    // --- Value ---

    [Theory]
    [InlineData(0)]
    [InlineData(1500)]
    [InlineData(99.99)]
    public void SetValue_accepts_zero_or_more(double value)
    {
        var deal = NewDeal();

        deal.SetValue((decimal)value);

        Assert.Equal((decimal)value, deal.Value);
    }

    [Fact]
    public void SetValue_rejects_negative_and_keeps_the_old_value()
    {
        var deal = NewDeal();
        deal.SetValue(100m);

        Assert.Throws<DomainException>(() => deal.SetValue(-0.01m));
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, "X", CompanyId, null, value: -1m));
        Assert.Equal(100m, deal.Value);
    }

    [Fact]
    public void SetValue_rejects_more_than_two_decimals_and_too_large()
    {
        var deal = NewDeal();

        Assert.Throws<DomainException>(() => deal.SetValue(10.005m));
        Assert.Throws<DomainException>(() => deal.SetValue(Deal.MaxValue + 1));
        deal.SetValue(Deal.MaxValue);
        Assert.Equal(Deal.MaxValue, deal.Value);
    }

    [Fact]
    public void SetValue_null_clears_it()
    {
        var deal = Deal.Create(AccountId, "X", CompanyId, null, value: 10m);

        deal.SetValue(null);

        Assert.Null(deal.Value);
    }

    [Fact]
    public void Dates_can_be_set_and_cleared()
    {
        var deal = NewDeal();

        deal.SetExpiresOn(new DateOnly(2027, 1, 1));
        deal.SetExpectedCloseOn(new DateOnly(2027, 3, 1));
        Assert.Equal(new DateOnly(2027, 1, 1), deal.ExpiresOn);
        Assert.Equal(new DateOnly(2027, 3, 1), deal.ExpectedCloseOn);

        deal.SetExpiresOn(null);
        deal.SetExpectedCloseOn(null);
        Assert.Null(deal.ExpiresOn);
        Assert.Null(deal.ExpectedCloseOn);
    }

    [Fact]
    public void Rename_trims_and_rejects_blank()
    {
        var deal = NewDeal();

        deal.Rename(" Logo ");
        Assert.Equal("Logo", deal.Title);
        Assert.Throws<DomainException>(() => deal.Rename(""));
    }

    // --- Stage transitions ---

    [Theory]
    [InlineData(DealStage.Contacted)]
    [InlineData(DealStage.Meeting)]
    [InlineData(DealStage.ProposalSent)]
    [InlineData(DealStage.New)]
    public void MoveToStage_moves_between_open_stages_in_any_direction(DealStage stage)
    {
        var deal = NewDeal();
        deal.MoveToStage(DealStage.ProposalSent);

        deal.MoveToStage(stage);

        Assert.Equal(stage, deal.Stage);
    }

    [Theory]
    [InlineData(DealStage.Won)]
    [InlineData(DealStage.Lost)]
    [InlineData((DealStage)99)]
    public void MoveToStage_cannot_close_a_deal_or_use_an_unknown_stage(DealStage stage)
    {
        var deal = NewDeal();

        Assert.Throws<DomainException>(() => deal.MoveToStage(stage));
        Assert.Equal(DealStage.New, deal.Stage);
    }

    [Fact]
    public void MarkWon_closes_the_deal()
    {
        var deal = NewDeal();

        deal.MarkWon(Now);

        Assert.Equal(DealStage.Won, deal.Stage);
        Assert.False(deal.IsOpen);
        Assert.Equal(Now, deal.WonUtc);
        Assert.Null(deal.LostUtc);
    }

    [Fact]
    public void MarkLost_closes_the_deal_with_an_optional_reason()
    {
        var deal = NewDeal();

        deal.MarkLost(Now, "  Went with a cheaper quote ");

        Assert.Equal(DealStage.Lost, deal.Stage);
        Assert.Equal(Now, deal.LostUtc);
        Assert.Equal("Went with a cheaper quote", deal.LostReason);

        var noReason = NewDeal();
        noReason.MarkLost(Now);
        Assert.Null(noReason.LostReason);
    }

    [Fact]
    public void Closing_requires_utc_and_a_reason_within_the_limit()
    {
        Assert.Throws<DomainException>(() => NewDeal().MarkWon(DateTime.SpecifyKind(Now, DateTimeKind.Local)));
        Assert.Throws<DomainException>(() => NewDeal().MarkLost(Now, new string('x', Deal.LostReasonMaxLength + 1)));
    }

    [Fact]
    public void A_won_deal_cannot_move_win_again_or_lose()
    {
        var deal = NewDeal();
        deal.MarkWon(Now);

        Assert.Throws<DomainException>(() => deal.MoveToStage(DealStage.Contacted));
        Assert.Throws<DomainException>(() => deal.MarkWon(Now.AddDays(1)));
        Assert.Throws<DomainException>(() => deal.MarkLost(Now.AddDays(1), "changed mind"));
        Assert.Equal(DealStage.Won, deal.Stage);
        Assert.Equal(Now, deal.WonUtc);
        Assert.Null(deal.LostUtc);
    }

    [Fact]
    public void A_lost_deal_cannot_move_win_or_lose_again()
    {
        var deal = NewDeal();
        deal.MarkLost(Now, "price");

        Assert.Throws<DomainException>(() => deal.MoveToStage(DealStage.Meeting));
        Assert.Throws<DomainException>(() => deal.MarkWon(Now));
        Assert.Throws<DomainException>(() => deal.MarkLost(Now, "other"));
        Assert.Equal(DealStage.Lost, deal.Stage);
        Assert.Equal("price", deal.LostReason);
    }

    [Fact]
    public void Reopen_returns_a_lost_deal_to_an_open_stage_and_clears_close_details()
    {
        var deal = NewDeal();
        deal.MarkLost(Now, "price");

        deal.Reopen(DealStage.ProposalSent);

        Assert.Equal(DealStage.ProposalSent, deal.Stage);
        Assert.True(deal.IsOpen);
        Assert.Null(deal.LostUtc);
        Assert.Null(deal.LostReason);

        deal.MarkWon(Now.AddDays(3));
        Assert.Equal(DealStage.Won, deal.Stage);
    }

    [Fact]
    public void Reopen_returns_a_won_deal_and_clears_WonUtc()
    {
        var deal = NewDeal();
        deal.MarkWon(Now);

        deal.Reopen(DealStage.Meeting);

        Assert.Equal(DealStage.Meeting, deal.Stage);
        Assert.Null(deal.WonUtc);
        deal.MoveToStage(DealStage.ProposalSent);
        Assert.Equal(DealStage.ProposalSent, deal.Stage);
    }

    [Fact]
    public void Reopen_rejects_an_open_deal_and_a_closed_target_stage()
    {
        Assert.Throws<DomainException>(() => NewDeal().Reopen(DealStage.Contacted));

        var deal = NewDeal();
        deal.MarkWon(Now);
        Assert.Throws<DomainException>(() => deal.Reopen(DealStage.Lost));
        Assert.Throws<DomainException>(() => deal.Reopen(DealStage.Won));
        Assert.Equal(DealStage.Won, deal.Stage);
        Assert.Equal(Now, deal.WonUtc);
    }
}
