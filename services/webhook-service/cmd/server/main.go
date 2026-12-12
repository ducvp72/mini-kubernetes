package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"log/slog"
	"net"
	"net/http"
	"os"
	"os/signal"
	"syscall"
	"time"

	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/config"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/dispatcher"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/grpcserver"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/health"
)

func main() {
	healthcheckFlag := flag.Bool("healthcheck", false, "run HTTP GET check against /healthz and exit 0 on 200 OK")
	flag.Parse()

	logger := slog.New(slog.NewJSONHandler(os.Stdout, &slog.HandlerOptions{
		Level: slog.LevelInfo,
	}))

	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGINT, syscall.SIGTERM)
	defer stop()

	if err := runMain(ctx, *healthcheckFlag, os.Getenv, logger); err != nil {
		os.Exit(1)
	}
}

// runMain loads and validates configuration before binding sockets or spawning
// goroutines so invalid configuration fails fast and cleanly.
func runMain(ctx context.Context, healthcheck bool, getenv func(string) string, logger *slog.Logger) error {
	cfg, err := config.LoadFrom(getenv)
	if err != nil {
		logger.Error("webhook-service configuration validation failed", slog.String("error", err.Error()))
		return err
	}

	if healthcheck {
		hcCtx, cancel := context.WithTimeout(ctx, 2*time.Second)
		defer cancel()
		if err := health.RunHealthcheck(hcCtx, cfg.HealthcheckURL()); err != nil {
			logger.Error("healthcheck failed", slog.String("url", cfg.HealthcheckURL()), slog.String("error", err.Error()))
			return err
		}
		return nil
	}

	if err := run(ctx, cfg, logger); err != nil {
		logger.Error("webhook-service terminated with error", slog.String("error", err.Error()))
		return err
	}
	return nil
}

func run(ctx context.Context, cfg config.Config, logger *slog.Logger) error {
	if err := cfg.Validate(); err != nil {
		return fmt.Errorf("invalid configuration: %w", err)
	}

	disp := dispatcher.New(dispatcher.Options{
		MaxConcurrent:  cfg.MaxConcurrentCallbacks,
		AttemptTimeout: cfg.CallbackTimeout,
		MaxAttempts:    cfg.CallbackMaxAttempts,
		BaseBackoff:    cfg.CallbackBaseBackoff,
		Logger:         logger,
	})
	defer disp.CloseIdleConnections()

	webhookSvc := grpcserver.New(disp, logger)
	grpcSrv := grpcserver.NewGRPCServer(webhookSvc)
	healthSrv := health.NewServer(cfg.HealthAddr(), logger, cfg.SwaggerEnabled)

	grpcLn, err := net.Listen("tcp", cfg.GRPCAddr())
	if err != nil {
		return fmt.Errorf("listen gRPC on %s: %w", cfg.GRPCAddr(), err)
	}
	defer func() { _ = grpcLn.Close() }()

	healthLn, err := net.Listen("tcp", cfg.HealthAddr())
	if err != nil {
		return fmt.Errorf("listen health HTTP on %s: %w", cfg.HealthAddr(), err)
	}
	defer func() { _ = healthLn.Close() }()

	errCh := make(chan error, 2)
	go func() {
		logger.Info("starting gRPC h2c server", slog.String("addr", grpcLn.Addr().String()))
		if serveErr := grpcSrv.Serve(grpcLn); serveErr != nil {
			errCh <- fmt.Errorf("gRPC serve error: %w", serveErr)
		}
	}()

	go func() {
		logger.Info("starting health HTTP server", slog.String("addr", healthLn.Addr().String()))
		if serveErr := healthSrv.Serve(healthLn); serveErr != nil && !errors.Is(serveErr, http.ErrServerClosed) {
			errCh <- fmt.Errorf("health HTTP serve error: %w", serveErr)
		}
	}()

	healthSrv.SetReady(true)
	logger.Info("webhook-service is ready",
		slog.Int("grpc_port", cfg.GRPCPort),
		slog.Int("health_port", cfg.HealthPort),
		slog.Int("max_concurrent_callbacks", cfg.MaxConcurrentCallbacks),
		slog.Duration("callback_timeout", cfg.CallbackTimeout),
		slog.Int("callback_max_attempts", cfg.CallbackMaxAttempts),
	)

	var runErr error
	select {
	case <-ctx.Done():
		logger.Info("shutdown signal received; starting graceful drain")
	case runErr = <-errCh:
		logger.Error("server error triggered shutdown", slog.String("error", runErr.Error()))
	}

	// Pattern: Bounded Graceful Drain — flips readiness unhealthy, drains in-flight gRPC calls up to
	// ShutdownTimeout, then cleanly shuts down the probe server.
	healthSrv.SetReady(false)

	stopped := make(chan struct{})
	go func() {
		grpcSrv.GracefulStop()
		close(stopped)
	}()

	drainTimer := time.NewTimer(cfg.ShutdownTimeout)
	defer drainTimer.Stop()

	select {
	case <-stopped:
		logger.Info("gRPC server drained cleanly")
	case <-drainTimer.C:
		logger.Warn("gRPC graceful drain deadline exceeded; forcing stop", slog.Duration("timeout", cfg.ShutdownTimeout))
		grpcSrv.Stop()
	}

	shutdownCtx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	if err := healthSrv.Shutdown(shutdownCtx); err != nil && !errors.Is(err, http.ErrServerClosed) {
		logger.Warn("health HTTP server shutdown warning", slog.String("error", err.Error()))
	}

	return runErr
}
