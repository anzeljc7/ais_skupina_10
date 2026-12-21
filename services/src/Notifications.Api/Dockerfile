# Build context: services/ (see docker-compose.yml in the repository root)
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Insurance.Common/Insurance.Common.csproj src/Insurance.Common/
COPY src/Insurance.Events/Insurance.Events.csproj src/Insurance.Events/
COPY src/Notifications.Api/Notifications.Api.csproj src/Notifications.Api/
RUN dotnet restore src/Notifications.Api/Notifications.Api.csproj
COPY src/Insurance.Common/ src/Insurance.Common/
COPY src/Insurance.Events/ src/Insurance.Events/
COPY src/Notifications.Api/ src/Notifications.Api/
RUN dotnet publish src/Notifications.Api/Notifications.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=10s --retries=5 CMD ["dotnet", "Notifications.Api.dll", "--health-check"]
ENTRYPOINT ["dotnet", "Notifications.Api.dll"]
