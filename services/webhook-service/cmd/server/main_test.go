package main

import (
	"bytes"
	"context"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"testing"
	"time"

	webhookv1 "github.com/ducvp72/mini-kubernetes/services/webhook-service/gen/webhook/v1"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/config"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/health"
	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"
)

func reserveFreePort(t *testing.T) int {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("reserve free port: %v", err)
	}
	port := ln.Addr().(*net.TCPAddr).Port
	_ = ln.Close()
	return port
}

func TestRun_ServesGRPCAndHealthAndDrainsGracefully(t *testing.T) {
	grpcPort := reserveFreePort(t)
	healthPort := reserveFreePort(t)
	if grpcPort == healthPort {
		healthPort = reserveFreePort(t)
	}

	callbackSrv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.WriteHeader(http.StatusOK)
	}))
	defer callbackSrv.Close()

	cfg := config.Config{
		GRPCPort:               grpcPort,
		HealthPort:             healthPort,
		MaxConcurrentCallbacks: 8,
		CallbackTimeout:        time.Second,
		CallbackMaxAttempts:    2,
		CallbackBaseBackoff:    10 * time.Millisecond,
		ShutdownTimeout:        2 * time.Second,
	}

	logger := slog.New(slog.NewTextHandler(io.Discard, nil))
	ctx, cancel := context.WithCancel(context.Background())

	doneCh := make(chan error, 1)
	go func() {
		doneCh <- run(ctx, cfg, logger)
	}()

	// Poll /readyz until the server finishes binding both listeners.
	readyURL := fmt.Sprintf("http://127.0.0.1:%d/readyz", healthPort)
	deadline := time.Now().Add(3 * time.Second)
	for {
		if err := health.RunHealthcheck(context.Background(), readyURL); err == nil {
			break
		}
		if time.Now().After(deadline) {
			cancel()
			t.Fatalf("server did not become ready at %s", readyURL)
		}
		time.Sleep(20 * time.Millisecond)
	}

	if err := health.RunHealthcheck(context.Background(), cfg.HealthcheckURL()); err != nil {
		cancel()
		t.Fatalf("healthcheck failed: %v", err)
	}

	conn, err := grpc.NewClient(
		fmt.Sprintf("127.0.0.1:%d", grpcPort),
		grpc.WithTransportCredentials(insecure.NewCredentials()),
	)
	if err != nil {
		cancel()
		t.Fatalf("dial gRPC: %v", err)
	}
	defer func() { _ = conn.Close() }()

	client := webhookv1.NewWebhookServiceClient(conn)
	resp, err := client.SendOrderCallback(context.Background(), &webhookv1.SendOrderCallbackRequest{
		OrderCode:            "ord-main-001",
		Status:               "CONFIRMED",
		CallbackUrl:          callbackSrv.URL,
		CorrelationId:        "corr-main-001",
		EventTimestampUnixMs: time.Now().UnixMilli(),
	})
	if err != nil {
		cancel()
		t.Fatalf("SendOrderCallback failed: %v", err)
	}
	if !resp.GetDelivered() || resp.GetHttpStatusCode() != http.StatusOK {
		cancel()
		t.Fatalf("unexpected response: %+v", resp)
	}

	// Trigger graceful shutdown and verify clean exit.
	cancel()
	select {
	case runErr := <-doneCh:
		if runErr != nil {
			t.Fatalf("run() returned error on graceful shutdown: %v", runErr)
		}
	case <-time.After(5 * time.Second):
		t.Fatal("timed out waiting for graceful shutdown")
	}
}

func TestRunMain_FailsFastOnInvalidConfig(t *testing.T) {
	t.Parallel()

	dir := t.TempDir()
	malformedPath := filepath.Join(dir, "malformed.yml")
	if err := os.WriteFile(malformedPath, []byte("grpc_port: [broken\n"), 0o600); err != nil {
		t.Fatalf("write malformed.yml: %v", err)
	}

	incompletePath := filepath.Join(dir, "incomplete.yml")
	if err := os.WriteFile(incompletePath, []byte("grpc_port: 5002\n"), 0o600); err != nil {
		t.Fatalf("write incomplete.yml: %v", err)
	}

	cases := []struct {
		name string
		env  map[string]string
	}{
		{
			name: "missing config file",
			env:  map[string]string{"CONFIG_PATH": filepath.Join(dir, "missing.yml")},
		},
		{
			name: "malformed YAML",
			env:  map[string]string{"CONFIG_PATH": malformedPath},
		},
		{
			name: "incomplete YAML config",
			env:  map[string]string{"CONFIG_PATH": incompletePath},
		},
		{
			name: "unsupported APP_ENV",
			env:  map[string]string{"APP_ENV": "invalid-env"},
		},
	}

	for _, tc := range cases {
		tc := tc
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			var logBuf bytes.Buffer
			logger := slog.New(slog.NewJSONHandler(&logBuf, nil))

			err := runMain(context.Background(), false, func(k string) string { return tc.env[k] }, logger)
			if err == nil {
				t.Fatalf("expected startup error for %s, got nil", tc.name)
			}
			if !strings.Contains(logBuf.String(), "webhook-service configuration validation failed") {
				t.Errorf("expected structured config error log, got: %s", logBuf.String())
			}
		})
	}
}

func TestRunMain_LoadsYAMLConfigWithEnvOverrides(t *testing.T) {
	grpcPort := reserveFreePort(t)
	healthPort := reserveFreePort(t)
	if grpcPort == healthPort {
		healthPort = reserveFreePort(t)
	}

	wd, err := os.Getwd()
	if err != nil {
		t.Fatalf("getwd: %v", err)
	}
	localCfgPath := filepath.Clean(filepath.Join(wd, "..", "..", "config", "local", "config.yml"))

	env := map[string]string{
		"CONFIG_PATH": localCfgPath,
		"GRPC_PORT":   strconv.Itoa(grpcPort),
		"HEALTH_PORT": strconv.Itoa(healthPort),
	}

	logger := slog.New(slog.NewTextHandler(io.Discard, nil))
	ctx, cancel := context.WithCancel(context.Background())

	doneCh := make(chan error, 1)
	go func() {
		doneCh <- runMain(ctx, false, func(k string) string { return env[k] }, logger)
	}()

	readyURL := fmt.Sprintf("http://127.0.0.1:%d/readyz", healthPort)
	deadline := time.Now().Add(3 * time.Second)
	for {
		if err := health.RunHealthcheck(context.Background(), readyURL); err == nil {
			break
		}
		if time.Now().After(deadline) {
			cancel()
			t.Fatalf("server did not become ready at %s", readyURL)
		}
		time.Sleep(20 * time.Millisecond)
	}

	cancel()
	select {
	case runErr := <-doneCh:
		if runErr != nil {
			t.Fatalf("runMain() returned error on graceful shutdown: %v", runErr)
		}
	case <-time.After(5 * time.Second):
		t.Fatal("timed out waiting for graceful shutdown")
	}
}
