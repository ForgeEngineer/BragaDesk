using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Mail;
using MimeKit;

namespace BragaDesk.UnitTests.Replies;

/// <summary>Complete messages, as the mail programs write them (<c>Samples/*.eml</c>): what is read from each of them.</summary>
public sealed class ReplySamplesTests
{
    private const string OurId = "0198f0aa11112222333344445555666a@rivera.example";

    [Theory]
    [InlineData("gmail-reply", "Sounds good, can you call me on Tuesday?")]
    [InlineData("gmail-wrapped-attribution", "Yes please.")]
    [InlineData("gmail-spanish", "Me interesa, ¿cuánto cuesta?")]
    [InlineData("outlook-reply", "Good morning Sam,\n\nWho built your café page? We may need something similar.\n\nAndrea Smith\nOffice Manager")]
    [InlineData("outlook-spanish", "Perfecto, el martes está bien.")]
    [InlineData("iphone-reply", "Ok let’s talk Friday\n\nSent from my iPhone")]
    public void What_they_wrote_is_apart_from_what_they_quoted(string sample, string written)
    {
        var (headers, text, _) = Read(sample);

        Assert.Equal(written, text.NewText);
        Assert.Contains("no thanks", text.EarlierText);
        Assert.Equal([OurId], headers.Answers);
        Assert.Equal("andrea@cobblewick.example", headers.FromAddress);
        Assert.Equal(["me@rivera.example"], headers.To);
        Assert.False(AutomaticMail.Is(headers));

        // Our own footer says "no thanks" under every one of these: it must never opt anybody out.
        Assert.Equal(Refusal.None, Judge(text));
    }

    [Theory]
    [InlineData("gmail-no-thanks", Refusal.Clear)]
    [InlineData("gmail-no-gracias", Refusal.Clear)]
    [InlineData("iphone-stop", Refusal.Clear)]
    [InlineData("gmail-unclear", Refusal.Unclear)]
    public void A_no_is_found_in_what_they_wrote(string sample, Refusal expected) => Assert.Equal(expected, Judge(Read(sample).Text));

    [Theory]
    [InlineData("stop", Refusal.Clear)]
    [InlineData("Unsubscribe", Refusal.Clear)]
    [InlineData("STOP!!", Refusal.Clear)]
    [InlineData("Hi Sam,\nNo thank you.\nBest regards,\nAndrea", Refusal.Clear)]
    [InlineData("No me interesa, gracias", Refusal.Clear)]
    [InlineData("Not interested right now, maybe next year", Refusal.Unclear)]
    [InlineData("No gracias, pero llámame en marzo", Refusal.Unclear)]
    [InlineData("We had to stop the project. Can you help?", Refusal.None)]
    [InlineData("No, thanks to you we found it! Let's talk.", Refusal.Unclear)]
    [InlineData("Thanks! Tuesday works", Refusal.None)]
    [InlineData("", Refusal.None)]
    public void Only_a_whole_no_is_clear(string text, Refusal expected) =>
        Assert.Equal(expected, RefusalWords.Judge(text, null, ["Andrea Smith"]));

    [Fact]
    public void Out_of_office_is_automatic()
    {
        var (headers, text, _) = Read("out-of-office");
        Assert.True(AutomaticMail.Is(headers));
        Assert.False(headers.IsDeliveryReport);
        Assert.Equal("I am out of the office until January 4.", text.NewText);

        Assert.True(AutomaticMail.Is(new MailHeaders { Subject = "Respuesta automática: Su sitio" }));
        Assert.False(AutomaticMail.Is(new MailHeaders { Subject = "Re: Out of office next week?" }));
        Assert.False(AutomaticMail.Is(new MailHeaders { AutoSubmitted = "no" }));
    }

    [Theory]
    [InlineData("bounce-permanent", true, true)]
    [InlineData("bounce-full", true, false)]
    [InlineData("bounce-delayed", false, false)]
    public void A_delivery_report_names_our_message_and_says_whether_it_is_for_good(string sample, bool permanent, bool wrongAddress)
    {
        var (headers, _, report) = Read(sample);
        Assert.True(headers.IsDeliveryReport);
        Assert.NotNull(report);
        Assert.Equal([OurId], report.MessageIds);
        Assert.Equal((permanent, wrongAddress), (report.IsPermanent, report.IsWrongAddress));
    }

    [Fact]
    public void Html_only_becomes_text_with_the_quote_apart()
    {
        var text = Read("html-only").Text;
        Assert.Equal("Yes, Tuesday works.\n\nSee our map (https://cobblewick.example/map)\n\nAndrea", text.NewText);
        Assert.Contains("> Hi Andrea,", text.EarlierText);
        Assert.Equal(Refusal.None, Judge(text));
    }

    [Fact]
    public void Dangerous_html_leaves_only_its_words()
    {
        var text = Read("html-dangerous").Text;
        Assert.Equal("Hello\n\nclick here cobblewick.example (https://evil.example/login)\n<script>as text</script> invisible", text.NewText);
        Assert.Null(text.EarlierText);
        Assert.DoesNotContain("track.example", text.NewText);
    }

    [Fact]
    public void Broken_encodings_are_read_as_well_as_possible()
    {
        var (headers, text, _) = Read("broken-charset");
        Assert.Equal("Mañana está bien", text.NewText);
        Assert.Equal(("José Núñez", "Re: Mañana"), (headers.FromName, headers.Subject));
        Assert.Equal("Tuesday is fine.", Read("unknown-charset").Text.NewText);
    }

    [Fact]
    public void Of_an_attachment_only_the_name_is_kept()
    {
        var text = Read("attachment").Text;
        Assert.Equal("Here is the plan.", text.NewText);
        Assert.Equal(["floor plan.pdf"], text.Files);
    }

    [Fact]
    public void A_very_long_message_is_cut_and_says_so()
    {
        var received = ReceivedEmail.Create(
            Guid.NewGuid(), Guid.NewGuid(), "x@y", MailKind.Reply, DateTime.UtcNow, null, "a@b.example", "Re: x", null,
            new MailText(new string('a', ReceivedEmail.TextMaxLength + 1), null, [], false));
        Assert.True(received.IsCut);
        Assert.Equal(ReceivedEmail.TextMaxLength, received.NewText.Length);
    }

    private static Refusal Judge(MailText text) => RefusalWords.Judge(text.NewText, null, ["Andrea Smith"]);

    private static (MailHeaders Headers, MailText Text, DeliveryReport? Report) Read(string sample) =>
        MailContent.Read(MimeMessage.Load(Path.Combine(AppContext.BaseDirectory, "Replies", "Samples", sample + ".eml")));
}
