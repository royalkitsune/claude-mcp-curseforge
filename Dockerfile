# Unofficial read-only CurseForge MCP server. Run: docker run -i --rm -e CURSEFORGE_API_KEY -v "<profiles folder>:/profiles:ro" -v faewood-cf-state:/state <image>
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY src/ ./
RUN dotnet publish FaeWoodCfMcp.csproj -c Release -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /out/ ./
# Profiles are mounted read-only at /profiles. The only writable place is /state (request counter, jar hashes, config).
ENV FAEWOOD_IN_CONTAINER=1 \
    FAEWOOD_INSTANCES_ROOT=/profiles \
    FAEWOOD_CF_CACHE_DIR=/state/cache \
    DOTNET_EnableDiagnostics=0
RUN mkdir -p /state/cache && chown -R app:app /state
VOLUME /state
USER app
ENTRYPOINT ["dotnet", "/app/FaeWoodCfMcp.dll"]
