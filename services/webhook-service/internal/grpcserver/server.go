package grpcserver

import (
	"context"
	"errors"
	"log/slog"
	"net/url"
	"strings"
	"time"

	webhookv1 "github.com/ducvp72/mini-kubernetes/services/webhook-service/gen/webhook/v1"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/dispatcher"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/keepalive"
	"google.golang.org/grpc/status"
)

const maxCallbackURLLength = 2048

// CallbackDispatcher executes outbound HTTP callback delivery.
type CallbackDispatcher interface {
	Dispatch(ctx context.Context, req dispatcher.Request) (dispatcher.Result, error)
}

// Server implements webhookv1.WebhookServiceServer over plaintext HTTP/2 (h2c).
type Server struct {
	webhookv1.UnimplementedWebhookServiceServer
	dispatcher CallbackDispatcher
	logger     *slog.Logger
}

// New creates a WebhookService gRPC server backed by the provided dispatcher.
func New(disp CallbackDispatcher, logger *slog.Logger) *Server {
	if logger == nil {
		logger = slog.Default()
	}
	return &Server{
		dispatcher: disp,
		logger:     logger,
	}
}

// NewGRPCServer configures a plaintext h2c gRPC server with bounded streams and keepalive settings.
func NewGRPCServer(svc webhookv1.WebhookServiceServer) *grpc.Server {
	srv := grpc.NewServer(
		grpc.MaxRecvMsgSize(1<<20),
		grpc.MaxConcurrentStreams(256),
		grpc.KeepaliveParams(keepalive.ServerParameters{
			MaxConnectionIdle: 5 * time.Minute,
			Time:              2 * time.Minute,
			Timeout:           20 * time.Second,
		}),
		grpc.KeepaliveEnforcementPolicy(keepalive.EnforcementPolicy{
			MinTime:             10 * time.Second,
			PermitWithoutStream: true,
		}),
	)
	webhookv1.RegisterWebhookServiceServer(srv, svc)
	return srv
}

// SendOrderCallback validates the incoming RPC, dispatches the HTTP callback, and maps results.
func (s *Server) SendOrderCallback(ctx context.Context, req *webhookv1.SendOrderCallbackRequest) (*webhookv1.SendOrderCallbackResponse, error) {
	if err := validateRequest(req); err != nil {
		return nil, err
	}
	if s.dispatcher == nil {
		return nil, status.Error(codes.Internal, "webhook dispatcher is not configured")
	}

	startedAt := time.Now()
	dispatchReq := dispatcher.Request{
		OrderCode:            strings.TrimSpace(req.GetOrderCode()),
		Status:               strings.TrimSpace(req.GetStatus()),
		CallbackURL:          strings.TrimSpace(req.GetCallbackUrl()),
		CorrelationID:        strings.TrimSpace(req.GetCorrelationId()),
		EventTimestampUnixMs: req.GetEventTimestampUnixMs(),
	}

	res, err := s.dispatcher.Dispatch(ctx, dispatchReq)
	if err != nil {
		return nil, mapDispatchError(err)
	}

	s.logger.InfoContext(ctx, "processed order webhook callback",
		slog.String("order_code", dispatchReq.OrderCode),
		slog.String("status", dispatchReq.Status),
		slog.String("correlation_id", dispatchReq.CorrelationID),
		slog.Bool("delivered", res.Delivered),
		slog.Int("http_status_code", int(res.HTTPStatusCode)),
		slog.Int("attempts", int(res.Attempts)),
		slog.Int64("duration_ms", time.Since(startedAt).Milliseconds()),
	)

	return &webhookv1.SendOrderCallbackResponse{
		Delivered:      res.Delivered,
		HttpStatusCode: res.HTTPStatusCode,
		Attempts:       res.Attempts,
		ErrorMessage:   res.ErrorMessage,
	}, nil
}

// Pattern: Edge Input Validation — rejects malformed RPCs before acquiring worker slots or sockets.
func validateRequest(req *webhookv1.SendOrderCallbackRequest) error {
	if req == nil {
		return status.Error(codes.InvalidArgument, "request must not be nil")
	}
	if strings.TrimSpace(req.GetOrderCode()) == "" {
		return status.Error(codes.InvalidArgument, "order_code is required")
	}
	if strings.TrimSpace(req.GetStatus()) == "" {
		return status.Error(codes.InvalidArgument, "status is required")
	}

	rawURL := strings.TrimSpace(req.GetCallbackUrl())
	if rawURL == "" {
		return status.Error(codes.InvalidArgument, "callback_url is required")
	}
	if len(rawURL) > maxCallbackURLLength {
		return status.Error(codes.InvalidArgument, "callback_url exceeds maximum allowed length")
	}

	parsed, err := url.Parse(rawURL)
	if err != nil {
		return status.Errorf(codes.InvalidArgument, "callback_url is malformed: %v", err)
	}

	scheme := strings.ToLower(parsed.Scheme)
	if scheme != "http" && scheme != "https" {
		return status.Error(codes.InvalidArgument, "callback_url must use http or https scheme")
	}
	if parsed.Hostname() == "" {
		return status.Error(codes.InvalidArgument, "callback_url must include a non-empty host")
	}

	return nil
}

func mapDispatchError(err error) error {
	switch {
	case errors.Is(err, dispatcher.ErrBackpressure):
		return status.Errorf(codes.ResourceExhausted, "webhook dispatcher saturated: %v", err)
	case errors.Is(err, context.Canceled):
		return status.Errorf(codes.Canceled, "webhook callback canceled: %v", err)
	case errors.Is(err, context.DeadlineExceeded):
		return status.Errorf(codes.DeadlineExceeded, "webhook callback deadline exceeded: %v", err)
	default:
		return status.Errorf(codes.Internal, "webhook callback dispatch failed: %v", err)
	}
}
