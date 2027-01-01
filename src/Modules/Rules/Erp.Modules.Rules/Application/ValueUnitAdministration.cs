using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Rules;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Application;

/// <summary>Valores de las unidades. Corregirlos solo afecta a los borradores y a lo que se publique después.</summary>
internal sealed class ValueUnitAdministration(IValueUnitRepository units)
{
    public Task<Result<ValueUnitValue>> CreateAsync(
        string code, DateOnly validFrom, DateOnly? validTo, decimal value, ValueUnitRate? rate, CancellationToken cancellationToken) =>
        units.ExecuteExclusivelyAsync(
            async ct =>
            {
                var created = ValueUnitValue.Create(code, validFrom, validTo, value, await units.ListAsync(ct), rate);
                if (created.IsSuccess)
                {
                    units.Add(created.Value);
                    await units.SaveChangesAsync(ct);
                }

                return created;
            },
            cancellationToken);

    public Task<Result<ValueUnitValue>> ChangeAsync(
        Guid id, DateOnly validFrom, DateOnly? validTo, decimal value, ValueUnitRate? rate, uint rowVersion, CancellationToken cancellationToken) =>
        EditAsync(id, rowVersion, (unit, all) => unit.Change(validFrom, validTo, value, all, rate), cancellationToken);

    public Task<Result<ValueUnitValue>> RemoveAsync(Guid id, uint rowVersion, CancellationToken cancellationToken) =>
        EditAsync(
            id,
            rowVersion,
            (unit, _) =>
            {
                units.Remove(unit);
                return Result.Success();
            },
            cancellationToken);

    private Task<Result<ValueUnitValue>> EditAsync(
        Guid id, uint rowVersion, Func<ValueUnitValue, IReadOnlyList<ValueUnitValue>, Result> edit, CancellationToken cancellationToken) =>
        units.ExecuteExclusivelyAsync(
            async ct =>
            {
                var all = await units.ListAsync(ct);
                if (all.FirstOrDefault(u => u.Id == id) is not { } unit)
                {
                    return Result.Failure<ValueUnitValue>(ValueUnitErrors.NotFound);
                }

                units.ExpectRowVersion(unit, rowVersion);
                var result = edit(unit, all);
                if (result.IsFailure)
                {
                    return Result.Failure<ValueUnitValue>(result.Error);
                }

                await units.SaveChangesAsync(ct);
                return Result.Success(unit);
            },
            cancellationToken);
}

internal static class ValueUnitErrors
{
    public static readonly Error NotFound = Error.NotFound("rules.value_unit.not_found", "El valor de la unidad no existe.");
}
