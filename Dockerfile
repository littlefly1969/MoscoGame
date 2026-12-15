FROM node:24-bookworm-slim AS web
WORKDIR /web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY src/ src/
COPY tools/plus/ tools/plus/
RUN dotnet restore src/MoscoGame.Api --locked-mode && \
    dotnet publish src/MoscoGame.Api -c Release --no-restore -o /out && \
    dotnet publish tools/plus -c Release -o /worker

FROM mcr.microsoft.com/dotnet/aspnet:10.0
LABEL org.opencontainers.image.source="https://github.com/littlefly1969/MoscoGame"
WORKDIR /app
COPY --from=publish /out/ ./
COPY --from=web /web/dist/ wwwroot/
COPY --from=publish /worker/ /worker/
RUN mkdir -p /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key && \
    chown "$APP_UID" /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key && \
    chmod 700 /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key
USER $APP_UID
ENV ASPNETCORE_URLS=https://+:8443
EXPOSE 8443
ENTRYPOINT ["dotnet","MoscoGame.Api.dll"]
