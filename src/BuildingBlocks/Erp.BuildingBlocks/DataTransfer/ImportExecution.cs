using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>
/// Ejecuta las filas válidas de un lote con los casos de uso del módulo, en una sola transacción de su DbContext. Cada fila
/// va en un savepoint: si falla, se deshace solo ella y queda como error de la fila.
/// <list type="bullet">
/// <item>En la validación (simulación) la transacción se revierte siempre: no queda nada escrito, pero cada fila pasó por
/// las mismas reglas que en la carga, incluidas las que consultan la base (duplicados, permisos por empresa...).</item>
/// <item>En la carga, el avance del trabajo se guarda en la misma transacción (<see cref="IImportCommit"/>): el lote se
/// aplica exactamente una vez aunque el worker se caiga.</item>
/// </list>
/// </summary>
public static class ImportExecution
{
    private const string Savepoint = "import_row";

    /// <param name="db">DbContext del módulo; sus casos de uso reutilizan la transacción en curso.</param>
    /// <param name="batch">Lote.</param>
    /// <param name="commit">Solo en la carga; <c>null</c> = simulación.</param>
    /// <param name="work">Lo que hace cada fila.</param>
    /// <param name="fieldOf">Campo al que se le atribuye un error del caso de uso; <c>null</c> = a la fila.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public static async Task RunAsync(
        DbContext db,
        ImportBatch batch,
        IImportCommit? commit,
        Func<ImportRow, CancellationToken, Task<Result>> work,
        Func<Error, string?>? fieldOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(work);
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("La importación abre su propia transacción.");
        }

        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var row in batch.ValidRows.ToList())
            {
                await transaction.CreateSavepointAsync(Savepoint, cancellationToken);
                Result result;
                try
                {
                    result = await work(row, cancellationToken);
                }
                catch (DomainException ex)
                {
                    result = Result.Failure(ex.Error);
                }
                catch (DbUpdateException)
                {
                    result = Result.Failure(DataTransferErrors.RowRejected);
                }

                if (result.IsFailure)
                {
                    await transaction.RollbackToSavepointAsync(Savepoint, cancellationToken);
                    row.AddError(fieldOf?.Invoke(result.Error), result.Error);
                }
                else
                {
                    await transaction.ReleaseSavepointAsync(Savepoint, cancellationToken);
                }

                // Lo guardado ya está en la transacción: soltarlo mantiene la memoria fija en lotes grandes.
                db.ChangeTracker.Clear();
            }

            if (commit is not null && batch.IsApplying)
            {
                await commit.CompleteAsync(transaction.GetDbTransaction(), cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }
}
