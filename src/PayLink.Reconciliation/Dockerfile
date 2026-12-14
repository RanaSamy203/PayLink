# ---- Build (the build context is the repository root, see docker-compose.yml) ----
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY src/PayLink.Contracts/PayLink.Contracts.csproj src/PayLink.Contracts/
COPY src/PayLink.Infrastructure/PayLink.Infrastructure.csproj src/PayLink.Infrastructure/
COPY src/PayLink.Reconciliation/PayLink.Reconciliation.csproj src/PayLink.Reconciliation/
RUN dotnet restore src/PayLink.Reconciliation/PayLink.Reconciliation.csproj

COPY . .
RUN dotnet publish src/PayLink.Reconciliation/PayLink.Reconciliation.csproj -c Release -o /app/publish --no-restore

# ---- Run ----
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PayLink.Reconciliation.dll"]
