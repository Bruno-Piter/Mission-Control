# syntax=docker/dockerfile:1

# The five services come out of this one file. docker-compose.yml says which one each image is.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /repo
COPY .editorconfig global.json Directory.*.props ./
COPY src src
RUN --mount=type=cache,target=/root/.nuget/packages \
    for service in OrderApi BillingWorker NotifierWorker AdminApi PaymentSimulator; do \
      dotnet publish src/$service -c Release -o /out/$service || exit 1; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
ARG SERVICE
ENV SERVICE=$SERVICE
WORKDIR /app
COPY --from=build /out/$SERVICE ./
USER $APP_UID
HEALTHCHECK --interval=10s --start-period=60s --start-interval=1s \
    CMD ["wget", "-qO", "/dev/null", "http://127.0.0.1:8080/health/live"]
# With exec the service is the one that gets the signal to stop. The shell would keep it to itself.
ENTRYPOINT ["sh", "-c", "exec dotnet $SERVICE.dll"]
