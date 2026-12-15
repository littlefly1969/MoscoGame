FROM node:24-bookworm-slim AS web
WORKDIR /web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM node:24-bookworm-slim AS echo
WORKDIR /echo
COPY tools/alexa/package*.json ./
RUN npm ci --omit=dev --ignore-scripts
COPY tools/alexa/*.mjs ./

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY src/ src/
COPY tools/plus/ tools/plus/
COPY tools/alexa-dotnet/ tools/alexa-dotnet/
RUN dotnet restore src/MoscoGame.Api --locked-mode && \
    dotnet publish src/MoscoGame.Api -c Release --no-restore -o /out && \
    dotnet publish tools/plus -c Release -o /worker && \
    dotnet publish tools/alexa-dotnet -c Release -o /echo-native && \
    dotnet /echo-native/MoscoGame.Alexa.dll self-test

FROM mcr.microsoft.com/dotnet/aspnet:10.0
LABEL org.opencontainers.image.source="https://github.com/littlefly1969/MoscoGame"
WORKDIR /app
COPY --from=publish /out/ ./
COPY --from=web /web/dist/ wwwroot/
COPY --from=publish /worker/ /worker/
COPY --from=publish /echo-native/ /echo-native/
COPY --from=echo /usr/local/bin/node /usr/local/bin/node
COPY --from=echo /echo/ /echo/
RUN mkdir -p /var/lib/echo-profile /var/lib/echo-key && \
    chown "$APP_UID" /var/lib/echo-profile /var/lib/echo-key && \
    chmod 700 /var/lib/echo-profile /var/lib/echo-key
RUN mkdir -p /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key && \
    chown "$APP_UID" /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key && \
    chmod 700 /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key
USER $APP_UID
RUN cd /echo && node --input-type=module -e "import 'alexa-remote2'; import './transport.mjs'"
ENV ASPNETCORE_URLS=https://+:8443
EXPOSE 8443
ENTRYPOINT ["dotnet","MoscoGame.Api.dll"]
