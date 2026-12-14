# syntax=docker/dockerfile:1
#
# The Aegis gateway and admin API. Dependencies (PostgreSQL, Presidio, OPA, Ollama, Keycloak) run as their own
# containers; see docker-compose.yml.
#
#   docker build -t aegis .                                          # with the enterprise module (ee/)
#   docker build -t aegis-community --build-arg AEGIS_EDITION=community .   # no code from ee/
#
# The image is a Release build, so it never contains the development license: without an installed license it runs
# as Aegis Community. Commands: no argument starts the gateway; `migrate` applies the database migrations;
# `seed-dev` creates a dev tenant, route and API key.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG AEGIS_EDITION=
WORKDIR /src
COPY global.json Aegis.slnx ./
COPY policies/ policies/
COPY src/ src/
COPY ee/src/ ee/src/
RUN --mount=type=cache,id=aegis-nuget,target=/root/.nuget/packages \
    dotnet publish src/Aegis.Api -c Release -o /app ${AEGIS_EDITION:+-p:AegisEdition=$AEGIS_EDITION}

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Non-root user provided by the .NET base image.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Aegis.Api.dll"]
