using BragaDesk.Domain.Capture;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Capture;

public sealed class ContactAndAnswerWordsTests
{
    [Theory]
    [InlineData("Sent Omar the proposal today")]
    [InlineData("called Dana, no answer")]
    [InlineData("No answer, left a message")]
    [InlineData("I told her the price")]
    [InlineData("Yesterday I called Dana")]
    [InlineData("Just emailed the contract")]
    [InlineData("Finally delivered the samples to Grace")]
    [InlineData("Told Mike it will take a week")]
    [InlineData("Proposal sent to Omar")]
    [InlineData("Quoted Faye $6,400")]
    [InlineData("Asked Mike for photos")]
    [InlineData("we visited the shop")]
    [InlineData("Hablé con Marta")]
    [InlineData("Envié la propuesta")]
    [InlineData("Called a company called Bluebird")]
    public void What_I_did_is_outbound(string text) => Assert.Equal(new ContactEvidence(ActivityDirection.Outbound, ActivityDirection.Outbound), ContactWords.Read(text));

    [Theory]
    [InlineData("Tom accepted the quote!")]
    [InlineData("tom said yes")]
    [InlineData("Pete said take us off your list")]
    [InlineData("he asked for a discount")]
    [InlineData("Priya emailed, budget is 8k")]
    [InlineData("Ana just called")]
    [InlineData("She finally replied")]
    [InlineData("Asked me to wait")]
    [InlineData("Accepted the quote!")]
    [InlineData("Quote accepted")]
    [InlineData("Lisa at Fern Hollow Spa went with someone else")]
    [InlineData("Helen from Oakline Dental called")]
    [InlineData("Phone call from Glenn: all good")]
    [InlineData("Heard back from Glenn")]
    [InlineData("Got an email, they are happy")]
    [InlineData("His wife refused")]
    [InlineData("Gloria returned my call")]
    [InlineData("Marta aceptó el presupuesto")]
    [InlineData("Esteban llamó")]
    public void What_they_did_is_inbound(string text) => Assert.Equal(new ContactEvidence(ActivityDirection.Inbound, ActivityDirection.Inbound), ContactWords.Read(text));

    [Theory]
    [InlineData("Called Ana and she said yes", ActivityDirection.Outbound)]
    [InlineData("Ana called, I told her Friday", ActivityDirection.Inbound)]
    [InlineData("Called Tom, accepted the quote", ActivityDirection.Outbound)]
    [InlineData("From: Karen <k@x.example>\nI called you and sent the plans", ActivityDirection.Inbound)]
    public void When_both_act_only_the_first_is_known(string text, ActivityDirection first) => Assert.Equal(new ContactEvidence(first, null), ContactWords.Read(text));

    [Theory]
    [InlineData("Follow up with Nora soon about the invoice")]
    [InlineData("Send her the proposal by Friday")]
    [InlineData("Call Mike tomorrow")]
    [InlineData("Need to ask Ana about the roof")]
    [InlineData("Meeting with Irene tomorrow, bring samples")]
    [InlineData("Carlos has a new number, 704-555-0142")]
    [InlineData("Never heard from Glenn")]
    [InlineData("Ed never called")]
    [InlineData("His old contractor left the job half done")]
    [InlineData("A company called Bluebird opened nearby")]
    [InlineData("He wants to be called on Friday")]
    public void A_plan_or_a_fact_is_no_contact(string text) => Assert.Equal(new ContactEvidence(null, null), ContactWords.Read(text));

    [Theory]
    [InlineData("Ruth isn't interested right now", "right now")]
    [InlineData("They like the idea but not now", "now")]
    [InlineData("Can’t do it this year", "this year")]
    [InlineData("Said no for now", "for now")]
    [InlineData("Not ready yet.", "Not ready yet")]
    [InlineData("This month is no good", "This month")]
    [InlineData("Por ahora no", "Por ahora no")]
    [InlineData("Not interested", null)]
    [InlineData("He said no", null)]
    [InlineData("Not now, they went with someone else", null)]
    [InlineData("Never call me again, not now, not ever", null)]
    [InlineData("Wants it done right now", null)]
    [InlineData("Wants a fence, not sure yet", null)]
    [InlineData("Talked to Mike, wants a quote by Friday", null)]
    public void Not_now_is_not_a_no(string text, string? words) => Assert.Equal(words, AnswerWords.NotNow(text));

    [Theory]
    [InlineData(DealStage.New, "x", true)]
    [InlineData(DealStage.Contacted, "x", true)]
    [InlineData(DealStage.Meeting, "Met with Ana", true)]
    [InlineData(DealStage.Meeting, "Called Ana", false)]
    [InlineData(DealStage.ProposalSent, "Sent Omar the proposal", true)]
    [InlineData(DealStage.ProposalSent, "Quote was sent", true)]
    [InlineData(DealStage.ProposalSent, "Envié la cotización", true)]
    [InlineData(DealStage.ProposalSent, "Wants a quote by Friday", false)]
    [InlineData(DealStage.Won, "Accepted the quote", false)]
    [InlineData(DealStage.Lost, "Said no", false)]
    public void A_new_deal_starts_where_the_text_says(DealStage stage, string text, bool can) => Assert.Equal(can, AnswerWords.CanStartIn(stage, text));
}
