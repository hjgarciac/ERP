using Erp.Documents.States;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.UnitTests.Documents;

public sealed class DocumentTypeTests
{
    [Fact]
    public void Default_type_goes_from_draft_to_issued_to_voided_and_voiding_needs_a_reason()
    {
        var type = DocumentFixtures.Type();

        type.Lifecycle.Initial.ShouldBe(DocumentStates.Draft);
        type.Lifecycle.Find(DocumentStates.Issue, DocumentStates.Draft)!.To.ShouldBe(DocumentStates.Issued);
        var voiding = type.Lifecycle.Find(DocumentStates.Void, DocumentStates.Issued)!;
        voiding.To.ShouldBe(DocumentStates.Voided);
        voiding.RequiresReason.ShouldBeTrue();
        type.Lifecycle.Find(DocumentStates.Void, DocumentStates.Draft).ShouldBeNull();
        type.Fiscal.Initial.ShouldBe(DocumentStates.FiscalNone);
    }

    [Fact]
    public void A_country_package_adds_fiscal_states_and_the_transition_that_runs_on_issue()
    {
        var type = new DocumentTypeBuilder("test.invoice")
            .AddState(DocumentTrack.Fiscal, "pending")
            .AddState(DocumentTrack.Fiscal, "accepted")
            .AddTransition(DocumentTrack.Fiscal, new DocumentTransition("send", [DocumentStates.FiscalNone], "pending"))
            .AddTransition(DocumentTrack.Fiscal, new DocumentTransition("accept", ["pending"], "accepted"))
            .OnIssueFiscal("send")
            .Build();

        type.FiscalTransitionOnIssue.ShouldBe("send");
        type.Fiscal.Find("accept", "pending")!.To.ShouldBe("accepted");
    }

    [Fact]
    public void No_transition_can_return_a_document_to_draft()
    {
        var builder = new DocumentTypeBuilder("test.invoice")
            .AddTransition(DocumentTrack.Lifecycle, new DocumentTransition("reopen", [DocumentStates.Issued], DocumentStates.Draft));

        Should.Throw<InvalidOperationException>(builder.Build);
    }

    [Fact]
    public void Transitions_must_use_declared_states_and_the_fiscal_transition_on_issue_must_exist()
    {
        Should.Throw<InvalidOperationException>(() => new DocumentTypeBuilder("test.invoice")
            .AddTransition(DocumentTrack.Lifecycle, new DocumentTransition("archive", [DocumentStates.Issued], "archived"))
            .Build());
        Should.Throw<InvalidOperationException>(() => new DocumentTypeBuilder("test.invoice").OnIssueFiscal("send").Build());
        Should.Throw<ArgumentException>(() => new DocumentTypeBuilder("Invoice"));
    }

    [Fact]
    public void Registry_applies_configurators_and_a_module_cannot_declare_another_modules_type()
    {
        var services = new ServiceCollection();
        services.AddDocumentType("test", "test.invoice", b => b.RequireParty());
        services.AddDocumentTypeConfigurator<PendingFiscalState>();
        Should.Throw<InvalidOperationException>(() => services.AddDocumentType("sales", "test.invoice"));

        using var provider = services.BuildServiceProvider();
        var registry = new DocumentTypeRegistry(
            provider.GetServices<DocumentTypeRegistration>(), provider.GetServices<IDocumentTypeConfigurator>());

        var type = registry.Find("test.invoice").Value;
        type.RequiresParty.ShouldBeTrue();
        type.Fiscal.FindState("pending").ShouldNotBeNull();
        registry.Find("test.unknown").Error.Code.ShouldBe("documents.type_unknown");
    }

    private sealed class PendingFiscalState : IDocumentTypeConfigurator
    {
        public void Configure(DocumentTypeBuilder builder) => builder.AddState(DocumentTrack.Fiscal, "pending");
    }
}
