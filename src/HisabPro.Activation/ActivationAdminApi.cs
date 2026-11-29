using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HisabPro.Infrastructure.Licensing;

namespace HisabPro.Activation;

public sealed record AdminLoginRequest(string UserName, string Password);
public sealed record AdminIssueRequest(string CustomerName, string LicenseExpiresOn, int ValidDays = 7);

public static class ActivationAdminApi
{
    public static void Map(WebApplication app, ActivationLedger ledger, ActivationAdminStore admins,
        string gatewayToken, string publicOrigin)
    {
        if (gatewayToken.Length < 32) throw new InvalidOperationException("The website gateway token must contain at least 32 random characters.");
        new ActivationOffer(Guid.NewGuid().ToString("N"), publicOrigin, "/api/hisabpro/activate").Validate();
        var group = app.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            var supplied = context.HttpContext.Request.Headers["X-Activation-Gateway"].ToString();
            if (supplied.Length != gatewayToken.Length || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(gatewayToken)))
                return Results.Json(new { message = "Access denied." }, statusCode: 403);
            return await next(context);
        });
        group.MapPost("/login", (AdminLoginRequest request) =>
        {
            var result = admins.Login(request.UserName, request.Password);
            return result.Session is { } session ? Results.Ok(session) :
                Results.Json(new { message = result.Blocked ? "Too many login attempts. Wait 15 minutes and try again." : "Incorrect email or password." },
                    statusCode: result.Blocked ? 429 : 401);
        }).RequireRateLimiting("admin-login");
        group.MapGet("/session", (HttpContext context) =>
            admins.GetSession(Token(context)) is { } identity ? Results.Ok(identity) : Unauthorized());
        group.MapPost("/logout", (HttpContext context) =>
        {
            admins.Logout(Token(context));
            return Results.NoContent();
        });
        group.MapGet("/activations", (HttpContext context) =>
            admins.GetSession(Token(context)) is not null ? Results.Ok(ledger.ListRecent()) : Unauthorized());
        group.MapPost("/activations", (AdminIssueRequest request, HttpContext context) =>
        {
            if (admins.GetSession(Token(context)) is null) return Unauthorized();
            try
            {
                var expires = DateOnly.ParseExact(request.LicenseExpiresOn, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                    .AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var issued = ledger.Issue(request.CustomerName, expires, publicOrigin, request.ValidDays, "/api/hisabpro/activate");
                return Results.Ok(issued);
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException)
            { return Results.Json(new { message = "Enter a customer name, valid future license date, and activation validity from 1 to 30 days." }, statusCode: 400); }
        });
        group.MapPost("/activations/{id}/revoke", (string id, HttpContext context) =>
        {
            if (admins.GetSession(Token(context)) is null) return Unauthorized();
            if (!Guid.TryParseExact(id, "N", out _)) return Results.BadRequest();
            return ledger.Revoke(id) ? Results.Ok(new { message = "Further activation is disabled for this code." }) : Results.NotFound();
        });
    }

    private static string? Token(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
    }
    private static IResult Unauthorized() => Results.Json(new { message = "Sign in to manage activation codes." }, statusCode: 401);
}
