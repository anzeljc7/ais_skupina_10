# Build context: services/ (see docker-compose.yml in the repository root)
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Premium.Api/Premium.Api.csproj src/Premium.Api/
RUN dotnet restore src/Premium.Api/Premium.Api.csproj
COPY src/Premium.Api/ src/Premium.Api/
RUN dotnet publish src/Premium.Api/Premium.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=5s --retries=5 CMD ["dotnet", "Premium.Api.dll", "--health-check"]
ENTRYPOINT ["dotnet", "Premium.Api.dll"]
