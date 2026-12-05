# syntax=docker/dockerfile:1
# Stage 1: Build Client (run natively on the builder host without slow/flaky QEMU emulation)
FROM --platform=$BUILDPLATFORM node:22-alpine AS client-build
WORKDIR /src/Client
COPY Client/package*.json Client/.npmrc ./
RUN --mount=type=secret,id=github_token \
    if [ -s /run/secrets/github_token ]; then \
      printf "//npm.pkg.github.com/:_authToken=%s\n" "$(tr -d '\r\n' < /run/secrets/github_token)" > /root/.npmrc; \
    fi && \
    npm ci --ignore-scripts && \
    rm -f /root/.npmrc
COPY Client/ .
RUN npm run build:production

# Stage 2: Build API (run natively on the builder host, cross-compiling for TARGETARCH)
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
ARG TARGETARCH
WORKDIR /src
COPY nuget.config ./
COPY API/App.API.csproj API/
COPY Core/App.Core.csproj Core/
COPY Data/App.Data.csproj Data/
COPY Infrastructure/App.Infrastructure.csproj Infrastructure/

RUN --mount=type=secret,id=github_token \
    cp /src/nuget.config /tmp/nuget.auth.config && \
    if [ -s /run/secrets/github_token ]; then \
      dotnet nuget update source github \
        --username TylerSmart \
        --password "$(tr -d '\r\n' < /run/secrets/github_token)" \
        --store-password-in-clear-text \
        --configfile /tmp/nuget.auth.config; \
    fi && \
    dotnet restore API/App.API.csproj -a $TARGETARCH --configfile /tmp/nuget.auth.config && \
    rm -f /tmp/nuget.auth.config

COPY . .
WORKDIR /src/API
RUN dotnet publish -c Release -a $TARGETARCH --no-restore -o /app/publish

# Stage 3: Final Runtime (target platform: amd64 or arm64)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 libheif1 libde265-0 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=api-build /app/publish .
# Copy client build to wwwroot
COPY --from=client-build /src/Client/dist/App.Client/browser ./wwwroot
RUN mkdir -p /data/uploads

ARG APP_VERSION=""
ENV APP_VERSION=${APP_VERSION}

EXPOSE 8080
ENTRYPOINT ["dotnet", "App.API.dll"]
