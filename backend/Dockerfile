# Build context = repository root (see docker-compose.yml):  docker build -f backend/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY backend/Directory.Build.props backend/
COPY backend/src/ backend/src/
RUN dotnet publish backend/src/FeeLedger.Api/FeeLedger.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
# tzdata is present in the Debian-based aspnet image; BusinessDay also falls back to a fixed +06:00 zone if it is missing.
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
# Configuration is supplied at runtime (never baked into the image):
#   ConnectionStrings__Postgres, ConnectionStrings__Redis, Database__AutoMigrate (default true)
USER $APP_UID
ENTRYPOINT ["dotnet", "FeeLedger.Api.dll"]
