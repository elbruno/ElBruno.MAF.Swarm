using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using FoundrySwarm;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using SwarmStudio.Web;

namespace SwarmStudio.WorkerDefaults;

public static class SwarmWorker
{
    internal const string CapabilityHeader = "X-Swarm-Capability";
    internal const string HostedCapabilityHeader = "x-client-swarm-capability";
    internal const string WorkerHeader = "X-Swarm-Worker";
    internal static bool IsWorker(string name) => name is "researcher" or "writer" or "reviewer";

    public static void Run(string[] args, string name, string instructions)
    {
        var builder = WebApplication.CreateBuilder(args);
        Build(builder, name, instructions).Run();
    }

    internal static WebApplication Build(WebApplicationBuilder builder, string name, string instructions,
        Func<IChatClient>? createModel = null, int hostedPort = 8088, TimeSpan? hostedTimeout = null)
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
        Uri? hostedBlackboard = null;
        if (builder.Configuration["SwarmStudio:HostedWriter"] is { } profile)
        {
            if (!bool.TryParse(profile, out var hosted))
            {
                throw new InvalidOperationException("SwarmStudio:HostedWriter must be true or false.");
            }

            if (hosted)
            {
                if (name != "writer" || allWorkersContainer || legacyWriterContainer ||
                    builder.Configuration.GetSection("services:swarmstudio").Exists())
                {
                    throw new InvalidOperationException("The Hosted Writer profile cannot run as another role or alongside Aspire worker hosting.");
                }

                if (!Uri.TryCreate(builder.Configuration["SwarmStudio:HostedBlackboard"], UriKind.Absolute, out hostedBlackboard) ||
                    hostedBlackboard is not
                    {
                        Scheme: "https", Host: "127.0.0.1" or "localhost", AbsolutePath: "/mcp",
                        UserInfo: "", Query: "", Fragment: ""
                    })
                {
                    throw new InvalidOperationException("SwarmStudio:HostedBlackboard must be a loopback HTTPS /mcp endpoint.");
                }

                if (createModel is null)
                {
                    createModel = ConfigureHostedModel(builder.Configuration);
                }

                builder.WebHost.PreferHostingUrls(false).ConfigureKestrel(options =>
                {
                    // Do not load configured endpoints alongside the local contract listener.
                    options.Configure(new ConfigurationManager());
                    options.Listen(IPAddress.Loopback, hostedPort, listener => listener.Protocols = HttpProtocols.Http1);
                });
                builder.Services.AddHttpClient("hosted-blackboard", client => client.Timeout = Timeout.InfiniteTimeSpan)
                    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                    {
                        AllowAutoRedirect = false,
                        UseCookies = false,
                        UseProxy = false
                    })
                    .RedactLoggedHeaders(_ => true);
                builder.Services.AddRequestTimeouts(options => options.DefaultPolicy =
                    new RequestTimeoutPolicy { Timeout = hostedTimeout ?? TimeSpan.FromMinutes(2) });
            }
        }

        if (allWorkersContainer || legacyWriterContainer)
        {
            if (!Uri.TryCreate(builder.Configuration["services:swarmstudio:https:0"], UriKind.Absolute, out containerBlackboard))
            {
                throw new InvalidOperationException("A container worker requires an Aspire HTTPS reference to Web.");
            }
        }

        builder.AddServiceDefaults(containerBlackboard);
        builder.Services.AddHttpContextAccessor();

        var isHosted = hostedBlackboard is not null;
        var sensitive = !isHosted && StudioObservability.EnableSensitiveData(builder.Environment, builder.Configuration);
        if (isHosted)
        {
            builder.Services.AddFoundryResponses(services => CreateAgent(services, name, instructions, sensitive, hosted: true));
        }
        else if (FoundryModel.IsProjectEndpoint(builder.Configuration["Foundry:Endpoint"]?.Trim() ?? "", out var endpoint) &&
            builder.Configuration["Foundry:Deployment"]?.Trim() is { Length: > 0 } deployment)
        {
            createModel ??= () => FoundryModel.Create(endpoint, deployment, disableRetries: true, apiKey: builder.Configuration["Foundry:ApiKey"]);
            builder.AddFoundryResponses(services => CreateAgent(services, name, instructions, sensitive, hosted: false));
        }
        else
        {
            createModel = null;
        }

        if (createModel is { } modelFactory)
        {
            builder.Services.AddSingleton(_ => modelFactory());
        }

        var app = builder.Build();
        app.MapDefaultEndpoints();
        app.MapGet("/readiness", () => Results.Ok());
        if (createModel is null)
        {
            app.MapPost("/responses", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
            return app;
        }

        if (isHosted)
        {
            app.UseRequestTimeouts();
        }
        app.Use((context, next) => AuthorizeTurnAsync(context, next, name, hostedBlackboard));
        app.MapFoundryResponses();
        return app;
    }

    private static async Task AuthorizeTurnAsync(HttpContext context, RequestDelegate next, string workerName, Uri? hostedBlackboard)
    {
        var request = context.Request;
        if (request.Path.Value is "/readiness" or "/health" or "/alive")
        {
            await next(context);
            return;
        }

        var hosted = hostedBlackboard is not null;
        var values = request.Headers[hosted ? HostedCapabilityHeader : CapabilityHeader];
        if ((!hosted && !request.IsHttps) || !HttpMethods.IsPost(request.Method) || request.Path != "/responses" ||
            values.Count != 1 || values[0] is not { } capability ||
            !(hosted ? IsHostedCapability(capability) : IsCapability(capability)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        request.Headers.Remove(CapabilityHeader);
        request.Headers.Remove("Authorization");
        Uri callback;
        if (hostedBlackboard is not null)
        {
            foreach (var header in request.Headers.Keys.Where(key => key.StartsWith("x-client-", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("x-agent-", StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                request.Headers.Remove(header);
            }

            request.Headers.Remove(WorkerHeader);
            // The loopback listener has no trusted platform identity. Each turn carries its own Blackboard context.
            request.Headers["x-agent-user-id"] = Guid.NewGuid().ToString("N");
            callback = hostedBlackboard;
        }
        else
        {
            var endpoint = context.RequestServices.GetRequiredService<IConfiguration>()["services:swarmstudio:https:0"];
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var host))
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            callback = new Uri(host, "/mcp");
        }

        using var client = context.RequestServices.GetRequiredService<IHttpClientFactory>()
            .CreateClient(hosted ? "hosted-blackboard" : "studio");
        await using var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = callback,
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
        catch (McpException error) when (!authorized && !context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = hosted ? HostedCallbackFailure(context, error) : StatusCodes.Status403Forbidden;
        }
        catch (HttpRequestException error) when (!authorized && !context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = hosted ? HostedCallbackFailure(context, error) : StatusCodes.Status503ServiceUnavailable;
        }
    }

    private static int HostedCallbackFailure(HttpContext context, Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
            {
                return StatusCodes.Status403Forbidden;
            }
        }

        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(SwarmWorker));
        logger.LogWarning("The Hosted Writer Blackboard callback could not be established.");
        return StatusCodes.Status503ServiceUnavailable;
    }

    private static bool IsCapability(string value) =>
        Convert.TryFromBase64String(value, stackalloc byte[32], out var size) && size == 32;

    internal static bool IsHostedCapability(string value) =>
        value.Length == 44 && IsCapability(value);

    private static Func<IChatClient> ConfigureHostedModel(IConfiguration configuration)
    {
        if (!Uri.TryCreate(configuration["SwarmStudio:HostedModelEndpoint"], UriKind.Absolute, out var endpoint) ||
            !FoundryModel.IsStandardProjectEndpoint(endpoint) ||
            configuration["SwarmStudio:HostedModelDeployment"]?.Trim() is not { Length: > 0 } deployment)
        {
            throw new InvalidOperationException("Hosted Writer requires a standard HostedModelEndpoint and a HostedModelDeployment.");
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IDENTITY_HEADER")))
        {
            throw new InvalidOperationException("Hosted Writer requires the Hosted Agent token service.");
        }

        return () => CreateHostedModel(endpoint, deployment, new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));
    }

    internal static IChatClient CreateHostedModel(Uri endpoint, string deployment, TokenCredential credential,
        PipelineTransport? transport = null) =>
        FoundryModel.CreateProject(endpoint, deployment, credential, disableRetries: true, transport: transport);

    private static AIAgent CreateAgent(IServiceProvider services, string name, string instructions, bool sensitive, bool hosted)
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
                var context = accessor.HttpContext;
                if (context?.Items[typeof(McpClient)] is not IEnumerable<AITool> tools)
                {
                    throw new InvalidOperationException("The worker has no active Blackboard turn.");
                }
                var run = options?.Clone() as ChatClientAgentRunOptions ?? new ChatClientAgentRunOptions();
                var chat = run.ChatOptions?.Clone() ?? new ChatOptions();
                chat.Tools = [.. chat.Tools ?? [], .. tools];
                run.ChatOptions = chat;
                using var requestLifetime = hosted
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, context.RequestAborted)
                    : null;
                await next(messages, session, run, requestLifetime?.Token ?? cancellationToken);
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
            // SSE sends its headers before inference; its usage belongs in the terminal event.
            if (!context.Response.HasStarted)
            {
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
        }

        var response = await meter.GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }
}
