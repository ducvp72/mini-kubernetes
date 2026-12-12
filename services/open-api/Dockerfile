FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Pre-populate NuGet package cache for Docker layer caching
COPY services/open-api/src/OpenApi/OpenApi.csproj services/open-api/src/OpenApi/
RUN dotnet restore services/open-api/src/OpenApi/OpenApi.csproj

# Copy Protobuf contract, YAML configs, and service source; clear any host bin/obj so container restore is deterministic
COPY proto/order/v1/order.proto proto/order/v1/order.proto
COPY services/open-api/config/ services/open-api/config/
COPY services/open-api/src/OpenApi/ services/open-api/src/OpenApi/

RUN rm -rf services/open-api/src/OpenApi/bin services/open-api/src/OpenApi/obj \
    && dotnet publish services/open-api/src/OpenApi/OpenApi.csproj \
        -c Release \
        -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS runtime
WORKDIR /app

COPY --from=build /app/publish .
COPY services/open-api/config/ /app/config/

ENV APP_ENV=local \
    ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

# Built-in non-root .NET 8 runtime user (UID 1654); Alpine includes BusyBox wget for /healthz probes
USER $APP_UID

ENTRYPOINT ["dotnet", "MiniK8s.OpenApi.dll"]
