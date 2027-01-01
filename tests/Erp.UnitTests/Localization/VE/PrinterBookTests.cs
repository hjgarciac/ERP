using Erp.DigitalPrinterSimulator;

namespace Erp.UnitTests.Localization.VE;

/// <summary>La imprenta simulada que corre aparte: se porta como una real en orden, demora y numeración.</summary>
public sealed class PrinterBookTests : IDisposable
{
    private const string Issuer = "J123456784";

    private readonly FixedClock _clock = new() { Now = new DateTimeOffset(2027, 5, 3, 14, 0, 0, TimeSpan.Zero) };
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Each_series_must_arrive_in_order_and_starts_at_one()
    {
        var book = Book();

        var early = book.Receive(Guid.NewGuid(), Invoice("FV-2"));
        early.Verdict.ShouldBe(Verdict.OutOfOrder);
        early.Messages.ShouldHaveSingleItem().ShouldContain("FV-1");

        book.Receive(Guid.NewGuid(), Invoice("FV-1")).Verdict.ShouldBe(Verdict.Received);
        book.Receive(Guid.NewGuid(), Invoice("FV-2")).Verdict.ShouldBe(Verdict.Received);
        book.Receive(Guid.NewGuid(), Invoice("B-1")).Verdict.ShouldBe(Verdict.Received, "Otra serie lleva su propia cuenta.");
        book.Receive(Guid.NewGuid(), Invoice("FV-1")).Verdict.ShouldBe(Verdict.Rejected, "Ese número ya es de otro documento.");
    }

    [Fact]
    public void Control_numbers_are_consecutive_for_the_company_whatever_the_document()
    {
        var book = Book();
        var invoice = Receive(book, Invoice("FV-1"));
        var note = Receive(book, Note("NC-1", "FV-1", invoice.ControlNumber));
        var other = Receive(book, Invoice("FV-1") with { Issuer = new("J876543213", null, null) });

        (invoice.ControlNumber, note.ControlNumber, other.ControlNumber).ShouldBe(("00-00000001", "00-00000002", "00-00000001"));
    }

    [Fact]
    public void The_control_number_takes_a_while_and_repeating_the_document_does_not_duplicate_it()
    {
        var book = Book(delaySeconds: 60);
        var id = Guid.NewGuid();

        book.Receive(id, Invoice("FV-1")).Document!.ControlNumber.ShouldBeNull();
        _clock.Now = _clock.Now.AddSeconds(59);
        book.Find(id)!.ControlNumber.ShouldBeNull();

        _clock.Now = _clock.Now.AddSeconds(1);
        book.Receive(id, Invoice("FV-1")).Document!.ControlNumber.ShouldBe("00-00000001");
        book.Latest(10).Count.ShouldBe(1);
    }

    [Fact]
    public void What_does_not_add_up_is_rejected_and_does_not_use_its_number()
    {
        var book = Book();
        var right = Invoice("FV-1");
        var amounts = right.Amounts![0];

        Rejected(right with { Lines = [new(99m)] }).ShouldContain("SIM-06");
        Rejected(right with { Amounts = [amounts with { Total = 117m }] }).ShouldContain("SIM-07");
        Rejected(right with { Customer = null }).ShouldContain("SIM-04");
        Rejected(right with { Amounts = null }).ShouldContain("SIM-05");
        Rejected(right with { Number = "FV" }).ShouldContain("SIM-03");
        Rejected(right with { Type = "09" }).ShouldContain("SIM-02");

        book.Receive(Guid.NewGuid(), right).Verdict.ShouldBe(Verdict.Received);

        string Rejected(IncomingDocument document)
        {
            var reply = book.Receive(Guid.NewGuid(), document);
            reply.Verdict.ShouldBe(Verdict.Rejected);
            return string.Join('\n', reply.Messages);
        }
    }

    [Fact]
    public void A_note_must_say_the_control_number_of_its_invoice_if_it_has_one()
    {
        var book = Book();
        Receive(book, Invoice("FV-1"));

        book.Receive(Guid.NewGuid(), Note("NC-1", "FV-1", "00-00000009")).Messages.ShouldHaveSingleItem().ShouldContain("SIM-09");
        book.Receive(Guid.NewGuid(), Invoice("NC-1") with { Type = "03" }).Messages.ShouldHaveSingleItem().ShouldContain("SIM-08");
        book.Receive(Guid.NewGuid(), Note("NC-1", "VIEJA-7", control: null)).Verdict.ShouldBe(Verdict.Received, "Puede ser anterior a la imprenta.");
    }

    [Fact]
    public void A_number_that_will_never_arrive_can_be_given_up()
    {
        var book = Book();
        Receive(book, Invoice("FV-1"));
        book.Receive(Guid.NewGuid(), Invoice("FV-3")).Verdict.ShouldBe(Verdict.OutOfOrder);

        book.Expect(PrinterBook.SeriesOf(Issuer, "01", "FV-"), 3);

        book.Receive(Guid.NewGuid(), Invoice("FV-3")).Verdict.ShouldBe(Verdict.Received);
    }

    [Fact]
    public void It_remembers_everything_after_restarting()
    {
        var id = Guid.NewGuid();
        var book = Book();
        book.Receive(id, Invoice("FV-1"));
        book.Behave(PrinterMode.Outage, 0);

        var restarted = new PrinterBook(_clock, _file);

        restarted.Mode.ShouldBe(PrinterMode.Outage);
        restarted.Find(id)!.ControlNumber.ShouldBe("00-00000001");
        Receive(restarted, Invoice("FV-2")).ControlNumber.ShouldBe("00-00000002");
    }

    private PrinterBook Book(int delaySeconds = 0)
    {
        var book = new PrinterBook(_clock, _file);
        book.Behave(PrinterMode.Normal, delaySeconds);
        return book;
    }

    private static PrintedDocument Receive(PrinterBook book, IncomingDocument document)
    {
        var id = Guid.NewGuid();
        book.Receive(id, document).Verdict.ShouldBe(Verdict.Received);
        return book.Find(id)!;
    }

    private static IncomingDocument Invoice(string number) => new(
        "01", number, new(Issuer, null, "Empresa"), new(null, "J876543213", "Cliente"), [], [new(60m), new(40m)],
        [new("VES", 100m, 0m, 116m, [new(16m)])]);

    private static IncomingDocument Note(string number, string corrects, string? control) =>
        Invoice(number) with { Type = "03", Corrects = [new(corrects, control)] };

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
