using FoundrySwarm;
using Microsoft.Extensions.AI;
using SwarmStudio.Writer;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<IChatClient>(_ => FoundryModel.Create(
    new Uri(builder.Configuration["Foundry:Endpoint"]!.Trim()), builder.Configuration["Foundry:Deployment"]!.Trim(), disableRetries: true));
WriterApp.Build(builder).Run();
