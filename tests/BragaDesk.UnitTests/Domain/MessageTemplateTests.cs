using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using BragaDesk.Infrastructure.Services;

namespace BragaDesk.UnitTests.Domain;

public sealed class MessageTemplateTests
{
    private static readonly MessageValues Values = new("Rod (Rodrick) Pennywhistle", "Acme Roofing", "Sam B", "Rivera Co", "We fix roofs.", "rivera.example");

    [Fact]
    public void Every_placeholder_is_filled_in_as_often_as_it_appears() =>
        Assert.Equal(
            "Hi Rod, I'm Sam B from Rivera Co. How is Acme Roofing? Bye Rod",
            MessageText.Fill("Hi {FirstName}, I'm {MyName} from {MyBusiness}. How is {Company}? Bye {FirstName}", Values));

    [Theory]
    [InlineData("Rod (Rodrick) Pennywhistle", "Rod")]
    [InlineData("  Ana   Lima ", "Ana")]
    [InlineData("Cher", "Cher")]
    [InlineData("(Bob) Smith", "Bob")]
    [InlineData("\"Buddy\" Hill", "Buddy")]
    [InlineData("Mary-Jo O'Neil", "Mary-Jo")]
    [InlineData("José Álvarez", "José")]
    [InlineData("Smith, John", "Smith")]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void The_first_name_is_the_first_word(string? name, string? first) => Assert.Equal(first, MessageText.FirstName(name));

    [Fact]
    public void With_no_company_its_placeholder_stays_and_is_asked_for()
    {
        var nobody = Values with { PersonName = null, Company = null };

        Assert.Equal("Hello, about {Company}", MessageText.Fill("Hi {FirstName}, about {Company}", nobody));
    }

    [Fact]
    public void Braces_in_a_name_are_not_placeholders() =>
        Assert.Equal("{MyName} and {Odd}", MessageText.Fill("{Company}", Values with { Company = "{MyName} and {Odd}" }));

    [Theory]
    [InlineData("Hi {LastName}", "{LastName} is not a placeholder")]
    [InlineData("Hi {firstname}", "{firstname} is not a placeholder")] // written exactly
    [InlineData("Hi { FirstName }", "{ FirstName } is not a placeholder")]
    [InlineData("Hi {}", "{} is not a placeholder")]
    [InlineData("Hi {FirstName", "is on its own")]
    [InlineData("Hi FirstName}", "is on its own")]
    [InlineData("Hi {{FirstName}}", "is on its own")]
    public void An_unknown_placeholder_cannot_be_saved(string text, string problem)
    {
        Assert.Contains(problem, MessageText.Problem(text));
        Assert.Throws<DomainException>(() => MessageTemplate.Create(Guid.NewGuid(), "T", MessageChannel.Email, "Hello", text));
        Assert.Throws<DomainException>(() => MessageTemplate.Create(Guid.NewGuid(), "T", MessageChannel.Email, text, "Hello"));

        var inBody = new CreateTemplateCommandValidator().Validate(new CreateTemplateCommand("T", MessageChannel.Email, "Hello", text));
        var inSubject = new CreateTemplateCommandValidator().Validate(new CreateTemplateCommand("T", MessageChannel.Email, text, "Hello"));
        Assert.Contains(problem, Assert.Single(inBody.Errors).ErrorMessage);
        Assert.Contains(problem, Assert.Single(inSubject.Errors).ErrorMessage);
    }

    [Fact]
    public void Only_an_email_has_a_subject()
    {
        var validator = new CreateTemplateCommandValidator();
        Assert.False(validator.Validate(new CreateTemplateCommand("T", MessageChannel.Email, " ", "Hi")).IsValid);
        Assert.False(validator.Validate(new CreateTemplateCommand("T", MessageChannel.LinkedIn, "Hello", "Hi")).IsValid);
        Assert.True(validator.Validate(new CreateTemplateCommand("T", MessageChannel.LinkedIn, null, "Hi {FirstName}")).IsValid);
        Assert.False(validator.Validate(new CreateTemplateCommand("T", 0, null, "Hi")).IsValid);

        var template = MessageTemplate.Create(Guid.NewGuid(), " T ", MessageChannel.Email, " Hello ", "Hi");
        Assert.Equal(("T", "Hello"), (template.Name, template.Subject));
        template.Update("T", MessageChannel.LinkedIn, "Hello", "Hi");
        Assert.Null(template.Subject);
    }

    [Fact]
    public void The_starter_templates_are_four_short_valid_ones()
    {
        var starters = new StarterTemplates().All;

        Assert.Equal(["First email", "7-day follow-up", "Last follow-up", "LinkedIn first message"], starters.Select(s => s.Name));
        Assert.Equal([MessageChannel.Email, MessageChannel.Email, MessageChannel.Email, MessageChannel.LinkedIn], starters.Select(s => s.Channel));
        Assert.All(starters, s =>
        {
            Assert.InRange(s.Body.Length, 40, 500);
            Assert.False(EmailFooter.IsAlreadyIn(s.Body, "1 Main St\nMapleton, NC 28000", AccountDefaults.OptOutSentence));
            MessageTemplate.Create(Guid.NewGuid(), s.Name, s.Channel, s.Subject, s.Body);
        });
    }
}
