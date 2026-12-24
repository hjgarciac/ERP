using Erp.BuildingBlocks.Mail;
using Erp.Modules.Localization.Domain;

namespace Erp.UnitTests.Localization;

/// <summary>Qué sigue después de cada intento de entregar un documento. Lo que importa: no enviarlo otra vez sin que alguien lo pida.</summary>
public sealed class FiscalDeliveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly FiscalSchedule Schedule =
        new(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1));

    private readonly FiscalDelivery _delivery = FiscalDelivery.Create(
        FiscalSubmission.Create(Guid.NewGuid(), Guid.NewGuid(), "sales", Guid.NewGuid(), "sales.invoice", "FV-1", Now, 1, Now), Now);

    [Fact]
    public void It_waits_longer_after_each_failure_and_gives_up_at_the_limit()
    {
        _delivery.IsInProgress.ShouldBeTrue();
        _delivery.Postpone(MailErrors.Unavailable, Schedule, Now);
        var first = _delivery.NextAttemptAt!.Value;
        (_delivery.Status, _delivery.ErrorCode, _delivery.IsInProgress).ShouldBe((FiscalDeliveryStates.Queued, "mail.unavailable", false));
        _delivery.Postpone(MailErrors.Unavailable, Schedule, Now);
        _delivery.NextAttemptAt!.Value.ShouldBeGreaterThan(first);

        while (_delivery.Attempts < FiscalDelivery.MaxAttempts)
        {
            _delivery.NextAttemptAt.ShouldNotBeNull();
            _delivery.Postpone(MailErrors.Unavailable, Schedule, Now);
        }

        (_delivery.Status, _delivery.ErrorCode, _delivery.NextAttemptAt).ShouldBe((FiscalDeliveryStates.Failed, "mail.unavailable", null));
    }

    [Fact]
    public void Once_sent_it_never_goes_back_even_if_the_document_cannot_show_it()
    {
        _delivery.MarkSent("a@example.com", "deliver", Schedule, Now);
        (_delivery.Status, _delivery.Recipient, _delivery.DueTransition, _delivery.SentAt).ShouldBe((FiscalDeliveryStates.Sent, "a@example.com", "deliver", Now));

        for (var attempt = 0; attempt < FiscalDelivery.MaxAttempts; attempt++)
        {
            _delivery.NextAttemptAt.ShouldNotBeNull();
            _delivery.Postpone(FiscalErrors.DocumentNotFound, Schedule, Now);
            _delivery.Status.ShouldBe(FiscalDeliveryStates.Sent);
        }

        _delivery.NextAttemptAt.ShouldBeNull();
    }

    [Fact]
    public void Without_a_transition_there_is_nothing_left_after_sending()
    {
        _delivery.MarkSent("a@example.com", null, Schedule, Now);
        _delivery.NextAttemptAt.ShouldBeNull();
    }
}
