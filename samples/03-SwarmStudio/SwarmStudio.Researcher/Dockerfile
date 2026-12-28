FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY samples/02-FoundrySwarm/ArticleAgentInstructions.cs samples/02-FoundrySwarm/FoundryChatClient.cs samples/02-FoundrySwarm/FoundryModel.cs samples/02-FoundrySwarm/
COPY samples/03-SwarmStudio/SwarmStudio.Web/StudioObservability.cs samples/03-SwarmStudio/SwarmStudio.Web/
COPY samples/03-SwarmStudio/SwarmStudio.ServiceDefaults/ samples/03-SwarmStudio/SwarmStudio.ServiceDefaults/
COPY samples/03-SwarmStudio/SwarmStudio.WorkerDefaults/ samples/03-SwarmStudio/SwarmStudio.WorkerDefaults/
COPY samples/03-SwarmStudio/SwarmStudio.Researcher/ samples/03-SwarmStudio/SwarmStudio.Researcher/
RUN dotnet publish samples/03-SwarmStudio/SwarmStudio.Researcher/SwarmStudio.Researcher.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "SwarmStudio.Researcher.dll"]
