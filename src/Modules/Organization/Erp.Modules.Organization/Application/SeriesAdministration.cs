using Erp.BuildingBlocks.Errors;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Application;

/// <summary>Tipos de documento que declararon los módulos.</summary>
internal sealed class DocumentTypeCatalog(IEnumerable<DocumentTypeDefinition> definitions)
{
    public IReadOnlyList<string> Codes { get; } = [.. definitions.Select(d => d.Code).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    public bool Contains(string code) => Codes.Contains(code, StringComparer.Ordinal);

    /// <summary>Los que la pantalla ofrece a este tenant.</summary>
    public async Task<IReadOnlyList<string>> OfferedAsync(IWithholdingCertificates certificates, CancellationToken cancellationToken)
    {
        var conditional = definitions.Where(d => d.OnlyWithCertificates).Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
        return conditional.Count == 0 || await certificates.AreUsedAsync(cancellationToken)
            ? Codes
            : [.. Codes.Where(c => !conditional.Contains(c))];
    }
}

/// <summary>Altas y cambios de series. El permiso sobre la sucursal lo comprueba el endpoint.</summary>
internal sealed class SeriesAdministration(
    IStructureRepository structure, INumberingSeriesRepository series, DocumentTypeCatalog documentTypes)
{
    public Task<Result<NumberingSeries>> CreateAsync(Guid branchId, SeriesDetails details, CancellationToken cancellationToken) =>
        structure.ExecuteExclusivelyAsync(
            async ct =>
            {
                if (!documentTypes.Contains(details.DocumentType))
                {
                    return Result.Failure<NumberingSeries>(NumberingErrors.DocumentTypeUnknown);
                }

                if (await structure.FindBranchAsync(branchId, ct) is not { } branch)
                {
                    return Result.Failure<NumberingSeries>(OrganizationErrors.BranchNotFound);
                }

                var created = NumberingSeries.Create(branch.CompanyId, branchId, details);
                if (created.IsFailure)
                {
                    return created;
                }

                if (await CheckAsync(created.Value, branch, ct) is { } error)
                {
                    return Result.Failure<NumberingSeries>(error);
                }

                structure.Add(created.Value);
                await structure.SaveChangesAsync(ct);
                return created;
            },
            cancellationToken);

    public Task<Result<NumberingSeries>> UpdateAsync(Guid id, SeriesDetails details, int? version, CancellationToken cancellationToken) =>
        structure.ExecuteExclusivelyAsync(
            async ct =>
            {
                if (await series.FindForUpdateAsync(id, ct) is not { } current)
                {
                    return Result.Failure<NumberingSeries>(NumberingErrors.NotFound);
                }

                if (current.Version != version)
                {
                    return Result.Failure<NumberingSeries>(CommonErrors.ConcurrencyConflict);
                }

                // El que ya tenía se conserva aunque su módulo ya no lo declare.
                if (details.DocumentType != current.DocumentType && !documentTypes.Contains(details.DocumentType))
                {
                    return Result.Failure<NumberingSeries>(NumberingErrors.DocumentTypeUnknown);
                }

                var changed = current.Change(details);
                if (changed.IsFailure)
                {
                    return Result.Failure<NumberingSeries>(changed.Error);
                }

                if (await CheckAsync(current, (await structure.FindBranchAsync(current.BranchId, ct))!, ct) is { } error)
                {
                    return Result.Failure<NumberingSeries>(error);
                }

                await structure.SaveChangesAsync(ct);
                return Result.Success(current);
            },
            cancellationToken);

    private async Task<Error?> CheckAsync(NumberingSeries candidate, Branch branch, CancellationToken cancellationToken)
    {
        if (candidate.IsActive && !branch.IsActive)
        {
            return OrganizationErrors.ParentInactive;
        }

        var others = await series.ListWithPrefixAsync(candidate.CompanyId, candidate.DocumentType, candidate.Prefix, cancellationToken);
        return others.FirstOrDefault(candidate.Overlaps) is { } other ? OrganizationErrors.RangeOverlap.With("series", other.Code) : null;
    }
}
