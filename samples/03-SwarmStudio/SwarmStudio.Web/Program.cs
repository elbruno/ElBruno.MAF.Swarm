using FoundrySwarm;
using SwarmStudio.Monitoring;
using SwarmStudio.Web.Components;
using SwarmStudio.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddStudioObservability();
builder.AddServiceDefaults();
builder.Services.AddHttpContextAccessor();
TurnBridge.AddBlackboard(builder.Services);
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
// One SwarmStudioSession per Blazor circuit, so each browser session has its own run.
builder.Services.AddSwarmDashboard();
builder.Services.AddScoped<StudioHistoryAccess>();
builder.Services.AddScoped<StudioRecordingLifecycle>(services =>
    new StudioRecordingLifecycle(historyAccess: services.GetRequiredService<StudioHistoryAccess>()));
// Read once: instrumentation and the Studio indicator must agree until the app restarts.
var telemetry = new StudioTelemetry(StudioObservability.EnableSensitiveData(builder.Environment, builder.Configuration));
builder.Services.AddSingleton(telemetry);
var feed = new MonitorFeed(builder.Configuration["Monitor:ApprovedObjectiveHash"],
    builder.Configuration["Monitor:Application"] ?? MonitorContract.DefaultApplication);
var approvedDeployment = builder.Configuration["Monitor:ApprovedDeployment"];
var externalReviewerProfile = builder.Configuration["SwarmStudio:Profile"]?.Trim() == ExternalReviewContext.Profile;
builder.Services.AddSingleton(services => StudioFoundry.Configure(builder.Configuration, (endpoint, deployment, request) =>
    feed.ObserveAsync(request, externalReviewerProfile
        ? StudioTemplates.ExternalReviewerAgents(deployment == approvedDeployment ? deployment : null)
        : StudioTemplates.Agents(deployment == approvedDeployment ? deployment : null), observed =>
        StudioFoundry.RunAsync(() => FoundryModel.Create(endpoint, deployment, disableRetries: true,
            apiKey: builder.Configuration["Foundry:ApiKey"]), services, observed, telemetry.SensitiveData))));

var app = builder.Build();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/history"))
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null ||
            (!System.Net.IPAddress.IsLoopback(address) && !address.Equals(System.Net.IPAddress.IPv6Loopback)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

TurnBridge.MapBlackboard(app);
if (builder.Configuration["Monitor:Token"] is not null)
{
    feed.Map(app);
}
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/monitor"),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
app.UseHttpsRedirection();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapDefaultEndpoints();

app.Run();
