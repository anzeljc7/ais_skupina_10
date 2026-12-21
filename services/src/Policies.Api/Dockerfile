# Build context: services/ (see docker-compose.yml in the repository root)
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Insurance.Common/Insurance.Common.csproj src/Insurance.Common/
COPY src/Insurance.Documents/Insurance.Documents.csproj src/Insurance.Documents/
COPY src/Policies.Api/Policies.Api.csproj src/Policies.Api/
RUN dotnet restore src/Policies.Api/Policies.Api.csproj
COPY src/Insurance.Common/ src/Insurance.Common/
COPY src/Insurance.Documents/ src/Insurance.Documents/
COPY src/Policies.Api/ src/Policies.Api/
RUN dotnet publish src/Policies.Api/Policies.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=10s --retries=5 CMD ["dotnet", "Policies.Api.dll", "--health-check"]
ENTRYPOINT ["dotnet", "Policies.Api.dll"]
