using Erp.BuildingBlocks.DataTransfer;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Domain;
using Erp.Modules.Parties.Infrastructure;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Parties.Infrastructure.DataTransfer;

/// <summary>Exportación de la lista de terceros, con sus mismos filtros y permisos.</summary>
internal sealed class PartyExport(PartyQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = new(
        "parties.parties",
        PartiesPermissions.Read,
        [
            new("kind"), new("id_type"), new("id_number"), new("id_check_digit"), new("display_name"), new("trade_name"),
            new("is_active"), new("roles"),
        ])
    {
        Parameters = ["search", "role", "isActive", "companyId"],
    };

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filter = new PartyFilter(
            ExportParameters.Text(parameters, "search"), ExportParameters.Text(parameters, "role"),
            ExportParameters.Boolean(parameters, "isActive"), ExportParameters.Id(parameters, "companyId"));
        var rows = ExportParameters.AllPagesAsync(
            async (page, ct) =>
            {
                var found = await queries.ListAsync(filter, page, ct);
                return found.IsSuccess ? found.Value : throw new DomainException(found.Error);
            },
            cancellationToken);
        await foreach (var item in rows)
        {
            var party = item.Party;
            yield return
            [
                PartyNames.Of(party.Kind), party.IdType, party.IdNumber, party.IdCheckDigit, party.DisplayName, party.TradeName,
                party.IsActive, string.Join(", ", item.Roles),
            ];
        }
    }
}
