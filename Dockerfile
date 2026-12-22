# syntax=docker/dockerfile:1
# Un solo container: la SPA React compilata è servita da ASP.NET Core.

FROM node:26-trixie-slim AS web
WORKDIR /web
COPY src/AntiCrm.Web/package.json src/AntiCrm.Web/package-lock.json ./
RUN npm ci
COPY src/AntiCrm.Web/ ./
# La pagina Guida importa la sezione di docs/user-guide.md e docs/user-guide.it.md, che sta nella radice del repository: senza questo file
# la build della SPA nel container fallisce (in locale c'è perché il repository è completo).
COPY docs/user-guide.md docs/user-guide.it.md /docs/
# Commit mostrato nella sidebar accanto alla data di build: Coolify lo passa con «Include Source Commit in Build».
# Dichiarato qui, dopo npm ci, così un commit nuovo non invalida la cache delle dipendenze.
ARG SOURCE_COMMIT=
RUN npx vite build --outDir /web/dist --emptyOutDir && npx tsc -b

# Sito pubblico statico: landing, informativa, in futuro funzioni e blog. Alla radice di wwwroot.
FROM node:26-trixie-slim AS site
WORKDIR /site
COPY src/AntiCrm.Site/package.json src/AntiCrm.Site/package-lock.json ./
RUN npm ci
COPY src/AntiCrm.Site/ ./
# Titolare del trattamento e contatto per la privacy (informativa della beta) e indirizzo pubblico del sito: si passano come build arg.
ARG SITE_URL=https://example.com
ARG PRIVACY_TITOLARE=
ARG PRIVACY_CONTATTO=
ENV SITE_URL=$SITE_URL PRIVACY_TITOLARE=$PRIVACY_TITOLARE PRIVACY_CONTATTO=$PRIVACY_CONTATTO
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY AntiCrm.sln dotnet-tools.json ./
COPY src/AntiCrm.Api/AntiCrm.Api.csproj src/AntiCrm.Api/
COPY src/AntiCrm.Enrichment/AntiCrm.Enrichment.csproj src/AntiCrm.Enrichment/
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet restore src/AntiCrm.Api/AntiCrm.Api.csproj -r linux-x64
COPY src/AntiCrm.Api/ src/AntiCrm.Api/
COPY src/AntiCrm.Enrichment/ src/AntiCrm.Enrichment/
# Niente --no-restore: lo strato del restore può essere in cache mentre la cache dei pacchetti (mount) è stata ripulita;
# così i pacchetti mancanti si riscaricano invece di far fallire la build (NETSDK1064).
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish src/AntiCrm.Api/AntiCrm.Api.csproj -c Release -r linux-x64 --self-contained false -p:BuildSpa=false -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /out ./
# Dalla rete di vault la porta 80 verso i mirror Canonical va in timeout: apt via HTTPS (443) e con retry.
RUN sed -i 's|http://|https://|g' /etc/apt/sources.list.d/ubuntu.sources \
    && apt-get -o Acquire::Retries=5 update \
    && apt-get -o Acquire::Retries=5 install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=site /site/dist ./wwwroot
COPY --from=web /web/dist ./wwwroot/app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    ANTICRM_DB_PATH=/data/anticrm.db \
    ANTICRM_DATA_PROTECTION_PATH=/data/keys \
    ANTICRM_UPLOAD_PATH=/data/uploads
VOLUME /data
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=90s --retries=3 \
    CMD curl --fail --silent --show-error http://127.0.0.1:8080/api/health > /dev/null || exit 1
ENTRYPOINT ["dotnet", "AntiCrm.Api.dll"]
