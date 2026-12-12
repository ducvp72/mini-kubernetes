package health

import (
	"context"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

func TestHealthServer_HealthzAndReadyzStates(t *testing.T) {
	t.Parallel()

	srv := NewServer(":0", nil)
	if srv.IsReady() {
		t.Fatal("expected initial readiness to be false")
	}

	// /healthz always returns 200 OK even before ready.
	rec := httptest.NewRecorder()
	srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/healthz", nil))
	if rec.Code != http.StatusOK || !strings.Contains(rec.Body.String(), `"alive"`) {
		t.Fatalf("GET /healthz = %d %q, want 200 alive", rec.Code, rec.Body.String())
	}

	// /readyz returns 503 when not ready / draining.
	rec = httptest.NewRecorder()
	srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/readyz", nil))
	if rec.Code != http.StatusServiceUnavailable || !strings.Contains(rec.Body.String(), `"draining"`) {
		t.Fatalf("GET /readyz (not ready) = %d %q, want 503 draining", rec.Code, rec.Body.String())
	}

	// Flip ready -> 200 OK.
	srv.SetReady(true)
	if !srv.IsReady() {
		t.Fatal("expected IsReady() to be true")
	}
	rec = httptest.NewRecorder()
	srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/readyz", nil))
	if rec.Code != http.StatusOK || !strings.Contains(rec.Body.String(), `"ready"`) {
		t.Fatalf("GET /readyz (ready) = %d %q, want 200 ready", rec.Code, rec.Body.String())
	}

	// Flip draining again -> 503 while /healthz stays 200.
	srv.SetReady(false)
	rec = httptest.NewRecorder()
	srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/readyz", nil))
	if rec.Code != http.StatusServiceUnavailable {
		t.Fatalf("GET /readyz (draining) = %d, want 503", rec.Code)
	}
	rec = httptest.NewRecorder()
	srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/healthz", nil))
	if rec.Code != http.StatusOK {
		t.Fatalf("GET /healthz (draining) = %d, want 200", rec.Code)
	}

	// Non-GET rejected with 405 Method Not Allowed.
	rec = httptest.NewRecorder()
	srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodPost, "/healthz", nil))
	if rec.Code != http.StatusMethodNotAllowed {
		t.Fatalf("POST /healthz = %d, want 405", rec.Code)
	}
}

func TestHealthServer_ServeRunHealthcheckAndShutdown(t *testing.T) {
	t.Parallel()

	logger := slog.New(slog.NewTextHandler(io.Discard, nil))
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("listen: %v", err)
	}

	srv := NewServer(ln.Addr().String(), logger)
	srv.SetReady(true)

	serveErrCh := make(chan error, 1)
	go func() {
		serveErrCh <- srv.Serve(ln)
	}()

	url := "http://" + ln.Addr().String() + "/healthz"
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()

	if err := RunHealthcheck(ctx, url); err != nil {
		t.Fatalf("RunHealthcheck(%s) failed: %v", url, err)
	}

	shutdownCtx, shutdownCancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer shutdownCancel()
	if err := srv.Shutdown(shutdownCtx); err != nil {
		t.Fatalf("Shutdown() failed: %v", err)
	}

	if err := <-serveErrCh; err != nil && err != http.ErrServerClosed {
		t.Fatalf("unexpected Serve error: %v", err)
	}
}

func TestRunHealthcheck_ErrorCases(t *testing.T) {
	t.Parallel()

	t.Run("non-200 status returns error", func(t *testing.T) {
		t.Parallel()
		ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			w.WriteHeader(http.StatusServiceUnavailable)
		}))
		defer ts.Close()

		if err := RunHealthcheck(context.Background(), ts.URL); err == nil {
			t.Fatal("expected error for HTTP 503 healthcheck")
		}
	})

	t.Run("invalid URL returns error", func(t *testing.T) {
		t.Parallel()
		if err := RunHealthcheck(context.Background(), "http://[::1"); err == nil {
			t.Fatal("expected error for malformed URL")
		}
	})

	t.Run("unreachable server returns error", func(t *testing.T) {
		t.Parallel()
		ts := httptest.NewServer(http.HandlerFunc(func(http.ResponseWriter, *http.Request) {}))
		closedURL := ts.URL
		ts.Close()

		ctx, cancel := context.WithTimeout(context.Background(), time.Second)
		defer cancel()
		if err := RunHealthcheck(ctx, closedURL); err == nil {
			t.Fatal("expected error for closed endpoint")
		}
	})
}

func TestHealthServer_SwaggerRoutes(t *testing.T) {
	t.Parallel()

	t.Run("serves OpenAPI spec and Swagger UI when enabled", func(t *testing.T) {
		t.Parallel()
		srv := NewServer(":0", nil, true)

		rec := httptest.NewRecorder()
		srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/swagger/v1/swagger.json", nil))
		if rec.Code != http.StatusOK {
			t.Fatalf("GET /swagger/v1/swagger.json = %d, want 200", rec.Code)
		}
		body := rec.Body.String()
		for _, want := range []string{"/webhook.v1.WebhookService/SendOrderCallback", "SendOrderCallbackRequest", "SendOrderCallbackResponse"} {
			if !strings.Contains(body, want) {
				t.Fatalf("swagger.json missing %q", want)
			}
		}

		uiRec := httptest.NewRecorder()
		srv.Handler().ServeHTTP(uiRec, httptest.NewRequest(http.MethodGet, "/swagger/index.html", nil))
		if uiRec.Code != http.StatusOK || !strings.Contains(uiRec.Body.String(), "swagger-ui") {
			t.Fatalf("GET /swagger/index.html = %d, want 200 swagger-ui", uiRec.Code)
		}
	})

	t.Run("returns 404 when disabled", func(t *testing.T) {
		t.Parallel()
		srv := NewServer(":0", nil, false)

		rec := httptest.NewRecorder()
		srv.Handler().ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/swagger/v1/swagger.json", nil))
		if rec.Code != http.StatusNotFound {
			t.Fatalf("GET /swagger/v1/swagger.json (disabled) = %d, want 404", rec.Code)
		}
	})
}
