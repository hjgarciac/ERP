using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Catalog;

internal static class ResultAssertions
{
    /// <summary><c>null</c> si salió bien.</summary>
    public static string? ErrorCode(this Result result) => result.IsSuccess ? null : result.Error.Code;
}
