package health

import (
	"context"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"sync/atomic"
	"time"
)

// Pattern: Separated Liveness vs. Readiness Probes — /healthz checks process liveness only while
// /readyz reflects an atomic readiness gate flipped to false on SIGTERM for zero-drop K8s drain.
type Server struct {
	ready      atomic.Bool
	httpServer *http.Server
	handler    http.Handler
	logger     *slog.Logger
}

// NewServer initializes the health HTTP server with /healthz, /readyz, and optional
// /swagger routes (enabled by default when enableSwagger is omitted or true).
func NewServer(addr string, logger *slog.Logger, enableSwagger ...bool) *Server {
	if logger == nil {
		logger = slog.Default()
	}

	swaggerOn := true
	if len(enableSwagger) > 0 {
		swaggerOn = enableSwagger[0]
	}

	s := &Server{logger: logger}
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", s.handleHealthz)
	mux.HandleFunc("GET /readyz", s.handleReadyz)
	if swaggerOn {
		registerSwaggerRoutes(mux)
	}

	s.handler = mux
	s.httpServer = &http.Server{
		Addr:              addr,
		Handler:           mux,
		ReadHeaderTimeout: 5 * time.Second,
		ReadTimeout:       5 * time.Second,
		WriteTimeout:      5 * time.Second,
		IdleTimeout:       30 * time.Second,
	}
	return s
}

// Handler returns the underlying HTTP handler for direct testing.
func (s *Server) Handler() http.Handler {
	return s.handler
}

// SetReady updates the atomic readiness flag served by /readyz.
func (s *Server) SetReady(ready bool) {
	s.ready.Store(ready)
}

// IsReady reports the current readiness state.
func (s *Server) IsReady() bool {
	return s.ready.Load()
}

// Serve serves HTTP probe traffic on the supplied listener until Shutdown is called.
func (s *Server) Serve(ln net.Listener) error {
	return s.httpServer.Serve(ln)
}

// Shutdown gracefully drains active HTTP probe connections within ctx's deadline.
func (s *Server) Shutdown(ctx context.Context) error {
	return s.httpServer.Shutdown(ctx)
}

func (s *Server) handleHealthz(w http.ResponseWriter, _ *http.Request) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(http.StatusOK)
	_, _ = w.Write([]byte(`{"status":"alive"}`))
}

func (s *Server) handleReadyz(w http.ResponseWriter, _ *http.Request) {
	w.Header().Set("Content-Type", "application/json")
	if !s.ready.Load() {
		w.WriteHeader(http.StatusServiceUnavailable)
		_, _ = w.Write([]byte(`{"status":"draining"}`))
		return
	}
	w.WriteHeader(http.StatusOK)
	_, _ = w.Write([]byte(`{"status":"ready"}`))
}

// RunHealthcheck executes an HTTP GET against the given liveness URL for container healthchecks.
func RunHealthcheck(ctx context.Context, url string) error {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, url, nil)
	if err != nil {
		return fmt.Errorf("create healthcheck request: %w", err)
	}

	client := &http.Client{
		Timeout: 2 * time.Second,
	}
	resp, err := client.Do(req)
	if err != nil {
		return fmt.Errorf("healthcheck request failed: %w", err)
	}
	defer func() {
		_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 4096))
		_ = resp.Body.Close()
	}()

	if resp.StatusCode != http.StatusOK {
		return fmt.Errorf("healthcheck returned HTTP %d", resp.StatusCode)
	}
	return nil
}
