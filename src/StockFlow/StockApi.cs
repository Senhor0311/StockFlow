using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public static class StockApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/stock").RequireAuthorization();
        api.AddEndpointFilter(Handle);
        api.MapGet("/items", (string? q, StockQueries stock) => stock.Search(q));
        api.MapGet("/locations", async (ClaimsPrincipal user, AccountService people, LocationService places) =>
            await places.List(await people.Require(user)));
        api.MapGet("/session", (ClaimsPrincipal u) => new { login = u.FindFirst("login")?.Value, role = u.FindFirst(ClaimTypes.Role)?.Value });
        api.MapGet("/slips", async (ClaimsPrincipal u, AccountService a, StockQueries q) => await q.History(await a.Require(u)));
        api.MapGet("/slips/{id:guid}", async (Guid id, ClaimsPrincipal u, AccountService a, StockQueries q) =>
            (await q.History(await a.Require(u),id)).SingleOrDefault() ?? throw new StockProblem("Slip unavailable.",404));
        api.MapGet("/archive", async (ClaimsPrincipal u, AccountService a, StockQueries q) => await q.Archive(await a.Require(u)));
        api.MapGet("/requests/{action}/{id:guid}", async (string action, Guid id, ClaimsPrincipal u, AccountService a, StockDb db) =>
        {
            var actor = await a.Require(u, true);
            var log = await db.Commands.FindAsync(actor.Id,action,id);
            return new { result = log == null ? null : new Posted(log.SlipId, log.Status) };
        }).RequireAuthorization(Permissions.Named);
        api.MapPost("/handoffs/{**path}", HistoricalRoute);
        api.MapGet("/balances", HistoricalRoute);
        api.MapPost("/moves", HistoricalRoute);
        api.MapPost("/openings", HistoricalRoute);
        api.MapPost("/entries/{id:long}/papers", HistoricalRoute);
        api.MapPost("/entries/{id:long}/correction", HistoricalRoute);

        var writes = api.MapGroup("").AddEndpointFilter(VerifyToken);
        writes.MapPost("/slips", (SendInput input, ClaimsPrincipal user, StockLedger stock) => stock.Send(input, user))
            .RequireAuthorization(Permissions.Named);
        writes.MapPost("/slips/{id:guid}/receive", (Guid id, ReceiveInput input, ClaimsPrincipal user, StockLedger stock) =>
            stock.Receive(id, input, user)).RequireAuthorization(Permissions.Named);
        writes.MapPost("/slips/{id:guid}/review", (Guid id, ReviewInput input, ClaimsPrincipal user, StockLedger stock) =>
            stock.Review(id, input, user)).RequireAuthorization(Permissions.Review);

        var adminReads = api.MapGroup("").RequireAuthorization(Permissions.Admin);
        adminReads.MapGet("/items/removed", (string? q, StockQueries stock) => stock.Search(q, removed: true));
        adminReads.MapGet("/users", (AccountService people) => people.List());
        adminReads.MapGet("/initial-loads", (InitialLoadService loads) => loads.List());
        var admin = writes.MapGroup("").RequireAuthorization(Permissions.Admin);
        admin.MapPost("/items", (NewItem input, ClaimsPrincipal user, ItemService items) => items.Add(input, user));
        admin.MapPost("/items/remove", (ProductKey input, ClaimsPrincipal user, ItemService items) =>
            items.SetRemoved(input, true, user));
        admin.MapPost("/items/restore", (ProductKey input, ClaimsPrincipal user, ItemService items) =>
            items.SetRemoved(input, false, user));
        admin.MapPost("/users", (PersonInput input, AccountService people) => people.Create(input));
        admin.MapPost("/users/{id:guid}/assign", (Guid id, AssignmentInput input, AccountService people) => people.Assign(id, input));
        admin.MapPost("/users/{id:guid}/passcode", (Guid id, PasscodeInput input, AccountService people) => people.Reset(id, input));
        admin.MapPost("/users/{id:guid}/access", (Guid id, AccessInput input, AccountService people) => people.ChangeAccess(id, input));
        admin.MapPost("/locations", (PlaceInput input, ClaimsPrincipal user, LocationService places) =>
            places.Add(input, user.Identity!.Name!));
        admin.MapPost("/locations/{id:guid}/rename", (Guid id, LabelInput input, ClaimsPrincipal user, LocationService places) =>
            places.Rename(id, input, user.Identity!.Name!));
        admin.MapPost("/locations/{id:guid}/retire", (Guid id, ClaimsPrincipal user, LocationService places) =>
            places.Retire(id, user.Identity!.Name!));
        admin.MapPost("/locations/{id:guid}/restore", (Guid id, ClaimsPrincipal user, LocationService places) =>
            places.Restore(id, user.Identity!.Name!));
        admin.MapPost("/catalogue/preview", (CatalogueService catalogue) => catalogue.Run(null));
        admin.MapPost("/catalogue/import", (Approval approval, CatalogueService catalogue) => catalogue.Run(approval));
        admin.MapPost("/initial-loads", async (InitialLoadInput input, ClaimsPrincipal user, AccountService people, InitialLoadService loads) =>
            await loads.Save(input, (await people.Require(user)).Id));
        admin.MapPost("/initial-loads/preview", (InitialCsvInput input, InitialLoadService loads) => loads.PreviewCsv(input));
    }

    private static IResult HistoricalRoute() => Results.Json(new { error = "This route has been retired. Use Send stock and Receive stock." }, statusCode: 410);

    private static async ValueTask<object?> VerifyToken(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
        var people = http.RequestServices.GetRequiredService<AccountService>();
        await people.Require(http.User);
        if (http.User.FindFirst("login") is not { } login || http.Request.Headers["X-Stock-Login"] != login.Value)
            throw new StockProblem("Session changed. Sign in again.", 401);
        return await next(invocation);
    }

    private static async ValueTask<object?> Handle(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        invocation.HttpContext.Response.Headers.CacheControl = "no-store";
        if (invocation.HttpContext.Request.Headers.TryGetValue("X-Stock-Login", out var login) &&
            login != invocation.HttpContext.User.FindFirst("login")?.Value) return Results.Unauthorized();
        try { return await next(invocation); }
        catch (StockProblem problem) { return Results.Json(new { error = problem.Message }, statusCode: problem.Status); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "Reload the page and try again." }); }
        catch (SqliteException error) when (error.SqliteErrorCode is 5 or 6)
        {
            return Results.Json(new { error = "The database is busy. Retry the same submission." }, statusCode: 503);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 5 or 6 })
        {
            return Results.Json(new { error = "The database is busy. Retry the same submission." }, statusCode: 503);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 })
        {
            return Results.Conflict(new { error = "That submission or reference is already recorded." });
        }
    }
}
