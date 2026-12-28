using System.Text;
using ElBruno.MAF.Swarm.Dashboard;
using SwarmStudio.Monitoring;
using SwarmStudio.Observer;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration.GetSection("Foundry").Exists() || !string.IsNullOrEmpty(builder.Configuration["Parameters:foundryApiKey"]))
{
    throw new InvalidOperationException("Remove inference settings from the observer environment.");
}
builder.AddServiceDefaults();
builder.Services.AddRazorComponents().AddInteractiveServerComponents(options =>
    options.DisconnectedCircuitRetentionPeriod = TimeSpan.Zero);
builder.Services.AddSwarmDashboard();
var settings = builder.Configuration.GetSection("Monitor");
builder.Services.AddSingleton(_ => MonitorReader.Connect(new Uri(settings["Origin"]!), settings["Token"]!));
var viewer = settings["ViewerPassword"];
var expected = viewer?.Trim().Length >= 16 && viewer != settings["Token"]
    ? "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("viewer:" + viewer)) : null;

var app = builder.Build();
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/readiness")
    {
        await next();
        return;
    }
    if (!MonitorContract.Local(context) || context.Request.Headers.Origin is { Count: > 0 } origin &&
        origin.ToString() != $"https://{context.Request.Host}")
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    if (expected is null)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync("Observer locked. Set the separate observerPassword Aspire secret (16+ characters) and restart.");
        return;
    }
    if (!MonitorContract.Authorized(context, expected))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"Studio observer\", charset=\"UTF-8\"";
        return;
    }
    context.Response.Headers.ContentSecurityPolicy = "img-src 'self' data:; frame-ancestors 'none'; base-uri 'self'";
    await next();
});
app.MapHealthChecks("/readiness");
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
