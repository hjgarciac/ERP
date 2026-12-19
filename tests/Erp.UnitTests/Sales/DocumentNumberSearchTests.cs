using Erp.Modules.Sales.Domain;

namespace Erp.UnitTests.Sales;

public sealed class DocumentNumberSearchTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  -/ ")]
    public void Without_letters_or_digits_the_list_is_not_filtered(string? typed) =>
        DocumentNumberSearch.Parse(typed).ShouldBeNull();

    [Theory]
    [InlineData("7", 7)]
    [InlineData(" 007 ", 7)]
    public void Only_digits_look_for_the_consecutive_of_any_series(string typed, long number)
    {
        var search = DocumentNumberSearch.Parse(typed)!;

        search.Numbers.ShouldBe([number]);
        search.Pattern.ShouldBeNull();
    }

    [Theory]
    [InlineData("PRB-7")]
    [InlineData("prb7")]
    [InlineData("Prb 7")]
    public void Prefix_and_number_match_ignoring_case_and_separators(string typed)
    {
        var search = DocumentNumberSearch.Parse(typed)!;

        search.Numbers.ShouldBe([7]);
        search.Pattern.ShouldBe("^p[^[:alnum:]]*r[^[:alnum:]]*b[^[:alnum:]]*7$");
    }

    [Fact]
    public void When_the_prefix_may_end_in_a_digit_every_trailing_number_is_a_candidate() =>
        DocumentNumberSearch.Parse("F27")!.Numbers.ShouldBe([27, 7]);

    [Fact]
    public void Only_the_prefix_finds_the_whole_series()
    {
        var search = DocumentNumberSearch.Parse("prb")!;

        search.Numbers.ShouldBeEmpty();
        search.Pattern.ShouldBe("^p[^[:alnum:]]*r[^[:alnum:]]*b[^[:alnum:]]*[0-9]+$");
    }

    [Theory]
    [InlineData("99999999999999999999999")]
    [InlineData("x123456789012345678901234567890123456789012345678901234567890")]
    public void Something_that_cannot_be_a_document_number_finds_nothing(string typed) =>
        DocumentNumberSearch.Parse(typed)!.Pattern.ShouldBe("^$");
}
