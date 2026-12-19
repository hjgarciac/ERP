using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

/// <summary>Unidades propias y categorías de productos del tenant.</summary>
internal sealed class UnitAdministration(IProductRepository repository)
{
    public async Task<Result<UnitOfMeasure>> CreateUnitAsync(
        string? code, string? name, string? category, decimal? factor, int decimals, CancellationToken cancellationToken)
    {
        if (UnitCategoryNames.Find(category) is not { } known)
        {
            return Result.Failure<UnitOfMeasure>(UnitErrors.CategoryUnknown);
        }

        // Las estándar no están en la tabla: su índice único no las protege.
        return StandardUnits.All.Any(u => u.Code == code)
            ? Result.Failure<UnitOfMeasure>(UnitErrors.CodeTaken)
            : await repository.AddAsync(UnitOfMeasure.Create(code, name, known, factor, decimals), cancellationToken);
    }

    public async Task<Result<UnitOfMeasure>> UpdateUnitAsync(
        Guid id, string? name, bool isActive, uint? rowVersion, CancellationToken cancellationToken)
    {
        if ((await repository.ListOwnUnitsAsync(cancellationToken)).FirstOrDefault(u => u.Id == id) is not { } unit)
        {
            return Result.Failure<UnitOfMeasure>(UnitErrors.NotFound);
        }

        repository.Expect(unit, rowVersion);
        return await repository.SaveAsync(unit, unit.Change(name, isActive), cancellationToken);
    }

    /// <summary>Crea o cambia una categoría.</summary>
    /// <param name="id"><c>null</c> = una nueva.</param>
    /// <param name="name">Único en el tenant.</param>
    /// <param name="isActive">Si se ofrece.</param>
    /// <param name="rowVersion"><c>null</c> solo al crearla.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ProductCategory>> SaveCategoryAsync(
        Guid? id, string? name, bool isActive, uint? rowVersion, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return await repository.AddAsync(ProductCategory.Create(name, isActive), cancellationToken);
        }

        if ((await repository.ListCategoriesAsync(cancellationToken)).FirstOrDefault(c => c.Id == id) is not { } category)
        {
            return Result.Failure<ProductCategory>(ProductPartErrors.CategoryNotFound);
        }

        repository.Expect(category, rowVersion);
        return await repository.SaveAsync(category, category.Change(name, isActive), cancellationToken);
    }
}
