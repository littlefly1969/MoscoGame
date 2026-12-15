FROM node:24-bookworm-slim AS web
WORKDIR /web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY src/ ./
RUN dotnet restore MoscoGame.Api --locked-mode && \
    dotnet publish MoscoGame.Api -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
LABEL org.opencontainers.image.source="https://github.com/littlefly1969/MoscoGame"
WORKDIR /app
COPY LICENSE /app/LICENSE
COPY --from=publish /out/ ./
COPY --from=web /web/dist/ wwwroot/
USER $APP_UID
ENV ASPNETCORE_URLS=https://+:8443
EXPOSE 8443
ENTRYPOINT ["dotnet","MoscoGame.Api.dll"]
