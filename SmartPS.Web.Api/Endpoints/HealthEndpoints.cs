using System.Net;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// /health/live: công khai cho dịch vụ giám sát uptime (chỉ trả "Healthy", SEC-98).
/// /health/ready: kiểm tra SQL Server, chỉ gọi được từ chính máy chủ.
/// </summary>
internal static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapMethods("/health/live", [HttpMethods.Get, HttpMethods.Head], () => TypedResults.Text("Healthy"))
            .AllowAnonymous()
            .ExcludeFromDescription();

        app.MapGet("/health/ready", ReadyAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }

    private static async Task<Results<ContentHttpResult, NotFound>> ReadyAsync(
        HttpContext context, IDbContextFactory<SmartPsDbContext> dbFactory, CancellationToken ct)
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote) || context.Request.Headers.ContainsKey("CF-Connecting-IP"))
        {
            return TypedResults.NotFound();
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Database.CanConnectAsync(ct)
            ? TypedResults.Text("Healthy")
            : TypedResults.Text("Unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}
