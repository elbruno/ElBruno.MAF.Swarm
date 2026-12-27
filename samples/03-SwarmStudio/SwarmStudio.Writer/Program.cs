using FoundrySwarm;
using Microsoft.Extensions.AI;
using SwarmStudio.Writer;

var builder = WebApplication.CreateBuilder(args);
if (FoundryModel.IsProjectEndpoint(builder.Configuration["Foundry:Endpoint"]?.Trim() ?? "", out var endpoint) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Foundry:Deployment"]))
{
    var deployment = builder.Configuration["Foundry:Deployment"]!.Trim();
    builder.Services.AddSingleton<IChatClient>(_ => FoundryModel.Create(endpoint, deployment, disableRetries: true));
}
WriterApp.Build(builder).Run();
