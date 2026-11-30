# syntax=docker/dockerfile:1
# BirraPoint API — multi-stage image (FR-043, constitution Containerization constraint).
# Build context is the repo root (needs Directory.*.props, .editorconfig, BirraPoint.ServiceDefaults and
# the BuildingBlocks.* projects the API references; .editorconfig carries the analyzer settings the
# warnings-as-errors build depends on). The root .dockerignore keeps src/Birrapoint.Web/, infra/ and docs out:
#   docker build -f src/BirraPoint.Host/Dockerfile .
# No secrets or environment-specific configuration are baked in: connection strings, Keycloak,
# SMTP and Frontend__BaseUrl all arrive as environment variables at container start (FR-046).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, from project files only, so the layer is cached across source-only changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Aspire/BirraPoint.ServiceDefaults/BirraPoint.ServiceDefaults.csproj src/Aspire/BirraPoint.ServiceDefaults/
COPY src/BuildingBlocks/BuildingBlocks.Audit/BuildingBlocks.Audit.csproj src/BuildingBlocks/BuildingBlocks.Audit/
COPY src/BuildingBlocks/BuildingBlocks.DaprSecrets/BuildingBlocks.DaprSecrets.csproj src/BuildingBlocks/BuildingBlocks.DaprSecrets/
COPY src/BuildingBlocks/BuildingBlocks.EmailSender/BuildingBlocks.EmailSender.csproj src/BuildingBlocks/BuildingBlocks.EmailSender/
COPY src/BuildingBlocks/BuildingBlocks.Identity/BuildingBlocks.Identity.csproj src/BuildingBlocks/BuildingBlocks.Identity/
COPY src/BuildingBlocks/BuildingBlocks.Jobs/BuildingBlocks.Jobs.csproj src/BuildingBlocks/BuildingBlocks.Jobs/
COPY src/BuildingBlocks/BuildingBlocks.Messaging/BuildingBlocks.Messaging.csproj src/BuildingBlocks/BuildingBlocks.Messaging/
COPY src/BuildingBlocks/BuildingBlocks.Keycloak.Admin/BuildingBlocks.Keycloak.Admin.csproj src/BuildingBlocks/BuildingBlocks.Keycloak.Admin/
COPY src/BuildingBlocks/BuildingBlocks.Keycloak.Authentication/BuildingBlocks.Keycloak.Authentication.csproj src/BuildingBlocks/BuildingBlocks.Keycloak.Authentication/
COPY src/BuildingBlocks/BuildingBlocks.ProblemDetails/BuildingBlocks.ProblemDetails.csproj src/BuildingBlocks/BuildingBlocks.ProblemDetails/
COPY src/BuildingBlocks/BuildingBlocks.Spreadsheet/BuildingBlocks.Spreadsheet.csproj src/BuildingBlocks/BuildingBlocks.Spreadsheet/
COPY src/BuildingBlocks/BuildingBlocks.Validation.MediatR/BuildingBlocks.Validation.MediatR.csproj src/BuildingBlocks/BuildingBlocks.Validation.MediatR/
COPY src/BirraPoint.Common/BirraPoint.Common.csproj src/BirraPoint.Common/
COPY src/BirraPoint.Contracts/BirraPoint.Contracts.csproj src/BirraPoint.Contracts/
COPY src/Modules/BirraPoint.Catalog/BirraPoint.Catalog.csproj src/Modules/BirraPoint.Catalog/
COPY src/Modules/BirraPoint.Judging/BirraPoint.Judging.csproj src/Modules/BirraPoint.Judging/
COPY src/Modules/BirraPoint.Organization/BirraPoint.Organization.csproj src/Modules/BirraPoint.Organization/
COPY src/Modules/BirraPoint.Publication/BirraPoint.Publication.csproj src/Modules/BirraPoint.Publication/
COPY src/BirraPoint.Host/BirraPoint.Host.csproj src/BirraPoint.Host/
RUN dotnet restore src/BirraPoint.Host/BirraPoint.Host.csproj

COPY .editorconfig ./
COPY src/Aspire/BirraPoint.ServiceDefaults/ src/Aspire/BirraPoint.ServiceDefaults/
COPY src/BuildingBlocks/ src/BuildingBlocks/
COPY src/BirraPoint.Common/ src/BirraPoint.Common/
COPY src/BirraPoint.Contracts/ src/BirraPoint.Contracts/
COPY src/Modules/ src/Modules/
COPY src/BirraPoint.Host/ src/BirraPoint.Host/
RUN dotnet publish src/BirraPoint.Host/BirraPoint.Host.csproj \
    --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
COPY --from=build /app/publish .
# Non-root user shipped by the official .NET images.
USER $APP_UID
ENTRYPOINT ["dotnet", "BirraPoint.Host.dll"]
