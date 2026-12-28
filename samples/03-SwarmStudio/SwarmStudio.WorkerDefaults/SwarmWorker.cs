using System.Text.Json;
using FoundrySwarm;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using SwarmStudio.Web;

namespace SwarmStudio.WorkerDefaults;

public static class SwarmWorker
{
    internal const string CapabilityHeader = "X-Swarm-Capability";
    internal const string WorkerHeader = "X-Swarm-Worker";
    internal static bool IsWorker(string name) => name is "researcher" or "writer" or "reviewer";

    public static void Run(string[] args, string name, string instructions)
    {
        var builder = WebApplication.CreateBuilder(args);
        Build(builder, name, instructions).Run();
    }

    internal static WebApplication Build(WebApplicationBuilder builder, string name, string instructions,
        Func<IChatClient>? createModel = null)
    {
        if (!IsWorker(name))
        {
            throw new ArgumentOutOfRangeException(nameof(name), "The worker name must be a registered Swarm role.");
        }

        builder.Services.AddStudioObservability();
        Uri? containerBlackboard = null;
        var allWorkersContainer = bool.TryParse(builder.Configuration["SwarmStudio:ContainerWorker"], out var configuredContainer) && configuredContainer;
        var legacyWriterContainer = name == "writer" &&
            bool.TryParse(builder.Configuration["SwarmStudio:WriterContainer"], out var configuredWriterContainer) &&
            configuredWriterContainer;
        if (allWorkersContainer || legacyWriterContainer)
        {
            if (!Uri.TryCreate(builder.Configuration["services:swarmstudio:https:0"], UriKind.Absolute, out containerBlackboard))
            {
                throw new InvalidOperationException("A container worker requires an Aspire HTTPS reference to Web.");
            }
        }

        builder.AddServiceDefaults(containerBlackboard);
        builder.Services.AddHttpContextAccessor();

        var configured = FoundryModel.IsProjectEndpoint(builder.Configuration["Foundry:Endpoint"]?.Trim() ?? "", out var endpoint) &&
            !string.IsNullOrWhiteSpace(builder.Configuration["Foundry:Deployment"]);
        var sensitive = StudioObservability.EnableSensitiveData(builder.Environment, builder.Configuration);
        if (configured)
        {
            var deployment = builder.Configuration["Foundry:Deployment"]!.Trim();
            builder.Services.AddSingleton(_ => createModel?.Invoke() ??
                FoundryModel.Create(endpoint, deployment, disableRetries: true, apiKey: builder.Configuration["Foundry:ApiKey"]));
            builder.AddFoundryResponses(services => CreateAgent(services, name, instructions, sensitive));
        }

        var app = builder.Build();
        app.MapDefaultEndpoints();
        app.MapGet("/readiness", () => Results.Ok());
        if (!configured)
        {
            app.MapPost("/responses", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
            return app;
        }

        app.Use((context, next) => AuthorizeTurnAsync(context, next, name));
        app.MapFoundryResponses();
        return app;
    }

    private static async Task AuthorizeTurnAsync(HttpContext context, RequestDelegate next, string workerName)
    {
        var request = context.Request;
        if (request.Path.Value is "/readiness" or "/health" or "/alive")
        {
            await next(context);
            return;
        }

        var capability = request.Headers[CapabilityHeader].ToString();
        if (!request.IsHttps || !HttpMethods.IsPost(request.Method) || request.Path != "/responses" ||
            !IsCapability(capability))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        request.Headers.Remove(CapabilityHeader);
        request.Headers.Remove("Authorization");
        var endpoint = context.RequestServices.GetRequiredService<IConfiguration>()["services:swarmstudio:https:0"];
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var host))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using var client = context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("studio");
        await using var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(host, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string>
            {
                ["Authorization"] = $"Bearer {capability}",
                [WorkerHeader] = workerName
            }
        }, client);

        var authorized = false;
        try
        {
            await using var mcp = await McpClient.CreateAsync(transport, cancellationToken: context.RequestAborted);
            context.Items[typeof(McpClient)] = await mcp.ListToolsAsync(cancellationToken: context.RequestAborted);
            authorized = true;
            await next(context);
        }
        catch (McpException) when (!authorized && !context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        }
        catch (HttpRequestException) when (!authorized && !context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    private static bool IsCapability(string value) =>
        Convert.TryFromBase64String(value, stackalloc byte[32], out var size) && size == 32;

    private static AIAgent CreateAgent(IServiceProvider services, string name, string instructions, bool sensitive)
    {
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var model = new WorkerModel(services.GetRequiredService<IChatClient>(), accessor, name);
        var agent = new ChatClientAgent(StudioObservability.InstrumentClient(model, sensitive),
            new ChatClientAgentOptions
            {
                Name = name,
                ChatOptions = new ChatOptions { Instructions = instructions },
                UseProvidedChatClientAsIs = true
            });

        var withBlackboard = agent.AsBuilder()
            .Use(async (messages, session, options, next, cancellationToken) =>
            {
                var tools = (IEnumerable<AITool>)accessor.HttpContext!.Items[typeof(McpClient)]!;
                var run = options?.Clone() as ChatClientAgentRunOptions ?? new ChatClientAgentRunOptions();
                var chat = run.ChatOptions?.Clone() ?? new ChatOptions();
                chat.Tools = [.. chat.Tools ?? [], .. tools];
                run.ChatOptions = chat;
                await next(messages, session, run, cancellationToken);
            })
            .Build();

        return StudioObservability.InstrumentAgent(withBlackboard, sensitive);
    }
}

internal sealed class WorkerModel(IChatClient model, IHttpContextAccessor accessor, string workerName) : DelegatingChatClient(model)
{
    public override object? GetService(Type serviceType, object? serviceKey = null)
    {
        var service = base.GetService(serviceType, serviceKey);
        return service is ChatClientMetadata metadata
            ? new ChatClientMetadata(metadata.ProviderName, null, metadata.DefaultModelId)
            : service;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var context = accessor.HttpContext!;
        // The model is shared, but each HTTP turn needs its own meter across tool follow-ups.
        if (context.Items[typeof(WorkerModel)] is not FoundryChatClient meter)
        {
            meter = new FoundryChatClient(InnerClient, workerName, verbose: false, report: _ => { });
            context.Items[typeof(WorkerModel)] = meter;
            context.Response.OnStarting(() =>
            {
                var usage = meter.Snapshot();
                context.Response.Headers["X-Swarm-Model-Calls"] = usage.Calls.ToString();
                context.Response.Headers["X-Swarm-Model-Ticks"] = usage.Duration.Ticks.ToString();
                if (usage.UsageIncomplete || usage.CachedInputIncomplete || usage.CachedInput is null)
                {
                    context.Response.Headers["X-Swarm-Partial-Usage"] = JsonSerializer.Serialize(usage with { Failure = null });
                }

                return Task.CompletedTask;
            });
        }

        var response = await meter.GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }
}
