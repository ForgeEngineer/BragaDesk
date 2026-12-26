using System.Globalization;
using BragaDesk.Domain.Capture;

namespace BragaDesk.UnitTests.Capture;

public sealed class MoneyAndVerbatimTests
{
    [Theory]
    [InlineData("$4,800", "4800")]
    [InlineData("$ 4,800.50", "4800.50")]
    [InlineData("around $4800", "4800")]
    [InlineData("4,800 dollars", "4800")]
    [InlineData("4800", "4800")]
    [InlineData("USD 4,800", "4800")]
    [InlineData("8k", "8000")]
    [InlineData("8 K", "8000")]
    [InlineData("$8.5k", "8500")]
    [InlineData("4.85k", "4850")]
    [InlineData("8 grand", "8000")]
    [InlineData("12 thousand", "12000")]
    [InlineData("$1.2m", "1200000")]
    [InlineData("1.5 million", "1500000")]
    [InlineData("$80", "80")]
    [InlineData("80 bucks", "80")]
    [InlineData("five thousand dollars", "5000")]
    [InlineData("five thousand", "5000")]
    [InlineData("a thousand", "1000")]
    [InlineData("forty-eight hundred", "4800")]
    [InlineData("twelve hundred", "1200")]
    [InlineData("four and a half thousand", "4500")]
    [InlineData("five thousand two hundred and fifty dollars", "5250")]
    [InlineData("twenty five grand", "25000")]
    [InlineData("one hundred thousand", "100000")]
    [InlineData("fifty dollars", "50")]
    [InlineData("of five thousand dollars", "5000")]
    [InlineData("some five thousand dollars", "5000")]
    [InlineData("5 mil dólares", "5000")]
    [InlineData("unos 15 mil", "15000")]
    [InlineData("cinco mil dólares", "5000")]
    [InlineData("casi quince mil dólares", "15000")]
    [InlineData("treinta y cinco mil", "35000")]
    [InlineData("mil quinientos dólares", "1500")]
    [InlineData("dos mil ochocientos cincuenta", "2850")]
    [InlineData("quinientos dólares", "500")]
    [InlineData("mil dólares", "1000")]
    [InlineData("un millón de dólares", "1000000")]
    public void Every_way_to_write_one_amount(string words, string expected)
    {
        var value = decimal.Parse(expected, CultureInfo.InvariantCulture);
        Assert.Equal(value, MoneyWords.Read(words, $"Talked to Mike, budget {words}, wants it soon."));
        Assert.Equal(value, MoneyWords.Read(words, $"Roof repair - {words}"));
    }

    [Theory]
    [InlineData("$4.800")]                    // four eighty or four thousand eight hundred?
    [InlineData("$12,5")]
    [InlineData("$4,80")]
    [InlineData("€4,800")]
    [InlineData("4,800 euros")]
    [InlineData("20%")]
    [InlineData("4,800 sq ft")]
    [InlineData("$4,000-$5,000")]
    [InlineData("$4,000 - 5,000")]
    [InlineData("4-5k")]
    [InlineData("$4,000 to $5,000")]
    [InlineData("4 or 5 thousand")]
    [InlineData("between $4,000 and $5,000")]
    [InlineData("five or six thousand")]
    [InlineData("a few thousand")]
    [InlineData("a couple thousand")]
    [InlineData("half a million")]
    [InlineData("2")]
    [InlineData("two")]
    [InlineData("a lot")]
    [InlineData("")]
    [InlineData("704-555-0142")]
    [InlineData("a quarter of a million")]
    [InlineData("5 or maybe 7 thousand")]
    [InlineData("from $4,000 up to $5,000")]
    [InlineData("entre 5 y 7 mil dólares")]
    [InlineData("entre cinco y siete mil dólares")]
    [InlineData("de 5 a 7 mil")]
    [InlineData("un par de mil dólares")]
    [InlineData("4,800 pesos")]
    [InlineData("mil gracias")]
    public void Vague_ranges_and_badly_written_amounts_are_left_empty(string words) =>
        Assert.Null(MoneyWords.Read(words, $"Talked to Mike, budget {words}, wants it soon."));

    [Theory]
    [InlineData("around")]
    [InlineData("about")]
    [InlineData("roughly")]
    [InlineData("close to")]
    [InlineData("maybe")]
    [InlineData("up to")]
    [InlineData("almost")]
    [InlineData("alrededor de")]
    public void An_approximate_amount_is_the_amount(string about)
    {
        foreach (var (words, value) in new[] { ("$4,800", 4800m), ("8k", 8000m), ("fifteen thousand dollars", 15000m) })
        {
            var text = $"Talked to Mike, wants a deck, budget {about} {words}.";
            Assert.Equal(value, MoneyWords.Read($"{about} {words}", text));
            Assert.Equal(value, MoneyWords.Read(words, text));
            Assert.Equal(value, MoneyWords.OnlyPrice(text));
        }
    }

