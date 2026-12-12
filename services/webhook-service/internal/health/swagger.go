package health

import (
	"net/http"
)

const swaggerUIHTML = `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Mini-Kubernetes Webhook Service (gRPC) — Swagger UI</title>
  <link rel="stylesheet" href="https://unpkg.com/swagger-ui-dist@5/swagger-ui.css" />
</head>
<body>
  <div id="swagger-ui"></div>
  <script src="https://unpkg.com/swagger-ui-dist@5/swagger-ui-bundle.js"></script>
  <script>
    window.onload = function () {
      SwaggerUIBundle({
        url: "/swagger/v1/swagger.json",
        dom_id: "#swagger-ui",
        deepLinking: true
      });
    };
  </script>
</body>
</html>
`

// swaggerSpecJSON documents webhook.v1.WebhookService gRPC RPCs and HTTP probes
// with exact Protobuf JSON request/response schemas and example templates.
const swaggerSpecJSON = `{
  "openapi": "3.0.3",
  "info": {
    "title": "Mini-Kubernetes Webhook Service (gRPC)",
    "version": "v1",
    "description": "gRPC contract reference (abstractions, request/response schemas, and JSON templates) for webhook.v1.WebhookService plus HTTP health probes."
  },
  "paths": {
    "/webhook.v1.WebhookService/SendOrderCallback": {
      "post": {
        "tags": ["webhook.v1.WebhookService"],
        "summary": "gRPC SendOrderCallback",
        "description": "gRPC unary RPC /webhook.v1.WebhookService/SendOrderCallback (invoke over HTTP/2 h2c on gRPC port 5002; JSON body template shown below for Postman / grpcurl).",
        "operationId": "WebhookService_SendOrderCallback",
        "requestBody": {
          "required": true,
          "description": "Protobuf webhook.v1.SendOrderCallbackRequest payload.",
          "content": {
            "application/json": {
              "schema": { "$ref": "#/components/schemas/SendOrderCallbackRequest" },
              "example": {
                "orderCode": "ord-01936a1b-7c4d-7000-8000-000000000001",
                "status": "CONFIRMED",
                "callbackUrl": "http://mock-webhook:8090/callback",
                "correlationId": "corr-0001",
                "eventTimestampUnixMs": 1764000000000
              }
            }
          }
        },
        "responses": {
          "200": {
            "description": "Protobuf webhook.v1.SendOrderCallbackResponse payload.",
            "content": {
              "application/json": {
                "schema": { "$ref": "#/components/schemas/SendOrderCallbackResponse" },
                "example": {
                  "delivered": true,
                  "httpStatusCode": 200,
                  "attempts": 1,
                  "errorMessage": ""
                }
              }
            }
          }
        }
      }
    },
    "/healthz": {
      "get": {
        "tags": ["Health"],
        "summary": "Liveness probe",
        "responses": {
          "200": {
            "description": "Process is alive.",
            "content": {
              "application/json": {
                "schema": { "$ref": "#/components/schemas/HealthStatusResponse" },
                "example": { "status": "alive" }
              }
            }
          }
        }
      }
    },
    "/readyz": {
      "get": {
        "tags": ["Health"],
        "summary": "Readiness probe",
        "responses": {
          "200": {
            "description": "Service is ready.",
            "content": {
              "application/json": {
                "schema": { "$ref": "#/components/schemas/HealthStatusResponse" },
                "example": { "status": "ready" }
              }
            }
          },
          "503": {
            "description": "Service is draining.",
            "content": {
              "application/json": {
                "schema": { "$ref": "#/components/schemas/HealthStatusResponse" },
                "example": { "status": "draining" }
              }
            }
          }
        }
      }
    }
  },
  "components": {
    "schemas": {
      "SendOrderCallbackRequest": {
        "type": "object",
        "description": "Protobuf message webhook.v1.SendOrderCallbackRequest",
        "properties": {
          "orderCode": { "type": "string" },
          "status": { "type": "string" },
          "callbackUrl": { "type": "string", "format": "uri" },
          "correlationId": { "type": "string" },
          "eventTimestampUnixMs": { "type": "integer", "format": "int64" }
        }
      },
      "SendOrderCallbackResponse": {
        "type": "object",
        "description": "Protobuf message webhook.v1.SendOrderCallbackResponse",
        "properties": {
          "delivered": { "type": "boolean" },
          "httpStatusCode": { "type": "integer", "format": "int32" },
          "attempts": { "type": "integer", "format": "int32" },
          "errorMessage": { "type": "string" }
        }
      },
      "HealthStatusResponse": {
        "type": "object",
        "properties": {
          "status": { "type": "string" }
        }
      }
    }
  }
}`

func registerSwaggerRoutes(mux *http.ServeMux) {
	mux.HandleFunc("GET /swagger", func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, "/swagger/index.html", http.StatusTemporaryRedirect)
	})
	mux.HandleFunc("GET /swagger/", func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, "/swagger/index.html", http.StatusTemporaryRedirect)
	})
	mux.HandleFunc("GET /swagger/index.html", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "text/html; charset=utf-8")
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte(swaggerUIHTML))
	})
	mux.HandleFunc("GET /swagger/v1/swagger.json", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json; charset=utf-8")
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte(swaggerSpecJSON))
	})
}
