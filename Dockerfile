FROM node:24-bookworm-slim AS web
WORKDIR /web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM node:24-bookworm-slim AS browser
WORKDIR /browser
COPY tests/browser/package*.json ./
RUN npm ci --ignore-scripts && PLAYWRIGHT_BROWSERS_PATH=/opt/chromium node node_modules/playwright/cli.js install --only-shell chromium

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

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS noble
# An archive sync can temporarily leave Python packages in the index but missing from the pool.
COPY <<'EOF' /tmp/install-ubuntu.sh
set -eu
if ! apt-get update --error-on=any || ! apt-get install -y --no-install-recommends "$@"; then
    snapshot=$(date -u -d '6 hours ago' +%Y%m%dT%H%M%SZ)
    echo "Retrying with Ubuntu snapshot $snapshot"
    apt-get update --error-on=any --snapshot "$snapshot"
    apt-get install --snapshot "$snapshot" -y --no-install-recommends "$@"
fi
rm -rf /var/lib/apt/lists/* /tmp/install-ubuntu.sh
EOF

FROM noble AS faces
COPY src/MoscoGame.Api/faces-requirements.txt /tmp/faces-requirements.txt
RUN sh /tmp/install-ubuntu.sh python3-venv curl libglib2.0-0t64 libgomp1 && \
    python3 -m venv /opt/faces && /opt/faces/bin/pip install --only-binary=:all: --no-cache-dir --require-hashes -r /tmp/faces-requirements.txt
ARG ZOO=48b10fa505aeb51fbd127fc60a5c660040e823b7
RUN curl -fsSL --retry 3 "https://media.githubusercontent.com/media/opencv/opencv_zoo/$ZOO/models/face_detection_yunet/face_detection_yunet_2023mar.onnx" -o /opt/faces/yunet.onnx && \
    echo "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4  /opt/faces/yunet.onnx" | sha256sum -c - && \
    curl -fsSL --retry 3 "https://raw.githubusercontent.com/opencv/opencv_zoo/$ZOO/models/face_detection_yunet/LICENSE" -o /opt/faces/YUNET-LICENSE
COPY src/MoscoGame.Api/search.py src/MoscoGame.Api/check_search.py src/MoscoGame.Api/faces_service.py /opt/faces/
RUN /opt/faces/bin/python -I /opt/faces/search.py --check

FROM noble
RUN sh /tmp/install-ubuntu.sh python3 libglib2.0-0t64 libgomp1 fonts-liberation \
    libasound2t64 libatk-bridge2.0-0t64 libatk1.0-0t64 libatspi2.0-0t64 libcairo2 libcups2t64 \
    libdbus-1-3 libdrm2 libgbm1 libnspr4 libnss3 libpango-1.0-0 libx11-6 libxcb1 libxcomposite1 \
    libxdamage1 libxext6 libxfixes3 libxkbcommon0 libxrandr2
COPY --from=faces /opt/faces /opt/faces
COPY --from=browser /opt/chromium /opt/chromium
COPY --from=browser /browser/node_modules /opt/faces/node_modules
COPY src/MoscoGame.Api/google-images.cjs /opt/faces/
RUN /opt/faces/bin/python -I /opt/faces/search.py --check && /opt/faces/bin/python -I /opt/faces/check_search.py
LABEL org.opencontainers.image.source="https://github.com/littlefly1969/MoscoGame"
WORKDIR /app
# Only public deploy files, for SSH updates from a pinned image.
COPY deploy/compose.yaml deploy/transport-http.yaml deploy/transport-tls.yaml deploy/run.sh deploy/echo.sh deploy/echo-native.sh deploy/upgrade.sh /opt/mosco-deploy/
COPY --from=publish /out/ ./
COPY --from=web /web/dist/ wwwroot/
COPY --from=publish /worker/ /worker/
COPY --from=publish /echo-native/ /echo-native/
COPY --from=echo /usr/local/bin/node /usr/local/bin/node
COPY --from=echo /echo/ /echo/
RUN mkdir -p /var/lib/echo-profile /var/lib/echo-key && \
    chown "$APP_UID" /var/lib/echo-profile /var/lib/echo-key && \
    chmod 700 /var/lib/echo-profile /var/lib/echo-key
RUN mkdir -p /run/mosco-faces && chown "$APP_UID" /run/mosco-faces && chmod 700 /run/mosco-faces
RUN mkdir -p /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key && \
    chown "$APP_UID" /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key && \
    chmod 700 /run/mosco-ai /var/lib/mosco-ai /var/lib/mosco-key
USER $APP_UID
RUN cd /echo && node --input-type=module -e "import 'alexa-remote2'; import './transport.mjs'"
ENV ASPNETCORE_URLS=https://+:8443
EXPOSE 8443
ENTRYPOINT ["dotnet","MoscoGame.Api.dll"]

