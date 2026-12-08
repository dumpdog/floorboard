# Floorboard: the panel (Svelte) plus the host (state bus, floor plans, album art) in one container. Build context = this folder.
FROM --platform=$BUILDPLATFORM node:22 AS panel
WORKDIR /src/panel
COPY panel/package.json panel/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY panel/ ./
RUN npm run build

# framework-dependent IL: built once on the build machine, runs on amd64 and arm64
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS host
WORKDIR /src
COPY src/ src/
# Floorboard.Core embeds the sample floor plan from here
COPY samples/floorplans/ samples/floorplans/
RUN dotnet publish src/Floorboard.Host/Floorboard.Host.csproj -c Release -o /out --no-self-contained

FROM mcr.microsoft.com/dotnet/runtime:8.0
ARG FLOORBOARD_BUILD=""
ENV DOTNET_EnableDiagnostics=0 \
    FLOORBOARD_BUILD=$FLOORBOARD_BUILD \
    FLOORBOARD_DATA=/data \
    FLOORBOARD_WWW=/app/www \
    TZ=UTC
WORKDIR /app
COPY --from=host /out/ ./
COPY --from=panel /src/panel/dist/ ./www/
VOLUME /data
EXPOSE 8095
HEALTHCHECK --interval=30s --timeout=6s --start-period=20s --retries=3 CMD ["dotnet", "/app/Floorboard.Host.dll", "healthcheck"]
ENTRYPOINT ["dotnet", "/app/Floorboard.Host.dll"]
