# ---- Build ----
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Restore first (only the project files), so Docker can cache the packages.
COPY src/PayLink.Contracts/PayLink.Contracts.csproj src/PayLink.Contracts/
COPY src/PayLink.Infrastructure/PayLink.Infrastructure.csproj src/PayLink.Infrastructure/
COPY src/PayLink.Api/PayLink.Api.csproj src/PayLink.Api/
COPY src/PayLink.Billers/PayLink.Billers.csproj src/PayLink.Billers/
RUN dotnet restore src/PayLink.Api/PayLink.Api.csproj

COPY . .
RUN dotnet publish src/PayLink.Api/PayLink.Api.csproj -c Release -o /app/publish --no-restore

# ---- Run ----
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
# curl is used by the container health check in docker-compose.yml.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PayLink.Api.dll"]
