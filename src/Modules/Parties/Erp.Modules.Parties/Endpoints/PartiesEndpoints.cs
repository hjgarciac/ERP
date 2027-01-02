using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Translations;
using Erp.BuildingBlocks.Validation;
using Erp.Localization.Abstractions.Companies;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.Modules.Parties.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Parties.Endpoints;

/// <summary>
/// Todos exigen el permiso en algún alcance: si cubre la empresa del tercero se comprueba al leerlo (<see cref="PartyAccess"/>).
/// </summary>
internal static class PartiesEndpoints
{
    public const string Route = "/api/v1/parties";

    public static IEndpointRouteBuilder MapPartiesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var parties = endpoints.MapGroup(Route).WithTags("Parties");
        parties.MapGet("/options", GetOptionsAsync).RequirePermissionInAnyScope(PartiesPermissions.Read).WithName("GetPartyOptions");
        parties.MapGet("/", ListAsync).RequirePermissionInAnyScope(PartiesPermissions.Read).WithName("ListParties");
        parties.MapPost("/", CreateAsync).Writes<CreatePartyRequest>(PartiesPermissions.Manage).WithName("CreateParty");
        parties.MapGet("/{partyId:guid}", GetAsync).RequirePermissionInAnyScope(PartiesPermissions.Read).WithName("GetParty");
        parties.MapPut("/{partyId:guid}", UpdateAsync).Writes<UpdatePartyRequest>(PartiesPermissions.Manage).WithName("UpdateParty");
        parties.MapPut("/{partyId:guid}/roles/{role}", SaveRoleAsync)
            .Writes<SavePartyRoleRequest>(PartiesPermissions.Manage).WithName("SavePartyRole");
        parties.MapPost("/{partyId:guid}/contacts", CreateContactAsync)
            .Writes<SavePartyContactRequest>(PartiesPermissions.Manage).WithName("CreatePartyContact");
        parties.MapPut("/{partyId:guid}/contacts/{contactId:guid}", UpdateContactAsync)
            .Writes<SavePartyContactRequest>(PartiesPermissions.Manage).WithName("UpdatePartyContact");
        parties.MapPost("/{partyId:guid}/addresses", CreateAddressAsync)
            .Writes<SavePartyAddressRequest>(PartiesPermissions.Manage).WithName("CreatePartyAddress");
        parties.MapPut("/{partyId:guid}/addresses/{addressId:guid}", UpdateAddressAsync)
            .Writes<SavePartyAddressRequest>(PartiesPermissions.Manage).WithName("UpdatePartyAddress");

