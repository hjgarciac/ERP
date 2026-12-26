using Erp.SharedKernel.Results;

namespace Erp.Modules.Reports.Application;

internal static class ResultExtensions
{
    public static Result<TResult> Map<T, TResult>(this Result<T> result, Func<T, TResult> map) =>
        result.IsSuccess ? Result.Success(map(result.Value)) : Result.Failure<TResult>(result.Error);
}