    [Theory]
    [InlineData("the $2,000 deposit is paid")]
    [InlineData("he left a deposit of $2,000")]
    [InlineData("deposit: $2,000")]
    [InlineData("paid the deposit, $2,000")]
    [InlineData("The deposit for the roof was about $2,000.")]
    [InlineData("$2,000 for the deposit")]
    [InlineData("two thousand dollars as a deposit")]
    [InlineData("$2,000 job deposit")]
    [InlineData("a down payment of $2,000")]
    [InlineData("$2,000 downpayment")]
    [InlineData("a partial payment of 2k")]
    [InlineData("the second payment of $2,000 arrived")]
    [InlineData("he paid $2,000 so far")]
    [InlineData("$2,000 has been paid")]
    [InlineData("$2,000 up front")]
    [InlineData("a $2,000 retainer")]
    [InlineData("first installment is $2,000")]
    [InlineData("still owes $2,000")]
    [InlineData("the balance is $2,000")]
    [InlineData("sent the invoice for $2,000")]
    [InlineData("invoiced Acme $2,000 for the repair")]
    [InlineData("the $2,000 invoice")]
    [InlineData("wants a refund of $2,000")]
    [InlineData("refunded $2,000")]
    [InlineData("a $2,000 discount")]
    [InlineData("a discount of $2,000 on the job")]
    [InlineData("wants $2,000 off")]
    [InlineData("a $2,000 fee")]
    [InlineData("the permit fee is $2,000")]
    [InlineData("$2,000 an hour")]
    [InlineData("$2,000 per hour")]
    [InlineData("$2,000 / hour")]
    [InlineData("my hourly rate is $2,000")]
    [InlineData("$2,000 a month")]
    [InlineData("un anticipo de $2,000")]
    [InlineData("pagó un depósito de 2 mil dólares")]
    [InlineData("un descuento de dos mil dólares")]
    [InlineData("2 mil dólares por hora")]
    [InlineData("la factura de $2,000")]
    public void A_part_payment_a_discount_or_a_rate_is_never_the_price(string words)
    {
        var text = $"Phone call from Glenn: {words}";
        Assert.Contains(2000m, MoneyWords.All(text));
        Assert.Null(MoneyWords.Read("$2,000", text));
        Assert.Null(MoneyWords.Read(words, text));
        Assert.Null(MoneyWords.OnlyPrice(text));
        Assert.True(MoneyWords.IsPartOnly("$2,000", text));
    }

    [Theory]
    [InlineData("The price is $9,500 with a $2,000 deposit")]
    [InlineData("$9,500, he paid the deposit already")]
    [InlineData("Paid the deposit and the budget is $9,500")]
    [InlineData("Paid the deposit. $9,500 for the whole roof")]
    [InlineData("Asked for a discount on the $9,500 quote")]
    [InlineData("The deposit for the $9,500 job is late")]
    [InlineData("After the discount it is $9,500")]
    [InlineData("With no deposit, $9,500")]
    [InlineData("$9,500 before the discount")]
    [InlineData("$9,500 plus fees")]
    [InlineData("$9,500 including the permit fee")]
    [InlineData("He can pay $9,500")]
    [InlineData("$9,500 to be paid in May")]
    [InlineData("Budget $9,500, and an invoice for $300 is open")]
    [InlineData("Quoted $9,500 and he got a $500 discount")]
    [InlineData("The $9,500 quote is for the deposit-free plan")]
    [InlineData("$2,000 deposit, $9,500 total")]
    public void The_price_next_to_a_deposit_stays_the_price(string text) => Assert.Equal(9500m, MoneyWords.Read("$9,500", text));

    [Theory]
    [InlineData("Mike wants a roof for around $4,800", 4800)]
    [InlineData("Mike, 4,800 dollars. Yes, 4,800!", 4800)]
    [InlineData("Budget is 4800", 4800)]
    [InlineData("Needs 2 or 3 rooms done for $4,800", 4800)]
    [InlineData("Wants it by 3/15 for $4,800, call 704-555-0142", 4800)]
    [InlineData("Hablé con Rosa, unos 5 mil dólares", 5000)]
    [InlineData("$4,800 or $5,200", null)]
    [InlineData("$4,800 for the roof, $300 deposit", null)]           // two amounts
    [InlineData("4-5k", null)]
    [InlineData("4-5k, and $900 for the permit", null)]
    [InlineData("between $4,000 and $5,000", null)]
    [InlineData("The house is at 1420 Oak Street", null)]
    [InlineData("Started in 2019, wants 300 flyers", null)]
    [InlineData("It is two hundred feet long", null)]
    [InlineData("five thousand square feet", null)]
    [InlineData("$4.800", null)]
    [InlineData("Talked to Mike", null)]
    public void The_only_amount_is_asked_about(string text, int? expected) => Assert.Equal(expected, MoneyWords.OnlyPrice(text));

