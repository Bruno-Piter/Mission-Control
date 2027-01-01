# syntax=docker/dockerfile:1

FROM node:24-alpine AS build
WORKDIR /front
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginx:1.31.11-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /front/dist /usr/share/nginx/html
HEALTHCHECK --interval=10s --start-period=10s --start-interval=1s \
    CMD ["wget", "-qO", "/dev/null", "http://127.0.0.1/"]
