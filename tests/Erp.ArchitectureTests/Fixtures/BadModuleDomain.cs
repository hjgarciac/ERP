using Erp.ArchitectureTests.Fixtures.BadModule.Infrastructure;
using Microsoft.AspNetCore.Http;

// Fixtures que VIOLAN la regla 5 a propósito. Solo los usa ArchitectureRulesSelfTests.
namespace Erp.ArchitectureTests.Fixtures.BadModule.Domain;

internal sealed class DomainTypeThatLeaksHttp
{
    public HttpContext? Context { get; set; }
}

internal sealed class DomainTypeThatUsesInfrastructure
{
    public SomeRepository? Repository { get; set; }
}