    [Theory]
    [InlineData("Pinecrest", "From: Karen Lowe <karen@pinecrest.example>", false)]
    [InlineData("karen", "write to karen@pinecrest.example", false)]
    [InlineData("Pinecrest", "see www.pinecrest.example", false)]
    [InlineData("Pinecrest", "see https://pinecrest.example/pinecrest/about", false)]
    [InlineData("Pinecrest", "their site is pinecrest.com", false)]
    [InlineData("Pinecrest", "Karen at Pinecrest, karen@pinecrest.example", true)]
    [InlineData("Hank", "At Hank's shop", true)]
    public void A_name_is_never_read_out_of_an_address(string name, string text, bool isThere) => Assert.Equal(isThere, Verbatim.HasName(text, name));

    [Theory]
    [InlineData("From: Karen Lowe <karen@pinecrest.example>\nHi", "karen@pinecrest.example")]
    [InlineData("See below.\r\n\r\n> *From:* karen@pinecrest.example\r\nTo: me@x.example", "karen@pinecrest.example")]
    [InlineData("De: Luz <luz@cafe.example>", "luz@cafe.example")]
    [InlineData("To: Karen <karen@pinecrest.example>", null)]
    [InlineData("Email from karen@pinecrest.example", null)]
    [InlineData("From: Karen Lowe", null)]
    public void The_sender_is_in_the_From_line(string text, string? sender) => Assert.Equal(sender, Verbatim.Sender(text));

    [Theory]
    [InlineData("a.")]
    [InlineData("a-")]
    [InlineData("1,")]
    [InlineData("$1 - ")]
    [InlineData("$5 deposit ")]
    [InlineData("five thousand ")]
    [InlineData("not a ")]
    [InlineData("sent a ")]
    public void The_longest_text_is_read_fast_whatever_is_in_it(string piece)
    {
        var text = string.Concat(Enumerable.Repeat(piece, 4_000 / piece.Length));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        MoneyWords.OnlyPrice(text);
        Verbatim.HasName(text, "x");
        Verbatim.Sender(text);
        ContactWords.Read(text);
        AnswerWords.NotNow(text);
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
    }

    // The rule of the whole feature: the AI may not bring an amount the person did not write.
    [Theory]
    [InlineData("$4,800", "Talked to Mike, wants the roof repair.")]
    [InlineData("$4,800", "Talked to Mike, budget around $4,900.")]
    [InlineData("$800", "Talked to Mike, budget around $4,800.")]     // a piece of the real amount
    [InlineData("$4,000", "Budget is $4,000 to $5,000.")]             // one end of a range
    [InlineData("$4,800", "His number is 4800-555.")]
    [InlineData("$5,000", "Budget 4,800 plus tax")]
    public void An_amount_that_is_not_in_the_text_is_refused(string words, string text) => Assert.Null(MoneyWords.Read(words, text));

    [Fact]
    public void The_same_amount_written_another_way_is_the_same_amount() =>
        Assert.Equal(8000m, MoneyWords.Read("$8,000", "wants it done for 8k"));

    [Fact]
    public void Two_amounts_in_the_words_are_not_one() => Assert.Null(MoneyWords.Read("$4,800 or maybe $500 more", "It was $4,800 or maybe $500 more"));

    [Theory]
    [InlineData("704-555-0142", "new number 704-555-0142.", true)]
    [InlineData("(704) 555-0142", "call (704) 555-0142 now", true)]
    [InlineData("704-555-0142", "new number 7045550142", false)]     // not as written
    [InlineData("704-555-0142", "new number 704-555-01423", false)]  // cut out of a longer one
    [InlineData("555", "555", false)]
    public void Phones_must_be_exactly_in_the_text(string phone, string text, bool isThere) => Assert.Equal(isThere ? phone : null, Verbatim.Phone(text, phone));

    [Theory]
    [InlineData("mike@acme.example", "Write to mike@acme.example.", true)]
    [InlineData("mike@acme.example", "Write to <mike@acme.example>", true)]
    [InlineData("mike@acme.example", "Write to bigmike@acme.example", false)]
    [InlineData("mike@acme.exam", "Write to mike@acme.example", false)]
    [InlineData("mike at acme", "Write to mike at acme", false)]
    [InlineData("Mike@acme.example", "Write to mike@acme.example", false)]
    public void Emails_must_be_exactly_in_the_text(string email, string text, bool isThere) => Assert.Equal(isThere ? email : null, Verbatim.Email(text, email));

    [Theory]
    [InlineData("mike", "Talked to Mike.", true)]
    [InlineData("O'Brien", "Talked to O’Brien today", true)]
    [InlineData("Mike Johnson", "Talked to Mike", false)]
    [InlineData("Mik", "Talked to Mike", false)]
    [InlineData(" ", "Talked to Mike", false)]
    public void Words_must_be_whole_words_of_the_text(string words, string text, bool isThere) => Assert.Equal(isThere, Verbatim.HasWords(text, words));
}
