# Immagine di Oroclocco: compila il calendario e il servizio e li mette in un unico contenitore linux/amd64.
# I dati stanno in /data, da montare su una cartella del disco locale della macchina. Il servizio non chiede password: va
# pubblicato solo nella rete di casa, indicando in AllowedHosts l'indirizzo con cui viene raggiunto.
# Il numero di versione, lo stesso del nome dell'immagine, si passa con --build-arg OROCLOCCO_VERSION=N: finisce nella pagina
# (accanto al logo) e nel servizio, che lo annuncia alle pagine aperte perché si accorgano di un aggiornamento. Il nome di
# prima, OROCLOCCO_VERSIONE, resta accettato. I testi tradotti del servizio (assembly satellite come it/Oroclocco.resources.dll)
# e i file delle festività entrano con la pubblicazione, senza passi in più.

FROM node:26.13.0-bookworm-slim AS web
ARG OROCLOCCO_VERSION
ARG OROCLOCCO_VERSIONE=sviluppo
WORKDIR /build
COPY docs/logo docs/logo
COPY web/package.json web/package-lock.json web/.npmrc web/
WORKDIR /build/web
RUN npm ci
COPY web/ ./
RUN VERSION="${OROCLOCCO_VERSION:-$OROCLOCCO_VERSIONE}" && OROCLOCCO_VERSION="$VERSION" OROCLOCCO_VERSIONE="$VERSION" npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.403 AS server
WORKDIR /build
COPY global.json nuget.config Directory.Build.props ./
COPY src/Oroclocco/Oroclocco.csproj src/Oroclocco/packages.lock.json src/Oroclocco/
RUN dotnet restore src/Oroclocco/Oroclocco.csproj --locked-mode
COPY docs/logo docs/logo
COPY src/ src/
COPY --from=web /build/src/Oroclocco/wwwroot src/Oroclocco/wwwroot
RUN dotnet publish src/Oroclocco/Oroclocco.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0.14
ARG OROCLOCCO_VERSION
ARG OROCLOCCO_VERSIONE=sviluppo
WORKDIR /app
COPY --from=server /app .
ENV OROCLOCCO_VERSION=${OROCLOCCO_VERSION:-$OROCLOCCO_VERSIONE} \
    Urls=http://0.0.0.0:5198 \
    OROCLOCCO_DB=/data/oroclocco.db \
    OROCLOCCO_EXPORTS=/data/esportazioni \
    TZ=Europe/Rome
EXPOSE 5198
ENTRYPOINT ["dotnet", "Oroclocco.dll"]
