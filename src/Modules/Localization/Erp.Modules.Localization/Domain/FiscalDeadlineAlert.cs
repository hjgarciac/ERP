using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Localization.Domain;

/// <summary>Constancia de que ya se avisó de un vencimiento: ni la siguiente pasada ni otro worker lo repiten.</summary>
public sealed class FiscalDeadlineAlert : Entity<Guid>, ITenantOwned
{
    private FiscalDeadlineAlert(Guid id)
        : base(id)
    {
    }

    public Guid TenantId { get; private set; }

    public Guid CompanyId { get; private set; }

    public string Obligation { get; private set; } = string.Empty;

    public DateOnly PeriodStart { get; private set; }

    /// <summary>Si el país cambia la fecha, se avisa de la nueva.</summary>
    public DateOnly DueDate { get; private set; }

    /// <summary>De cuál de los avisos configurados se trata.</summary>
    public int DaysBefore { get; private set; }

    public static FiscalDeadlineAlert Create(Guid companyId, FiscalDeadline deadline, int daysBefore)
    {
        ArgumentNullException.ThrowIfNull(deadline);
        return new FiscalDeadlineAlert(Guid.CreateVersion7())
        {
            CompanyId = companyId, Obligation = deadline.Code, PeriodStart = deadline.PeriodStart, DueDate = deadline.DueDate, DaysBefore = daysBefore,
        };
    }
}
