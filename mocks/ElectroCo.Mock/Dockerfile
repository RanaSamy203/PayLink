# ---- Build (the build context is the repository root, see docker-compose.yml) ----
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY mocks/ElectroCo.Mock/ElectroCo.Mock.csproj mocks/ElectroCo.Mock/
RUN dotnet restore mocks/ElectroCo.Mock/ElectroCo.Mock.csproj

COPY . .
RUN dotnet publish mocks/ElectroCo.Mock/ElectroCo.Mock.csproj -c Release -o /app/publish --no-restore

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
ENTRYPOINT ["dotnet", "ElectroCo.Mock.dll"]
