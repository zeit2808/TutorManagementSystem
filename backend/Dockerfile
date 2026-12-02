# One Dockerfile for the three hosts; pick one with --target api | worker | migrator.
#
# Layer caching: the "restore-inputs" stage keeps only the files NuGet restore reads (project files, the central
# package props, global.json). Its output only changes when one of those changes, so editing C# code reuses the
# cached restore layer and only the publish step runs again. The restore layer is shared by all three targets.

ARG DOTNET_VERSION=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS restore-inputs
WORKDIR /src
COPY . .
RUN find . -type f \( -name '*.csproj' -o -name 'Directory.Build.props' -o -name 'Directory.Packages.props' \
        -o -name 'global.json' -o -name 'NuGet.Config' -o -name 'nuget.config' \) -print0 \
    | tar --null -cf /tmp/restore-inputs.tar --files-from=- \
    && mkdir /restore-inputs && tar -xf /tmp/restore-inputs.tar -C /restore-inputs

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
WORKDIR /src
COPY --from=restore-inputs /restore-inputs/ ./
RUN dotnet restore src/Hosts/TutorManagement.Api/TutorManagement.Api.csproj \
    && dotnet restore src/Hosts/TutorManagement.Worker/TutorManagement.Worker.csproj \
    && dotnet restore src/Hosts/TutorManagement.DbMigrator/TutorManagement.DbMigrator.csproj
COPY . .

FROM build AS publish-api
RUN dotnet publish src/Hosts/TutorManagement.Api/TutorManagement.Api.csproj -c Release -o /app --no-restore

FROM build AS publish-worker
RUN dotnet publish src/Hosts/TutorManagement.Worker/TutorManagement.Worker.csproj -c Release -o /app --no-restore

FROM build AS publish-migrator
RUN dotnet publish src/Hosts/TutorManagement.DbMigrator/TutorManagement.DbMigrator.csproj -c Release -o /app --no-restore

# ---------------- runtime images ----------------
# All three use the aspnet image: the Worker and the migrator reference module projects that need the
# Microsoft.AspNetCore.App framework (their runtimeconfig lists it), so the plain runtime image cannot start them.

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS api
ARG GIT_SHA=unknown
ARG BUILD_DATE=unknown
LABEL org.opencontainers.image.title="tutor-management-api" \
      org.opencontainers.image.revision="${GIT_SHA}" \
      org.opencontainers.image.created="${BUILD_DATE}"
ENV ASPNETCORE_HTTP_PORTS=8080 \
    APP_GIT_SHA=${GIT_SHA}
WORKDIR /app
COPY --from=publish-api /app ./
# APP_UID is the non-root "app" user that every .NET 8+ image ships with.
USER $APP_UID
EXPOSE 8080
# The image has no curl or wget; bash's /dev/tcp is enough for one GET to the liveness endpoint.
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/live HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]
ENTRYPOINT ["dotnet", "TutorManagement.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS worker
ARG GIT_SHA=unknown
ARG BUILD_DATE=unknown
LABEL org.opencontainers.image.title="tutor-management-worker" \
      org.opencontainers.image.revision="${GIT_SHA}" \
      org.opencontainers.image.created="${BUILD_DATE}"
ENV APP_GIT_SHA=${GIT_SHA}
WORKDIR /app
COPY --from=publish-worker /app ./
USER $APP_UID
# Each background loop beats on every pass; while all of them are recent, the Worker rewrites this file every 15 s
# (WorkerHeartbeat.cs). A file older than 60 s means a loop is stuck or has died.
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
    CMD ["bash", "-c", "f=/tmp/tutor-worker.alive; [ -f \"$f\" ] && [ $(( $(date +%s) - $(stat -c %Y \"$f\") )) -lt 60 ]"]
ENTRYPOINT ["dotnet", "TutorManagement.Worker.dll"]

# Runs once and exits, so it has no health check.
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS migrator
ARG GIT_SHA=unknown
ARG BUILD_DATE=unknown
LABEL org.opencontainers.image.title="tutor-management-migrator" \
      org.opencontainers.image.revision="${GIT_SHA}" \
      org.opencontainers.image.created="${BUILD_DATE}"
ENV APP_GIT_SHA=${GIT_SHA}
WORKDIR /app
COPY --from=publish-migrator /app ./
USER $APP_UID
ENTRYPOINT ["dotnet", "TutorManagement.DbMigrator.dll"]
