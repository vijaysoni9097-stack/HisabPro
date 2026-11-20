using HisabPro.Relay;
var builder = WebApplication.CreateBuilder(args);
// No request bodies, bearer credentials, invitations or business messages in logs.
var app = builder.Build();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.MapGet("/health", () => Results.Ok(new { status = "ready" }));
var relay = new RelayRooms();
app.Map("/relay/{room}/{device:guid}", relay.AcceptAsync);
app.Run();
public partial class Program;