        parties.MapGet("/{partyId:guid}/tax-attributes", ListTaxAttributesAsync)
            .RequirePermissionInAnyScope(PartiesPermissions.Read).WithName("ListPartyTaxAttributes");
        parties.MapPost("/{partyId:guid}/tax-attributes", RegisterTaxAttributeAsync)
            .Writes<RegisterTaxAttributeRequest>(PartiesPermissions.TaxAttributesManage).WithName("RegisterPartyTaxAttribute");
        parties.MapPut("/{partyId:guid}/tax-attributes/{attributeId:guid}", EndTaxAttributeAsync)
            .Writes<EndTaxAttributeRequest>(PartiesPermissions.TaxAttributesManage).WithName("EndPartyTaxAttribute");
        parties.MapDelete("/{partyId:guid}/tax-attributes/{attributeId:guid}", VoidTaxAttributeAsync)
            .RequirePermissionInAnyScope(PartiesPermissions.TaxAttributesManage)
            .RequireIdempotency<NoBody>().WithName("VoidPartyTaxAttribute");
        return endpoints;
    }

    private static RouteHandlerBuilder Writes<TRequest>(this RouteHandlerBuilder endpoint, string permission)
        where TRequest : class =>
        endpoint.RequirePermissionInAnyScope(permission).RequireIdempotency<TRequest>().WithValidation<TRequest>();

    private static async Task<Ok<PartyOptionsResponse>> GetOptionsAsync(
        HttpRequest request, PartyIdCatalog idTypes, PartyTaxAttributeCatalog taxAttributes, ITenantCountries countries,
        TranslationCatalog translations, IParameters parameters, ICurrenciesApi currencies, IPriceListDirectory priceLists,
        CancellationToken cancellationToken)
    {
        var language = translations.Resolve(
            request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));
        string TextOf(string key) => translations.Find(language, key) ?? key;
        var offered = await countries.GetAsync(cancellationToken);
        return TypedResults.Ok(new PartyOptionsResponse(
            await parameters.GetAsync(PartiesParameters.Uniqueness, ParameterScope.Tenant, cancellationToken) == PartiesParameters.PerCompany,
            [.. idTypes.Of(offered).Select(t => new PartyIdTypeResponse(
                t.Type.Code, TextOf(t.Type.NameKey), t.Country, [.. t.Type.Kinds.Select(PartyNames.Of)], t.Type.HasCheckDigit, t.Type.DigitsOnly,
                translations.Find(language, t.Type.HelpKey)))],
            PartyRoles.All,
            [.. (await currencies.ListEnabledAsync(cancellationToken)).Select(c => c.Code)],
            [.. (await priceLists.ListAsync(cancellationToken)).Select(l => new PriceListResponse(l.Id, l.Name))],
            [.. taxAttributes.Of(offered).Select(d => new TaxAttributeDefinitionResponse(
                d.Key, TextOf(d.NameKey), d.Multiple, [.. d.Options.Select(o => new TaxAttributeOptionResponse(o, TextOf(d.OptionNameKey(o))))]))]));
    }

    private static async Task<Results<Ok<CursorPage<PartyListItemResponse>>, ProblemHttpResult>> ListAsync(
        string? search, string? role, bool? isActive, Guid? companyId, [AsParameters] PageRequest page, PartyQueries queries,
        CancellationToken cancellationToken)
    {
        if (search?.Length > SearchTerms.MaxLength)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        if (role is not null && !PartyRoles.All.Contains(role))
        {
            return PartyErrors.RoleUnknown.ToTypedProblem();
        }

        var result = await queries.ListAsync(new PartyFilter(search, role, isActive, companyId), page, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value.Map(PartyListItemResponse.From)) : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<PartyDetailResponse>, ProblemHttpResult>> GetAsync(
        Guid partyId, PartyAccess access, IPartyRepository repository, PartyRoleReader roles,
        IEnumerable<IMunicipalityDirectory> municipalities, CancellationToken cancellationToken)
    {
        var found = await FindReadableAsync(partyId, access, repository, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var partyRoles = new List<PartyRoleResponse>();
        foreach (var role in await repository.ListRolesAsync(partyId, cancellationToken))
        {
            partyRoles.Add(await roles.ReadAsync(role, cancellationToken));
        }

        return TypedResults.Ok(new PartyDetailResponse(
            PartyResponse.From(found.Value, repository.GetRowVersion(found.Value)),
            partyRoles,
            [.. (await repository.ListContactsAsync(partyId, cancellationToken))
                .Select(c => PartyContactResponse.From(c, repository.GetRowVersion(c)))],
            [.. (await repository.ListAddressesAsync(partyId, cancellationToken))
                .Select(a => PartyAddressResponse.From(a, municipalities, repository.GetRowVersion(a)))]));
    }

    private static async Task<Results<Created<PartyResponse>, ProblemHttpResult>> CreateAsync(
        CreatePartyRequest request, PartyAdministration administration, IPartyRepository repository, CancellationToken cancellationToken)
    {
        var result = await administration.CreateAsync(request.CompanyId, request.ToInput(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{Route}/{result.Value.Id}", PartyResponse.From(result.Value, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<PartyResponse>, ProblemHttpResult>> UpdateAsync(
        Guid partyId, UpdatePartyRequest request, PartyAdministration administration, IPartyRepository repository,
        CancellationToken cancellationToken)
    {
        var result = await administration.UpdateAsync(partyId, request.ToInput(), request.RowVersion, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(PartyResponse.From(result.Value, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<PartyRoleResponse>, ProblemHttpResult>> SaveRoleAsync(
        Guid partyId, string role, SavePartyRoleRequest request, PartyAdministration administration, PartyRoleReader roles,
        CancellationToken cancellationToken)
    {
        var result = await administration.SaveRoleAsync(partyId, role, request.ToData(), request.RowVersion, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(await roles.ReadAsync(result.Value, cancellationToken)) : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<PartyContactResponse>, ProblemHttpResult>> CreateContactAsync(
        Guid partyId, SavePartyContactRequest request, PartyAdministration administration, IPartyRepository repository,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.SaveContactAsync(partyId, null, request.ToData(), null, cancellationToken), repository);

    private static async Task<Results<Ok<PartyContactResponse>, ProblemHttpResult>> UpdateContactAsync(
        Guid partyId, Guid contactId, SavePartyContactRequest request, PartyAdministration administration, IPartyRepository repository,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.SaveContactAsync(partyId, contactId, request.ToData(), request.RowVersion, cancellationToken), repository);

    private static async Task<Results<Ok<PartyAddressResponse>, ProblemHttpResult>> CreateAddressAsync(
        Guid partyId, SavePartyAddressRequest request, PartyAdministration administration, IPartyRepository repository,
        IEnumerable<IMunicipalityDirectory> municipalities, CancellationToken cancellationToken) =>
        ToResponse(await administration.SaveAddressAsync(partyId, null, request.ToData(), null, cancellationToken), municipalities, repository);

    private static async Task<Results<Ok<PartyAddressResponse>, ProblemHttpResult>> UpdateAddressAsync(
        Guid partyId, Guid addressId, SavePartyAddressRequest request, PartyAdministration administration, IPartyRepository repository,
        IEnumerable<IMunicipalityDirectory> municipalities, CancellationToken cancellationToken) =>
        ToResponse(
            await administration.SaveAddressAsync(partyId, addressId, request.ToData(), request.RowVersion, cancellationToken),
            municipalities, repository);

    /// <summary>Atributos fiscales de un tercero, del más reciente al más antiguo.</summary>
    /// <param name="on">Solo los que rigen en esa fecha; sin ella, todo el historial.</param>
    private static async Task<Results<Ok<PartyTaxAttributesResponse>, ProblemHttpResult>> ListTaxAttributesAsync(
        Guid partyId, DateOnly? on, PartyAccess access, IPartyRepository repository, CancellationToken cancellationToken)
    {
        var found = await FindReadableAsync(partyId, access, repository, cancellationToken);
        return found.IsFailure
            ? found.Error.ToTypedProblem()
            : TypedResults.Ok(new PartyTaxAttributesResponse(
            [
                .. (await repository.ListTaxAttributesAsync(partyId, cancellationToken))
                    .Where(a => on is not { } date || a.AppliesOn(date))
                    .Select(a => PartyTaxAttributeResponse.From(a, repository.GetRowVersion(a))),
            ]));
    }

    private static async Task<Results<Ok<PartyTaxAttributeResponse>, ProblemHttpResult>> RegisterTaxAttributeAsync(
        Guid partyId, RegisterTaxAttributeRequest request, PartyAdministration administration, IPartyRepository repository,
        CancellationToken cancellationToken) =>
        ToResponse(
            await administration.RegisterTaxAttributeAsync(
                partyId, request.Key, request.Value, request.ValidFrom!.Value, request.ValidTo, cancellationToken),
            repository);

    private static async Task<Results<Ok<PartyTaxAttributeResponse>, ProblemHttpResult>> EndTaxAttributeAsync(
        Guid partyId, Guid attributeId, EndTaxAttributeRequest request, PartyAdministration administration, IPartyRepository repository,
        CancellationToken cancellationToken) =>
        ToResponse(
            await administration.EndTaxAttributeAsync(partyId, attributeId, request.ValidTo, request.RowVersion, cancellationToken), repository);

    private static async Task<Results<NoContent, ProblemHttpResult>> VoidTaxAttributeAsync(
        Guid partyId, Guid attributeId, PartyAdministration administration, CancellationToken cancellationToken)
    {
        var result = await administration.VoidTaxAttributeAsync(partyId, attributeId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }

    private static async Task<Result<Party>> FindReadableAsync(
        Guid partyId, PartyAccess access, IPartyRepository repository, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(partyId, cancellationToken) is not { } party)
        {
            return Result.Failure<Party>(PartyErrors.NotFound);
        }

        var allowed = await access.AuthorizeAsync(PartiesPermissions.Read, party.CompanyId, cancellationToken);
        return allowed.IsSuccess ? Result.Success(party) : Result.Failure<Party>(allowed.Error);
    }

    private static Results<Ok<PartyContactResponse>, ProblemHttpResult> ToResponse(Result<PartyContact> result, IPartyRepository repository) =>
        result.IsSuccess
            ? TypedResults.Ok(PartyContactResponse.From(result.Value, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();

    private static Results<Ok<PartyAddressResponse>, ProblemHttpResult> ToResponse(
        Result<PartyAddress> result, IEnumerable<IMunicipalityDirectory> municipalities, IPartyRepository repository) =>
        result.IsSuccess
            ? TypedResults.Ok(PartyAddressResponse.From(result.Value, municipalities, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();

    private static Results<Ok<PartyTaxAttributeResponse>, ProblemHttpResult> ToResponse(
        Result<PartyTaxEntry> result, IPartyRepository repository) =>
        result.IsSuccess
            ? TypedResults.Ok(PartyTaxAttributeResponse.From(result.Value, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
}

/// <summary>Completa un rol con lo que no está en su fila: el crédito usado y el nombre del vendedor.</summary>
internal sealed class PartyRoleReader(IPartyRepository repository, IPartyCreditUsage usage)
{
    public async Task<PartyRoleResponse> ReadAsync(PartyRole role, CancellationToken cancellationToken)
    {
        var credit = role is { CreditLimit: { } limit, CreditCurrency: { } currency }
            ? new PartyCredit(limit, currency, await usage.GetUsedAsync(role.PartyId, currency, cancellationToken))
            : null;
        var salesperson = role.SalespersonId is { } id ? await repository.FindAsync(id, cancellationToken) : null;
        return PartyRoleResponse.From(role, credit, salesperson?.DisplayName, repository.GetRowVersion(role));
    }
}
