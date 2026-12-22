using Erp.Localization.Abstractions.Parties;
using Erp.BuildingBlocks.DataTransfer;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.Modules.Parties.Infrastructure;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Infrastructure.DataTransfer;

/// <summary>Importación de terceros (datos generales). Cada fila pasa por <see cref="PartyAdministration.CreateAsync"/>.</summary>
internal sealed class PartyImport(PartiesDbContext db, PartyAdministration administration) : IImportHandler
{
    public const string Person = "person";
    public const string Organization = "organization";

    public static readonly ImportDefinition Definition = new(
        "parties.parties",
        PartiesPermissions.Manage,
        [
            ImportField.Choice("kind", [Person, Organization], required: true) with { Example = Person },
            ImportField.Text("id_type", Party.IdTypeMaxLength, required: true) with { Example = "national_id" },
            ImportField.Text("id_number", Party.IdNumberMaxLength, required: true) with { Example = "1234567890" },
            ImportField.Text("id_check_digit", Party.CheckDigitMaxLength),
            ImportField.Text("first_name", Party.PersonNameMaxLength),
            ImportField.Text("middle_name", Party.PersonNameMaxLength),
            ImportField.Text("last_name", Party.PersonNameMaxLength),
            ImportField.Text("second_last_name", Party.PersonNameMaxLength),
            ImportField.Text("legal_name", Party.LegalNameMaxLength),
            ImportField.Text("trade_name", Party.LegalNameMaxLength),
            ImportField.Boolean("is_active"),
        ])
    {
        Options = [ImportField.Text("company_id", 36)],
        KeyFields = ["id_type", "id_number"],

        // Cada fila toma un bloqueo por identificación hasta el final de la transacción del lote.
        BatchSize = 200,
    };

    public Task ValidateAsync(ImportBatch batch, CancellationToken cancellationToken) =>
        batch.IsApplying ? Task.CompletedTask : RunAsync(batch, null, cancellationToken);

    public Task ApplyAsync(ImportBatch batch, IImportCommit commit, CancellationToken cancellationToken) =>
        RunAsync(batch, commit, cancellationToken);

    private static string? FieldOf(Error error) => error.Code switch
    {
        "parties.identification.type_invalid" => "id_type",
        "parties.identification.number_invalid" or "parties.identification.taken" => "id_number",
        "parties.identification.check_digit_invalid" => "id_check_digit",
        _ => null,
    };

    private async Task RunAsync(ImportBatch batch, IImportCommit? commit, CancellationToken cancellationToken)
    {
        var company = batch.Options.Text("company_id");
        Guid? companyId = null;
        if (company is not null)
        {
            if (!Guid.TryParse(company, out var parsed))
            {
                foreach (var row in batch.ValidRows.ToList())
                {
                    row.AddError(null, DataTransferErrors.OptionsInvalid.With("option", "company_id"));
                }

                return;
            }

            companyId = parsed;
        }

        await ImportExecution.RunAsync(
            db,
            batch,
            commit,
            async (row, ct) =>
            {
                var input = new PartyInput(
                    row.Text("kind") == Person ? PartyKind.Person : PartyKind.Organization,
                    row.Text("id_type"),
                    row.Text("id_number"),
                    row.Text("id_check_digit"),
                    row.Text("first_name"),
                    row.Text("middle_name"),
                    row.Text("last_name"),
                    row.Text("second_last_name"),
                    row.Text("legal_name"),
                    row.Text("trade_name"),
                    row.Boolean("is_active") ?? true);
                return await administration.CreateAsync(companyId, input, ct);
            },
            FieldOf,
            cancellationToken);
    }
}
