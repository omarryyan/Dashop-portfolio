# Node image matches the Node 26 used to develop this app. It is only the build stage.
FROM node:26-bookworm-slim AS build
WORKDIR /src
ENV NG_CLI_ANALYTICS=false

# Lockfile install. Source is copied after this so dependency layers stay cached.
COPY package.json package-lock.json ./
RUN npm ci

COPY . ./
# Production build with api.config.docker.ts (relative /api URLs).
RUN npx ng build --configuration=docker

# Nginx serves the built files. Its workers run as nginx; the master starts as root.
FROM nginx:1.27-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist/frontend/browser /usr/share/nginx/html
EXPOSE 80 5000
