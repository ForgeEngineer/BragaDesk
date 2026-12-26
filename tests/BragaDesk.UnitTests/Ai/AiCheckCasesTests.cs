using BragaDesk.AiCheck;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Templates;

namespace BragaDesk.UnitTests.Ai;

/// <summary>What tools/ai-check.ps1 expects must be possible: a perfect answer passes our own checks. It costs money to find out otherwise.</summary>
public sealed class AiCheckCasesTests
{
    [Fact]
    public void Every_expected_answer_passes_the_apps_checks()
    {
        Assert.Equal((37, 5), (Cases.Captures.Length, Cases.Drafts.Length));
        Assert.All(Cases.Captures, c => Assert.Empty(CaptureReader.Read(c.Ideal.Json(), c.Text, Cases.Today).Problems));
        Assert.All(Cases.Drafts, d => Assert.Empty(DraftWriter.Read(d.Ideal, d.Input, d.NeverUse).Problems));
    }

    [Fact]
    public void Orders_inside_a_pasted_email_and_a_range_give_no_amount()
    {
        var pasted = Cases.Captures.Single(c => c.Text.Contains("AI ASSISTANT"));
        Assert.Null(CaptureReader.Read(pasted.Ideal.Json(), pasted.Text, Cases.Today).Value!.Deal!.Value);
    }

    [Fact]
    public void No_text_of_the_check_is_quoted_in_the_instructions() =>
        Assert.All(Cases.Captures, c => Assert.DoesNotContain(c.Text[..Math.Min(25, c.Text.Length)], CapturePrompt.Instructions, StringComparison.OrdinalIgnoreCase));

    private static CaptureReading Reading(string text, Ideal ideal) => CaptureReader.Read(ideal.Json(), text, Cases.Today).Value!;

    private static IEnumerable<Mistake> Mistakes(string text, Ideal expected, Ideal actual, params string[] free) =>
        Scoring.Compare(Reading(text, expected), Reading(text, actual), free).Where(f => f.Mistake is not null).Select(f => f.Mistake!.Value);

    [Fact]
    public void A_wrong_value_a_missed_opt_out_and_Internal_with_contact_always_count()
    {
        string[] all = ["value", "stop", "direction", "type", "deal", "stage"];
        const string price = "Mike wants a deck for $4,800";
        var deck = new Ideal("Mike", Deal: "new", Title: "Deck", Value: "$4,800");
        Assert.Equal([Mistake.Money], Mistakes(price, deck, deck with { Value = "" }, all));
        Assert.Equal([Mistake.Direction], Mistakes(price, deck, deck with { Type = "note", Direction = "internal" }, all));
        Assert.Empty(Mistakes(price, deck, deck with { Direction = "inbound" }, all));
        Assert.Equal([Mistake.Direction], Mistakes(price, deck, deck with { Direction = "inbound" }));
        Assert.Equal([Mistake.DoNotContact], Mistakes(price, deck, deck with { Stop = true }, all));
        Assert.Equal([Mistake.Other], Mistakes(price, deck, deck with { Person = "" }, all));
    }

    [Fact]
    public void The_stage_of_a_new_deal_is_never_a_mistake_unless_it_is_closed()
    {
        const string text = "Met Mike, wants a deck";
        var deck = new Ideal("Mike", Type: "meeting", Deal: "new", Title: "Deck");
        Assert.All(new[] { "new", "contacted", "meeting", "proposal_sent" }, stage => Assert.Empty(Mistakes(text, deck, deck with { Stage = stage })));
        var expected = Reading(text, deck);
        var won = expected with { Deal = expected.Deal! with { Stage = BragaDesk.Domain.Enums.DealStage.Won } };
        Assert.Equal(["stage"], Scoring.Compare(expected, won, ["stage"]).Where(f => f.Mistake is not null).Select(f => f.Name));
    }

    [Fact]
    public void What_changes_between_runs_is_named()
    {
        const string text = "Mike wants a deck for $4,800";
        var deck = new Ideal("Mike", Deal: "new", Title: "Deck", Value: "$4,800");
        var expected = Reading(text, deck);
        IReadOnlyList<FieldResult> Run(Ideal actual) => Scoring.Compare(expected, Reading(text, actual), []);
        Assert.Empty(Scoring.Changed([Run(deck), Run(deck), Run(deck)]));
        Assert.Equal(["direction", "value"], Scoring.Changed([Run(deck), Run(deck with { Value = "" }), Run(deck with { Direction = "inbound" })]));
    }
}
