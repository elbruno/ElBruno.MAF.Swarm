using SwarmStudio.Web.Components;
using SwarmStudio.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddStudioObservability();
builder.AddServiceDefaults();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
// One SwarmStudioSession per Blazor circuit, so each browser session has its own run.
builder.Services.AddSwarmDashboard();
// Read once: instrumentation and the Studio indicator must agree until the app restarts.
var telemetry = new StudioTelemetry(StudioObservability.EnableSensitiveData(builder.Environment, builder.Configuration));
builder.Services.AddSingleton(telemetry);
builder.Services.AddSingleton(StudioFoundry.Configure(builder.Configuration, telemetry.SensitiveData));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapDefaultEndpoints();

app.Run();
