# syntax=docker/dockerfile:1
#
# The Aegis admin console: the Angular build, served by nginx, which forwards the console's API calls to the gateway.
#
#   docker build -t aegis-console web/
#   docker run -p 5147:8080 -e AEGIS_API_URL=http://aegis:8080 aegis-console
#
# AEGIS_API_URL is the gateway's address as seen from this container: scheme, host and port, no path.

# The build output is plain JS/CSS, the same for every platform, so it is built once on the build machine.
FROM --platform=$BUILDPLATFORM node:24-slim AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN --mount=type=cache,id=aegis-npm,target=/root/.npm,sharing=locked \
    npm ci --no-audit --no-fund
COPY . .
RUN npm run build

# Runs as a non-root user and listens on 8080.
FROM nginxinc/nginx-unprivileged:stable-alpine
ENV AEGIS_API_URL=http://aegis:8080
# The image's entrypoint fills ${AEGIS_API_URL} into templates/*.template and writes the result to conf.d/.
COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY nginx/aegis-proxy.conf /etc/nginx/aegis-proxy.conf
COPY --from=build /src/dist/aegis-web/browser /usr/share/nginx/html
EXPOSE 8080
