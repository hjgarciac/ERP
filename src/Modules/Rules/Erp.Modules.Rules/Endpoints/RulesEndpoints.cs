using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Rules.Endpoints;

/// <summary>
/// <c>/sets</c> son los conjuntos, por código; <c>/versions</c>, cada una de sus versiones, por id. Las escrituras sobre un
/// borrador llevan el <c>rowVersion</c> que se leyó y devuelven el nuevo.
/// </summary>
internal static class RulesEndpoints
{
    public const string RoutePrefix = "/api/v1/rules";
    public const string DefinitionsRoute = RoutePrefix + "/definitions";
    public const string SetsRoute = RoutePrefix + "/sets";
    public const string VersionsRoute = RoutePrefix + "/versions";

    public static IEndpointRouteBuilder MapRulesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(DefinitionsRoute, ListDefinitions)
            .RequirePermission(RulesPermissions.SetsRead).WithTags("Rules").WithName("ListRuleDefinitions");
        MapSets(endpoints.MapGroup(SetsRoute).WithTags("Rules"));
        MapVersions(endpoints.MapGroup(VersionsRoute + "/{versionId:guid}").WithTags("Rules"));
        return endpoints.MapValueUnitEndpoints();
    }

    private static void MapSets(RouteGroupBuilder sets)
    {
        sets.MapGet("/", ListSetsAsync).RequirePermission(RulesPermissions.SetsRead).WithName("ListRuleSets");
        sets.MapPost("/", CreateSetAsync)
            .RequirePermission(RulesPermissions.SetsManage)
            .RequireIdempotency<CreateRuleSetRequest>()
            .WithValidation<CreateRuleSetRequest>()
            .WithName("CreateRuleSet");
        sets.MapGet("/{code}/versions", ListVersionsAsync).RequirePermission(RulesPermissions.SetsRead).WithName("ListRuleSetVersions");
        sets.MapPost("/{code}/draft", CreateDraftAsync)
            .RequirePermission(RulesPermissions.SetsManage).RequireIdempotency<NoBody>().WithName("CreateRuleSetDraft");
    }

    private static void MapVersions(RouteGroupBuilder versions)
    {
        versions.MapGet("/", GetVersionAsync).RequirePermission(RulesPermissions.SetsRead).WithName("GetRuleSetVersion");
        versions.MapPut("/", RenameAsync)
            .RequirePermission(RulesPermissions.SetsManage)
            .RequireIdempotency<RenameRuleSetRequest>()
            .WithValidation<RenameRuleSetRequest>()
            .WithName("RenameRuleSet");
        versions.MapDelete("/", DiscardAsync)
            .RequirePermission(RulesPermissions.SetsManage).RequireIdempotency<NoBody>().WithName("DiscardRuleSetDraft");
        versions.MapPost("/rules", AddRuleAsync)
            .RequirePermission(RulesPermissions.SetsManage)
            .RequireIdempotency<SaveRuleRequest>()
            .WithValidation<SaveRuleRequest>()
            .WithName("AddRule");
        versions.MapPut("/rules/{ruleId:guid}", UpdateRuleAsync)
            .RequirePermission(RulesPermissions.SetsManage)
            .RequireIdempotency<SaveRuleRequest>()
            .WithValidation<SaveRuleRequest>()
            .WithName("UpdateRule");
        versions.MapDelete("/rules/{ruleId:guid}", RemoveRuleAsync)
            .RequirePermission(RulesPermissions.SetsManage).RequireIdempotency<NoBody>().WithName("RemoveRule");
        versions.MapPost("/simulation", SimulateAsync)
            .RequirePermission(RulesPermissions.SetsRead)
            .AllowWithoutIdempotency("Solo calcula: no guarda nada.")
            .WithValidation<SimulateRequest>()
            .WithName("SimulateRuleSet");
        versions.MapPost("/publication", PublishAsync)
            .RequirePermission(RulesPermissions.SetsPublish)
            .RequireIdempotency<PublishRuleSetRequest>()
            .WithValidation<PublishRuleSetRequest>()
            .WithName("PublishRuleSet");
    }

    private static Ok<RuleDefinitionListResponse> ListDefinitions(RuleDefinitionCatalog definitions) =>
        TypedResults.Ok(new RuleDefinitionListResponse(
            [.. definitions.All.OrderBy(d => d.Key, StringComparer.Ordinal).Select(RuleDefinitionResponse.From)]));

    private static async Task<Ok<CursorPage<RuleSetSummaryResponse>>> ListSetsAsync(
        string? search, [AsParameters] PageRequest page, RulesQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListLatestAsync(search, page, cancellationToken)).Map(RuleSetSummaryResponse.From));

    private static async Task<Ok<CursorPage<RuleSetVersionSummaryResponse>>> ListVersionsAsync(
        string code, [AsParameters] PageRequest page, RulesQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken)
    {
        var versions = await queries.ListVersionsAsync(code, page, cancellationToken);
        var names = await users.GetDisplayNamesAsync(
            [.. versions.Items.Select(v => v.PublishedBy).OfType<Guid>().Distinct()], cancellationToken);
        return TypedResults.Ok(versions.Map(v => new RuleSetVersionSummaryResponse(
            v.Id,
            v.Version,
            v.Name,
            RuleNames.Of(v.Status),
            v.PublishedAt,
            v.PublishedBy is { } user ? names.GetValueOrDefault(user) : null,
            v.PublishReason)));
    }

    private static async Task<Results<Created<RuleSetVersionResponse>, ProblemHttpResult>> CreateSetAsync(
        CreateRuleSetRequest request, RuleSetEditor editor, RuleSetResponses responses, CancellationToken cancellationToken) =>
        await ToCreatedAsync(
            await editor.CreateAsync(request.Code!, request.Name!, request.DefinitionKey!, cancellationToken), responses, cancellationToken);

    private static async Task<Results<Created<RuleSetVersionResponse>, ProblemHttpResult>> CreateDraftAsync(
        string code, RuleSetEditor editor, RuleSetResponses responses, CancellationToken cancellationToken) =>
        await ToCreatedAsync(await editor.CreateDraftAsync(code, cancellationToken), responses, cancellationToken);

    private static async Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> GetVersionAsync(
        Guid versionId, IRuleSetRepository ruleSets, RuleSetResponses responses, CancellationToken cancellationToken) =>
        await ruleSets.FindAsync(versionId, cancellationToken) is { } ruleSet
            ? TypedResults.Ok(await responses.CreateAsync(ruleSet, cancellationToken))
            : RuleSetErrors.NotFound.ToTypedProblem();

    private static async Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> RenameAsync(
        Guid versionId, RenameRuleSetRequest request, RuleSetEditor editor, RuleSetResponses responses, CancellationToken cancellationToken) =>
        await ToOkAsync(
            await editor.RenameAsync(versionId, request.Name!, request.RowVersion!.Value, cancellationToken), responses, cancellationToken);

    private static async Task<Results<NoContent, ProblemHttpResult>> DiscardAsync(
        Guid versionId, uint rowVersion, RuleSetEditor editor, CancellationToken cancellationToken)
    {
        var result = await editor.DiscardAsync(versionId, rowVersion, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }

    private static Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> AddRuleAsync(
        Guid versionId, SaveRuleRequest request, RuleSetEditor editor, RuleSetResponses responses, CancellationToken cancellationToken) =>
        SaveRuleAsync(versionId, null, request, editor, responses, cancellationToken);

    private static Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> UpdateRuleAsync(
        Guid versionId, Guid ruleId, SaveRuleRequest request, RuleSetEditor editor, RuleSetResponses responses,
        CancellationToken cancellationToken) =>
        SaveRuleAsync(versionId, ruleId, request, editor, responses, cancellationToken);

    private static async Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> SaveRuleAsync(
        Guid versionId, Guid? ruleId, SaveRuleRequest request, RuleSetEditor editor, RuleSetResponses responses,
        CancellationToken cancellationToken) =>
        await ToOkAsync(
            await editor.SaveRuleAsync(versionId, ruleId, request.ToInput(), request.RowVersion!.Value, cancellationToken),
            responses,
            cancellationToken);

    private static async Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> RemoveRuleAsync(
        Guid versionId, Guid ruleId, uint rowVersion, RuleSetEditor editor, RuleSetResponses responses, CancellationToken cancellationToken) =>
        await ToOkAsync(await editor.RemoveRuleAsync(versionId, ruleId, rowVersion, cancellationToken), responses, cancellationToken);

    private static async Task<Results<Ok<SimulationResponse>, ProblemHttpResult>> SimulateAsync(
        Guid versionId, SimulateRequest request, RuleSimulation simulation, CancellationToken cancellationToken)
    {
        var result = await simulation.RunAsync(
            versionId,
            [.. request.Cases!.Select(c => new SimulationInput(c.Name!, c.Date!.Value, c.Context!.Value, c.UnitValues))],
            cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(SimulationResponse.From(result.Value)) : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> PublishAsync(
        Guid versionId, PublishRuleSetRequest request, RuleSetPublisher publisher, RuleSetResponses responses,
        CancellationToken cancellationToken) =>
        await ToOkAsync(
            await publisher.PublishAsync(versionId, request.Reason!, request.RowVersion!.Value, cancellationToken), responses, cancellationToken);

    private static async Task<Results<Ok<RuleSetVersionResponse>, ProblemHttpResult>> ToOkAsync(
        Result<RuleSet> result, RuleSetResponses responses, CancellationToken cancellationToken) =>
        result.IsSuccess
            ? TypedResults.Ok(await responses.CreateAsync(result.Value, cancellationToken))
            : result.Error.ToTypedProblem();

    private static async Task<Results<Created<RuleSetVersionResponse>, ProblemHttpResult>> ToCreatedAsync(
        Result<RuleSet> result, RuleSetResponses responses, CancellationToken cancellationToken) =>
        result.IsSuccess
            ? TypedResults.Created($"{VersionsRoute}/{result.Value.Id}", await responses.CreateAsync(result.Value, cancellationToken))
            : result.Error.ToTypedProblem();
}
