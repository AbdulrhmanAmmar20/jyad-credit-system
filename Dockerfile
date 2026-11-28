FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first so the package layer is cached until a project file changes.
COPY global.json Directory.Build.props ./
COPY src/CreditSystem.Domain/CreditSystem.Domain.csproj src/CreditSystem.Domain/
COPY src/CreditSystem.Infrastructure/CreditSystem.Infrastructure.csproj src/CreditSystem.Infrastructure/
COPY src/CreditSystem.Api/CreditSystem.Api.csproj src/CreditSystem.Api/
RUN dotnet restore src/CreditSystem.Api/CreditSystem.Api.csproj

COPY src/ src/
RUN dotnet publish src/CreditSystem.Api/CreditSystem.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "CreditSystem.Api.dll"]
