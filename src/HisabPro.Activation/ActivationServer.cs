using HisabPro.Infrastructure.Licensing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;

namespace HisabPro.Activation;

public static class ActivationServer
{
    public static WebApplication Create(ActivationLedger ledger, string[]? args = null,
        ActivationAdminStore? admins = null, string? gatewayToken = null, string publicOrigin = "https://www.engineersquare.in")
    {
        var builder = WebApplication.CreateBuilder(args ?? []);
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 4096);
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("activation", limit =>
            {
                limit.PermitLimit = 30;
                limit.Window = TimeSpan.FromMinutes(1);
                limit.QueueLimit = 0;
            });
            options.AddFixedWindowLimiter("admin-login", limit =>
            {
                limit.PermitLimit = 10;
                limit.Window = TimeSpan.FromMinutes(1);
                limit.QueueLimit = 0;
            });
        });
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (Exception exception) when (exception is SqliteException or IOException or CryptographicException)
            {
                context.Response.StatusCode = 503;
                await context.Response.WriteAsJsonAsync(new { message = "Activation management is temporarily unavailable." });
            }
        });
        app.UseRateLimiter();
        if (admins is not null && gatewayToken is not null)
            ActivationAdminApi.Map(app, ledger, admins, gatewayToken, publicOrigin);
        app.MapGet("/health", () => Results.Ok(new { status = "ready" }));
        app.MapPost("/v1/activate", (ActivationRequest request, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                var result = ledger.Redeem(request);
                return Results.Json(result.Response, statusCode: result.StatusCode);
            }
            catch (Exception exception) when (exception is SqliteException or IOException or CryptographicException)
            {
                // Do not log request bodies, codes, private keys or signed licenses.
                return Results.Json(new ActivationResponse(null, "The activation service is unavailable. Please try again later."), statusCode: 503);
            }
        }).RequireRateLimiting("activation");
        return app;
    }
}
