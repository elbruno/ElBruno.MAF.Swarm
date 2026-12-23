using FoundrySwarm;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry.Hosting;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using SwarmStudio.Web;

namespace SwarmStudio.Writer;

internal static class WriterApp
{
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        builder.Services.AddStudioObservability();
        builder.AddServiceDefaults();
        builder.Services.AddHttpContextAccessor();
        var configured = FoundryModel.IsProjectEndpoint(builder.Configuration["Foundry:Endpoint"]?.Trim() ?? "", out _) &&
            !string.IsNullOrWhiteSpace(builder.Configuration["Foundry:Deployment"]);
        var sensitive = StudioObservability.EnableSensitiveData(builder.Environment, builder.Configuration);
        if (configured)
        {
            builder.AddFoundryResponses(services => CreateAgent(services, sensitive));
        }

        var app = builder.Build();
        app.MapDefaultEndpoints();
        if (!configured)
        {
            // Studio must still be able to start and explain setup.
            app.MapGet("/readiness", () => Results.Ok());
            app.MapPost("/responses", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
            return app;
        }

        app.Use(AuthorizeTurnAsync);
        app.MapFoundryResponses();
        return app;
    }

    private static async Task AuthorizeTurnAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (request.Path == "/readiness" || request.Path == "/health" || request.Path == "/alive")
        {
            await next(context);
            return;
        }

        var bearer = request.Headers.Authorization.ToString();
        if (!request.IsHttps || !HttpMethods.IsPost(request.Method) || request.Path != "/responses" ||
            !bearer.StartsWith("Bearer ", StringComparison.Ordinal) || !IsCapability(bearer[7..]))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // The host authorizes the capability before Responses hosting can load history or run a model.
        request.Headers.Remove("Authorization");
        var clients = context.RequestServices.GetRequiredService<IHttpClientFactory>();
        using var http = clients.CreateClient("studio");
        await using var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri("https://swarmstudio/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = bearer }
        }, http);

        McpClient mcp;
        try
        {
            mcp = await McpClient.CreateAsync(transport, cancellationToken: context.RequestAborted);
        }
        catch (Exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await using (mcp)
        {
            var tools = await mcp.ListToolsAsync(cancellationToken: context.RequestAborted);
            context.Items[typeof(McpClient)] = tools;
            await next(context);
        }
    }

    private static bool IsCapability(string value) =>
        Convert.TryFromBase64String(value, stackalloc byte[32], out var size) && size == 32;

    private static AIAgent CreateAgent(IServiceProvider services, bool sensitive)
    {
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var model = new WriterModel(services.GetRequiredService<IChatClient>(), accessor);
        var writer = new ChatClientAgent(StudioObservability.InstrumentClient(model, sensitive), new ChatClientAgentOptions
        {
            Name = "writer",
            ChatOptions = new ChatOptions { Instructions = ArticleWriter.Instructions(article: false) },
            UseProvidedChatClientAsIs = true
        });

        var withBlackboard = writer.AsBuilder()
            .Use(async (messages, session, options, next, cancellationToken) =>
            {
                var tools = (IEnumerable<AITool>)accessor.HttpContext!.Items[typeof(McpClient)]!;
                var run = options?.Clone() as ChatClientAgentRunOptions ?? new ChatClientAgentRunOptions();
                var chat = run.ChatOptions?.Clone() ?? new ChatOptions();
                chat.Tools = [.. tools];
                run.ChatOptions = chat;
                await next(messages, session, run, cancellationToken);
            })
            .Build();

        return StudioObservability.InstrumentAgent(withBlackboard, sensitive);
    }
}
