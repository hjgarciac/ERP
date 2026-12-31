using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Parameters;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Application;

/// <summary>Datos generales tal como los escribió el usuario.</summary>
internal sealed record PartyInput(
    PartyKind Kind,
    string? IdType,
    string? IdNumber,
    string? IdCheckDigit,
    string? FirstName,
    string? MiddleName,
    string? LastName,
    string? SecondLastName,
    string? LegalName,
    string? TradeName,
    bool IsActive);

/// <summary>
/// Altas y cambios de un tercero y de todo lo que cuelga de él. Comprueba aquí el permiso sobre el tercero concreto, porque
/// depende de su empresa. Nada se borra.
/// </summary>
internal sealed class PartyAdministration(
    IPartyRepository repository,
    PartyAccess access,
    PartyIdCatalog idTypes,
    PartyTaxAttributeCatalog taxAttributes,
    ITenantCountries countries,
    PartyRoleChecks roleChecks,
    IParameters parameters,
    IScopeResolver scopes,
    IEnumerable<IMunicipalityDirectory> municipalities)
{
    /// <summary>Registra un tercero.</summary>
    /// <param name="companyId">Obligatoria si cada empresa lleva sus terceros; <c>null</c> si son comunes.</param>
    public async Task<Result<Party>> CreateAsync(Guid? companyId, PartyInput input, CancellationToken cancellationToken)
    {
        if (await CheckCompanyAsync(companyId, cancellationToken) is { } error)
        {
            return Result.Failure<Party>(error);
        }

        var data = await ValidateAsync(input, null, cancellationToken);
        var created = data.IsSuccess ? Party.Create(companyId, data.Value) : Result.Failure<Party>(data.Error);
        if (created.IsFailure)
        {
            return created;
        }

        return await repository.ExecuteExclusivelyAsync(
            LockOf(created.Value.Identification),
            async ct => await repository.IsIdentificationTakenAsync(created.Value.Identification, companyId, null, ct)
                ? Result.Failure<Party>(PartyErrors.IdentificationTaken)
                : await AddAsync(created, ct),
            cancellationToken);
    }

    public Task<Result<Party>> UpdateAsync(Guid id, PartyInput input, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            id,
            PartiesPermissions.Manage,
            async (party, ct) =>
            {
                Expect(party, rowVersion);
                var before = party.Identification;
                var data = await ValidateAsync(input, before, ct);
                var changed = data.IsSuccess ? party.Change(data.Value) : Result.Failure(data.Error);

                // Solo si cambia: los que ya se repetían antes de cambiar el parámetro se pueden seguir editando.
                var after = party.Identification;
                if (changed.IsSuccess && (before.Type, before.Number) != (after.Type, after.Number))
                {
                    await repository.LockAsync(LockOf(after), ct);
                    var seenBy = await IsPerCompanyAsync(ct) ? party.CompanyId : null;
                    if (await repository.IsIdentificationTakenAsync(after, seenBy, id, ct))
                    {
                        changed = Result.Failure(PartyErrors.IdentificationTaken);
                    }
                }

                return await SaveAsync(party, changed, ct);
            },
            cancellationToken);

    /// <summary>Da un rol al tercero o cambia sus condiciones.</summary>
    /// <param name="partyId">Tercero.</param>
    /// <param name="role">Uno de <see cref="PartyRoles"/>.</param>
    /// <param name="data">Condiciones.</param>
    /// <param name="rowVersion"><c>null</c> = aún no lo tenía.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<Result<PartyRole>> SaveRoleAsync(
        Guid partyId, string role, PartyRoleData data, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            partyId,
            PartiesPermissions.Manage,
            async (party, ct) =>
            {
                var existing = (await repository.ListRolesAsync(partyId, ct)).FirstOrDefault(r => r.Role == role);
                if (await roleChecks.CheckAsync(party, existing, data, ct) is { } error)
                {
                    return Result.Failure<PartyRole>(error);
                }

                if (existing is null)
                {
                    return await AddAsync(PartyRole.Create(partyId, role, data), ct);
                }

                Expect(existing, rowVersion);
                return await SaveAsync(existing, existing.Change(data), ct);
            },
            cancellationToken);

    /// <summary>Crea o cambia un contacto.</summary>
    /// <param name="partyId">Tercero.</param>
    /// <param name="contactId"><c>null</c> = uno nuevo.</param>
    /// <param name="data">Cómo queda.</param>
    /// <param name="rowVersion"><c>null</c> solo al crearlo.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<Result<PartyContact>> SaveContactAsync(
        Guid partyId, Guid? contactId, PartyContactData data, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            partyId,
            PartiesPermissions.Manage,
            async (_, ct) =>
            {
                var contacts = await repository.ListContactsAsync(partyId, ct);
                if (data is { IsPrimary: true, IsActive: true })
                {
                    contacts.FirstOrDefault(c => c.IsPrimary && c.Id != contactId)?.Demote();
                }

                if (contactId is null)
                {
                    return await AddAsync(PartyContact.Create(partyId, data), ct);
                }

                if (contacts.FirstOrDefault(c => c.Id == contactId) is not { } contact)
                {
                    return Result.Failure<PartyContact>(PartyErrors.ContactNotFound);
                }

                Expect(contact, rowVersion);
                return await SaveAsync(contact, contact.Change(data), ct);
            },
            cancellationToken);

    /// <summary>Crea o cambia una dirección.</summary>
    /// <param name="partyId">Tercero.</param>
    /// <param name="addressId"><c>null</c> = una nueva.</param>
    /// <param name="data">Cómo queda.</param>
    /// <param name="rowVersion"><c>null</c> solo al crearla.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<Result<PartyAddress>> SaveAddressAsync(
        Guid partyId, Guid? addressId, PartyAddressData data, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            partyId,
            PartiesPermissions.Manage,
            async (_, ct) =>
            {
                var addresses = await repository.ListAddressesAsync(partyId, ct);
                if (data is { IsPrimary: true, IsActive: true })
                {
                    addresses.FirstOrDefault(a => a.IsPrimary && a.Id != addressId)?.Demote();
                }

                if (addressId is null)
                {
                    return await AddAsync(PartyAddress.Create(partyId, data, municipalities), ct);
                }

                if (addresses.FirstOrDefault(a => a.Id == addressId) is not { } address)
                {
                    return Result.Failure<PartyAddress>(PartyErrors.AddressNotFound);
                }

                Expect(address, rowVersion);
                return await SaveAsync(address, address.Change(data, municipalities), ct);
            },
            cancellationToken);

    public Task<Result<PartyTaxEntry>> RegisterTaxAttributeAsync(
        Guid partyId, string? key, string? value, DateOnly validFrom, DateOnly? validTo, CancellationToken cancellationToken) =>
        ChangeAsync(
            partyId,
            PartiesPermissions.TaxAttributesManage,
            async (_, ct) =>
            {
                var valid = taxAttributes.Validate(key, value, await countries.GetAsync(ct));
                return valid.IsFailure
                    ? Result.Failure<PartyTaxEntry>(valid.Error)
                    : await AddAsync(
                        PartyTaxEntry.Register(
                            await HistoryOfAsync(partyId, key!, valid.Value, ct), partyId, key!, valid.Value, validFrom, validTo),
                        ct);
            },
            cancellationToken);

    public Task<Result<PartyTaxEntry>> EndTaxAttributeAsync(
        Guid partyId, Guid attributeId, DateOnly? validTo, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeTaxAttributeAsync(
            partyId,
            attributeId,
            async (attribute, ct) =>
            {
                Expect(attribute, rowVersion);
                return attribute.End(await HistoryOfAsync(partyId, attribute.Key, attribute.Value, ct), validTo);
            },
            cancellationToken);

    public Task<Result<PartyTaxEntry>> VoidTaxAttributeAsync(Guid partyId, Guid attributeId, CancellationToken cancellationToken) =>
        ChangeTaxAttributeAsync(
            partyId,
            attributeId,
            (attribute, _) =>
            {
                attribute.Void();
                return Task.FromResult(Result.Success());
            },
            cancellationToken);

    private static string LockOf(PartyIdentification identification) => $"identification:{identification.Type}:{identification.Number}";

    private Task<Result<PartyTaxEntry>> ChangeTaxAttributeAsync(
        Guid partyId, Guid attributeId, Func<PartyTaxEntry, CancellationToken, Task<Result>> change, CancellationToken cancellationToken) =>
        ChangeAsync(
            partyId,
            PartiesPermissions.TaxAttributesManage,
            async (_, ct) => (await repository.ListTaxAttributesAsync(partyId, ct)).FirstOrDefault(a => a.Id == attributeId) is { } attribute
                ? await SaveAsync(attribute, await change(attribute, ct), ct)
                : Result.Failure<PartyTaxEntry>(PartyErrors.TaxAttributeNotFound),
            cancellationToken);

    /// <summary>Un cambio a la vez por tercero: lo que se comprueba entre sus filas no lo cubre ningún índice.</summary>
    private Task<Result<T>> ChangeAsync<T>(
        Guid partyId, string permission, Func<Party, CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        repository.ExecuteExclusivelyAsync(
            $"party:{partyId}",
            async ct =>
            {
                if (await repository.FindAsync(partyId, ct) is not { } party)
                {
                    return Result.Failure<T>(PartyErrors.NotFound);
                }

                var allowed = await access.AuthorizeAsync(permission, party.CompanyId, ct);
                return allowed.IsSuccess ? await change(party, ct) : Result.Failure<T>(allowed.Error);
            },
            cancellationToken);

    private async Task<Result<T>> AddAsync<T>(Result<T> created, CancellationToken cancellationToken)
        where T : class
    {
        if (created.IsSuccess)
        {
            repository.Add(created.Value);
            await repository.SaveChangesAsync(cancellationToken);
        }

        return created;
    }

    private async Task<Result<T>> SaveAsync<T>(T entity, Result changed, CancellationToken cancellationToken)
    {
        if (changed.IsFailure)
        {
            return Result.Failure<T>(changed.Error);
        }

        await repository.SaveChangesAsync(cancellationToken);
        return Result.Success(entity);
    }

    /// <summary>Los valores que no pueden regir a la vez que este: todos los de la clave o, si admite varios, solo los iguales.</summary>
    private async Task<IReadOnlyCollection<PartyTaxEntry>> HistoryOfAsync(
        Guid partyId, string key, string value, CancellationToken cancellationToken)
    {
        var several = taxAttributes.AllowsSeveral(key);
        return [.. (await repository.ListTaxAttributesAsync(partyId, cancellationToken)).Where(a => a.Key == key && (!several || a.Value == value))];
    }

    private void Expect(object entity, uint? rowVersion) =>
        repository.ExpectRowVersion(entity, rowVersion ?? throw new DomainException(CommonErrors.ConcurrencyConflict));

    private async Task<Error?> CheckCompanyAsync(Guid? companyId, CancellationToken cancellationToken)
    {
        var perCompany = await IsPerCompanyAsync(cancellationToken);
        if (perCompany != companyId.HasValue)
        {
            return perCompany ? PartyErrors.CompanyRequired : PartyErrors.CompanyNotAllowed;
        }

        if (companyId is { } company && !await scopes.ExistsAsync(new DataScopeRef(DataScopeKind.Company, company), cancellationToken))
        {
            return PartyErrors.CompanyNotFound;
        }

        var allowed = await access.AuthorizeAsync(PartiesPermissions.Manage, companyId, cancellationToken);
        return allowed.IsSuccess ? null : allowed.Error;
    }

    private async Task<bool> IsPerCompanyAsync(CancellationToken cancellationToken) =>
        await parameters.GetAsync(PartiesParameters.Uniqueness, ParameterScope.Tenant, cancellationToken) == PartiesParameters.PerCompany;

    /// <summary>El tipo de identificación debe ser de un país del tenant, salvo que el tercero ya lo tuviera.</summary>
    private async Task<Result<PartyData>> ValidateAsync(PartyInput input, PartyIdentification? current, CancellationToken cancellationToken)
    {
        if (input.IdType != current?.Type && !(await countries.GetAsync(cancellationToken)).Include(idTypes.CountryOf(input.IdType)))
        {
            return Result.Failure<PartyData>(PartyErrors.IdTypeInvalid);
        }

        var identification = idTypes.Validate(input.Kind, input.IdType, input.IdNumber, input.IdCheckDigit);
        return identification.IsFailure
            ? Result.Failure<PartyData>(identification.Error)
            : Result.Success(new PartyData(
                input.Kind, identification.Value, input.FirstName, input.MiddleName, input.LastName, input.SecondLastName,
                input.LegalName, input.TradeName, input.IsActive));
    }
}

/// <summary>Lo que las condiciones de un rol piden a otros módulos. Lo que ya tenía se conserva aunque ya no esté disponible.</summary>
internal sealed class PartyRoleChecks(
    IPartyRepository repository, PartyAccess access, ICurrenciesApi currencies, IPriceListDirectory priceLists)
{
    public async Task<Error?> CheckAsync(Party party, PartyRole? existing, PartyRoleData data, CancellationToken cancellationToken)
    {
        if ((data.CreditLimit, data.CreditCurrency) != (existing?.CreditLimit, existing?.CreditCurrency))
        {
            var allowed = await access.AuthorizeAsync(PartiesPermissions.CreditManage, party.CompanyId, cancellationToken);
            if (allowed.IsFailure)
            {
                return allowed.Error;
            }
        }

        if (data.CreditCurrency is { } currency && currency != existing?.CreditCurrency &&
            (await currencies.ListEnabledAsync(cancellationToken)).All(c => c.Code != currency))
        {
            return PartyErrors.CurrencyNotEnabled;
        }

        if (data.PriceListId is { } priceList && priceList != existing?.PriceListId &&
            (await priceLists.ListAsync(cancellationToken)).All(l => l.Id != priceList))
        {
            return PartyErrors.PriceListNotFound;
        }

        return data.SalespersonId is { } salesperson && salesperson != existing?.SalespersonId &&
               !await IsSalespersonAsync(salesperson, party.CompanyId, cancellationToken)
            ? PartyErrors.SalespersonInvalid
            : null;
    }

    private async Task<bool> IsSalespersonAsync(Guid id, Guid? companyId, CancellationToken cancellationToken) =>
        await repository.FindAsync(id, cancellationToken) is { IsActive: true } salesperson &&
        (salesperson.CompanyId is null || salesperson.CompanyId == companyId) &&
        (await repository.ListRolesAsync(id, cancellationToken)).Any(r => r is { Role: PartyRoles.Salesperson, IsActive: true });
}
