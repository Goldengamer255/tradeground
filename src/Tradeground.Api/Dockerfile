# syntax=docker/dockerfile:1
# Build from the repository root:
#   docker build -f src/Tradeground.Api/Dockerfile -t tradeground-api .

# ---- Stage 1: build with the full SDK (~800 MB, thrown away afterwards) ----
# Publishing the API also publishes the Blazor browser app (Tradeground.Web) into its wwwroot.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# Copy only project files first and restore. Docker caches this layer, so NuGet packages
# are re-downloaded only when a .csproj or package version changes, not on every code edit.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Tradeground.Engine/Tradeground.Engine.csproj src/Tradeground.Engine/
COPY src/Tradeground.Game/Tradeground.Game.csproj src/Tradeground.Game/
COPY src/Tradeground.Contracts/Tradeground.Contracts.csproj src/Tradeground.Contracts/
COPY src/Tradeground.Web/Tradeground.Web.csproj src/Tradeground.Web/
COPY src/Tradeground.Api/Tradeground.Api.csproj src/Tradeground.Api/
RUN dotnet restore src/Tradeground.Api/Tradeground.Api.csproj -p:ContainerBuild=true

COPY src/ src/
# ContainerBuild=true precompiles the server for Linux (see Tradeground.Api.csproj) to start faster.
RUN dotnet publish src/Tradeground.Api/Tradeground.Api.csproj \
    --configuration Release --no-restore -p:ContainerBuild=true --output /app

# ---- Stage 2: run with just the ASP.NET runtime ----
# "Chiseled" = Ubuntu stripped to only what .NET needs: no shell, no package manager, about half the
# size of the regular image. Smaller downloads mean faster cold starts, and there is far less for an
# attacker to use. "Composite" ships ASP.NET itself precompiled, which also speeds up startup.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-composite AS runtime
WORKDIR /app
COPY --from=build /app .

# Never run as root inside the container. APP_UID is a non-root user built into the image
# (chiseled images have no root shell anyway; this makes it explicit).
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Tradeground.Api.dll"]
