using Erp.Documents.Model;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

public sealed class DocumentImmutabilityTests
{
    [Fact]
    public async Task Issued_document_cannot_be_edited_in_any_way()
    {
        var type = Type();
        var document = Draft(type, Line(2, 10m));
        document.ApplyCalculation(await CalculateAsync(document, type, Taxes(10m))).IsSuccess.ShouldBeTrue();
        var lineId = document.Lines[0].Id;
        Issued(document);

        document.IsEditable.ShouldBeFalse();
        Expect(document.AddLine(Line(1, 1m)).Error);
        Expect(document.UpdateLine(lineId, Line(5, 1m)).Error);
        Expect(document.RemoveLine(lineId).Error);
        Expect(document.UpdateHeader(new DocumentHeader(document.CompanyId, document.BranchId, "EUR", "USD")).Error);
        Expect(document.SetExt("""{"a":1}""").Error);
        Expect(document.FixRate(new FixedRate(2m, null, "official", RateSources.Manual, Today)).Error);
        Expect(document.ApplyCalculation(await CalculateAsync(document, type, Taxes(50m))).Error);

        document.Lines.Count.ShouldBe(1);
        document.Lines[0].Quantity.ShouldBe(2m);
        document.Total.ShouldBe(22m);
    }

    [Fact]
    public void Draft_header_rejects_posting_date_before_document_date_and_invalid_currencies()
    {
        var document = Draft();
        var header = new DocumentHeader(document.CompanyId, document.BranchId, "USD", "USD") { DocumentDate = Today, PostingDate = Today.AddDays(-1) };

        document.UpdateHeader(header).Error.Code.ShouldBe("documents.posting_before_document_date");
        document.UpdateHeader(header with { PostingDate = null, CurrencyCode = "usd" }).Error.Code.ShouldBe("documents.currency_invalid");
        document.SetExt("[1]").Error.Code.ShouldBe("documents.ext_invalid");
    }

    private static void Expect(Erp.SharedKernel.Results.Error error) => error.Code.ShouldBe("documents.not_editable");
}
