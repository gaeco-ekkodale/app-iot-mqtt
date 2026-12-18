# Build context: the repository root (docker build -f Server/Api/Dockerfile .), like the simulator image:
# both build Server/Sparkplug (codec on the Eclipse Tahu protobuf definition).
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:80
EXPOSE 80

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["Directory.Build.props", "./"]
COPY ["Server/Api/Api.csproj", "Server/Api/"]
COPY ["Server/Domain/Domain.csproj", "Server/Domain/"]
COPY ["Server/Infrastructure/Infrastructure.csproj", "Server/Infrastructure/"]
COPY ["Server/Sparkplug/Sparkplug.csproj", "Server/Sparkplug/"]

# The gaeco packages (Gaeco.Access.Projection, Gaeco.Graph.Contracts, Gaeco.Graph.Projection,
# Gaeco.UseCase.Projection) come from the gaeco feed: the build needs a NuGet config with its
# credentials as build secret "nugetconfig" (_docker/nuget.config.example).
RUN --mount=type=secret,id=nugetconfig \
    dotnet restore "Server/Api/Api.csproj" --configfile /run/secrets/nugetconfig

COPY Server/ Server/

WORKDIR "/src/Server/Api"
RUN dotnet publish "Api.csproj" -c Release -o /app/publish --no-restore

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
# The non-root user of the .NET images; Docker lets it bind port 80 inside the container.
USER $APP_UID
ENTRYPOINT ["dotnet", "Gaeco.IotMqtt.Api.dll"]
