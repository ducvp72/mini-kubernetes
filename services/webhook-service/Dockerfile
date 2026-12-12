FROM golang:1.26-alpine AS builder

WORKDIR /src/services/webhook-service

COPY services/webhook-service/go.mod services/webhook-service/go.sum ./
RUN go mod download

COPY services/webhook-service/ ./

RUN CGO_ENABLED=0 GOOS=linux go build -trimpath -ldflags="-s -w" -o /out/webhook-service ./cmd/server

FROM gcr.io/distroless/static-debian12:nonroot

WORKDIR /

COPY --from=builder /out/webhook-service /webhook-service
COPY --from=builder /src/services/webhook-service/config /config

ENV APP_ENV=local

EXPOSE 5002 8082

USER nonroot:nonroot

ENTRYPOINT ["/webhook-service"]
