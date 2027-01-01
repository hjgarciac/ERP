using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Localization;

/// <summary>Qué sigue después de cada respuesta. Lo que importa: nunca enviar dos veces algo que pudo haber llegado.</summary>
public sealed class FiscalSubmissionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static readonly FiscalSchedule Schedule =
        new(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1));

    private readonly FiscalSubmission _submission =
        FiscalSubmission.Create(Guid.NewGuid(), Guid.NewGuid(), "sales", Guid.NewGuid(), "sales.invoice", "FV-1", Now, 1, Now);

    [Fact]
    public void Before_calling_it_is_already_written_that_it_may_arrive()
    {
        Send();

        (_submission.Status, _submission.MayHaveArrived, _submission.IsInFlight, _submission.Attempts)
            .ShouldBe((FiscalSubmissionStates.Sending, true, true, 1));
        _submission.NextAttemptAt.ShouldBe(Now + Schedule.Lease);
        _submission.SentPayload()!.Content.ToArray().ShouldBe([1, 2, 3]);
    }

    /// <summary>Hay proveedores que exigen recibirlos en orden de numeración.</summary>
    [Fact]
    public void One_that_must_wait_its_turn_is_sent_again_and_is_not_an_outage()
    {
        Send();
        Answer(FiscalOutcome.Postponed);

        (_submission.Status, _submission.MayHaveArrived, _submission.IsInFlight, _submission.FailingSince)
            .ShouldBe((FiscalSubmissionStates.Queued, false, false, null));
        _submission.NextAttemptAt.ShouldBe(Now + Schedule.RetryBase);
        _submission.SentPayload().ShouldNotBeNull();
        _submission.NeedsContingency(Schedule, Now.AddDays(1)).ShouldBeFalse();
    }

    [Fact]
    public void Accepted_waits_until_the_document_shows_it()
    {
        Send();
        Answer(FiscalOutcome.Accepted, "validate");

        (_submission.IsSettled, _submission.IsInFlight, _submission.DueTransition).ShouldBe((true, true, "validate"));
        _submission.NextAttemptAt.ShouldNotBeNull();

        _submission.TransitionApplied();
        (_submission.IsInFlight, _submission.DueTransition, _submission.NextAttemptAt).ShouldBe((false, null, null));
    }

    [Fact]
    public void Accepted_keeps_what_the_provider_returned_and_its_definitive_code()
    {
        Send();
        _submission.Record(
            new FiscalResponse(FiscalOutcome.Accepted, null, "t", []) { Receipt = new FiscalReceipt(null, "qr", "application/xml", new byte[] { 9 }) },
            Schedule, Now);
        (_submission.UniqueCode, _submission.QrContent, _submission.ReceiptType).ShouldBe(("code", "qr", "application/xml"));
        _submission.Receipt.ShouldBe([9]);

        _submission.Record(
            new FiscalResponse(FiscalOutcome.Accepted, null, "t", []) { Receipt = new FiscalReceipt("final", null, "application/xml", default) }, Schedule, Now);
        _submission.UniqueCode.ShouldBe("final");
    }

    [Fact]
    public void It_keeps_the_control_number_and_the_details_only_if_the_provider_gives_them()
    {
        Send();
        _submission.Record(
            new FiscalResponse(FiscalOutcome.Accepted, null, "t", []) { Receipt = new FiscalReceipt(null, null, "text/plain", default) }, Schedule, Now);
        (_submission.ControlNumber, _submission.ReceiptDetails, _submission.ReadReceiptDetails().Count).ShouldBe((null, null, 0));

        var receipt = new FiscalReceipt(null, null, "text/plain", default)
        {
            ControlNumber = "00-00000001", Details = new Dictionary<string, string> { ["printer"] = "Imprenta" },
        };
        _submission.Record(new FiscalResponse(FiscalOutcome.Accepted, null, "t", []) { Receipt = receipt }, Schedule, Now);
        (_submission.ControlNumber, _submission.ReadReceiptDetails()["printer"]).ShouldBe(("00-00000001", "Imprenta"));
    }

    [Fact]
    public void Rejected_takes_the_messages_as_the_reason()
    {
        Send();
        _submission.Record(new FiscalResponse(FiscalOutcome.Rejected, "reject", "t", ["Uno", new string('x', 3000)]), Schedule, Now);

        _submission.Status.ShouldBe(FiscalSubmissionStates.Rejected);
        _submission.DueReason!.ShouldStartWith("Uno");
        (_submission.DueReason!.Length, _submission.Messages!.Length).ShouldBe((500, FiscalSubmission.MessagesMaxLength));
    }

    [Theory]
    [InlineData(FiscalOutcome.NoResponse, FiscalSubmissionStates.Uncertain, true)]
    [InlineData(FiscalOutcome.Pending, FiscalSubmissionStates.Pending, true)]
    [InlineData(FiscalOutcome.Unavailable, FiscalSubmissionStates.Queued, false)]
    public void Only_a_certain_failure_to_deliver_lets_it_be_sent_again(FiscalOutcome outcome, string status, bool mayHaveArrived)
    {
        Send();
        Answer(outcome);

        (_submission.Status, _submission.MayHaveArrived).ShouldBe((status, mayHaveArrived));
        _submission.NextAttemptAt.ShouldBe(Now + Schedule.RetryBase);
    }

    [Fact]
    public void A_process_that_died_while_sending_is_asked_about_and_an_unavailable_provider_does_not_clear_the_doubt()
    {
        Send();
        _submission.Recover();
        Answer(FiscalOutcome.Unavailable);

        (_submission.Status, _submission.MayHaveArrived).ShouldBe((FiscalSubmissionStates.Uncertain, true));
    }

    [Fact]
    public void An_error_when_asking_does_not_clear_the_doubt_but_one_when_sending_does()
    {
        Send();
        _submission.Refuse(new Error("x", "x"));
        (_submission.Status, _submission.MayHaveArrived, _submission.NextAttemptAt).ShouldBe((FiscalSubmissionStates.Failed, false, null));

        _submission.Resume(Now);
        Send();
        Answer(FiscalOutcome.NoResponse);
        _submission.Refuse(new Error("x", "x"));
        (_submission.Status, _submission.MayHaveArrived).ShouldBe((FiscalSubmissionStates.Failed, true));

        _submission.Resume(Now);
        (_submission.Status, _submission.MayHaveArrived, _submission.ConnectionId is null).ShouldBe((FiscalSubmissionStates.Uncertain, true, false));
    }

    [Fact]
    public void If_the_provider_does_not_have_it_the_same_content_is_sent_at_once()
    {
        Send();
        Answer(FiscalOutcome.NoResponse);
        Answer(FiscalOutcome.NotFound);

        (_submission.Status, _submission.MayHaveArrived, _submission.NextAttemptAt).ShouldBe((FiscalSubmissionStates.Queued, false, Now));
        _submission.SentPayload().ShouldNotBeNull();
    }

    [Fact]
    public void Each_wait_doubles_up_to_the_maximum()
    {
        Enumerable.Range(1, 8).Select(n => Schedule.Delay(n).TotalSeconds).ShouldBe([30, 60, 120, 240, 480, 960, 1800, 1800]);
        Schedule.Delay(int.MaxValue).ShouldBe(Schedule.RetryMax);
        Schedule.Delay(0).ShouldBe(Schedule.RetryBase);
    }

    [Fact]
    public void Contingency_starts_when_the_provider_has_been_unreachable_long_enough_and_only_once()
    {
        Send();
        Answer(FiscalOutcome.Unavailable);
        _submission.NeedsContingency(Schedule, Now.AddMinutes(59)).ShouldBeFalse();
        _submission.NeedsContingency(Schedule, Now.AddMinutes(60)).ShouldBeTrue();

        _submission.EnterContingency("enter_contingency");
        _submission.NeedsContingency(Schedule, Now.AddDays(1)).ShouldBeFalse();
        _submission.TransitionApplied();
        _submission.NextAttemptAt.ShouldNotBeNull("Se sigue intentando.");
    }

    [Fact]
    public void A_document_being_processed_is_not_in_contingency_however_long_it_takes()
    {
        Send();
        Answer(FiscalOutcome.Pending);

        _submission.NeedsContingency(Schedule, Now.AddDays(3)).ShouldBeFalse();
    }

    [Fact]
    public void Resuming_something_never_delivered_builds_it_again_with_the_active_connection()
    {
        Send();
        Answer(FiscalOutcome.Unavailable);
        _submission.Resume(Now);

        (_submission.ConnectionId, _submission.SentPayload(), _submission.Waits, _submission.NextAttemptAt).ShouldBe((null, null, 0, Now));
    }

    private void Send() => _submission.BeginSending(
        Guid.NewGuid(),
        new FiscalPayload(_submission.DocumentId, "sales.invoice", "application/json", new byte[] { 1, 2, 3 }, "code", "FV-1", Now),
        Schedule,
        Now);

    private void Answer(FiscalOutcome outcome, string? transition = null) =>
        _submission.Record(new FiscalResponse(outcome, transition, null, []), Schedule, Now);
}
