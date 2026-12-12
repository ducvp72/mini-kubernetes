package grpcserver

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	webhookv1 "github.com/ducvp72/mini-kubernetes/services/webhook-service/gen/webhook/v1"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/dispatcher"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/status"
	"google.golang.org/grpc/test/bufconn"
)

func quietLogger() *slog.Logger {
	return slog.New(slog.NewTextHandler(io.Discard, nil))
}

func startBufconnClient(t *testing.T, disp CallbackDispatcher) (webhookv1.WebhookServiceClient, *Server) {
	t.Helper()

	lis := bufconn.Listen(1 << 20)
	svc := New(disp, quietLogger())
	grpcSrv := NewGRPCServer(svc)

	go func() {
		_ = grpcSrv.Serve(lis)
	}()

	conn, err := grpc.NewClient(
		"passthrough:///bufnet",
		grpc.WithContextDialer(func(ctx context.Context, _ string) (net.Conn, error) {
			return lis.DialContext(ctx)
		}),
		grpc.WithTransportCredentials(insecure.NewCredentials()),
	)
	if err != nil {
		grpcSrv.Stop()
		_ = lis.Close()
		t.Fatalf("dial bufconn gRPC client: %v", err)
	}

	t.Cleanup(func() {
		_ = conn.Close()
		grpcSrv.GracefulStop()
		_ = lis.Close()
	})

	return webhookv1.NewWebhookServiceClient(conn), svc
}

type stubDispatcher struct {
	fn func(ctx context.Context, req dispatcher.Request) (dispatcher.Result, error)
}

func (s stubDispatcher) Dispatch(ctx context.Context, req dispatcher.Request) (dispatcher.Result, error) {
	return s.fn(ctx, req)
}

func TestSendOrderCallback_HappyPath_Bufconn(t *testing.T) {
	t.Parallel()

	var (
		receivedPayload dispatcher.CallbackPayload
		receivedCorrID  string
		receivedOrder   string
	)

	callbackServer := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		receivedCorrID = r.Header.Get("X-Correlation-Id")
		receivedOrder = r.Header.Get("X-Order-Code")
		if err := json.NewDecoder(r.Body).Decode(&receivedPayload); err != nil {
			t.Errorf("decode callback JSON: %v", err)
		}
		w.WriteHeader(http.StatusOK)
	}))
	defer callbackServer.Close()

	disp := dispatcher.New(dispatcher.Options{
		MaxConcurrent:  8,
		AttemptTimeout: time.Second,
		MaxAttempts:    3,
		BaseBackoff:    5 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer disp.CloseIdleConnections()

	client, _ := startBufconnClient(t, disp)

	resp, err := client.SendOrderCallback(context.Background(), &webhookv1.SendOrderCallbackRequest{
		OrderCode:            "ord-grpc-001",
		Status:               "CONFIRMED",
		CallbackUrl:          callbackServer.URL + "/callback",
		CorrelationId:        "corr-grpc-001",
		EventTimestampUnixMs: 1732345678000,
	})
	if err != nil {
		t.Fatalf("SendOrderCallback RPC failed: %v", err)
	}

	if !resp.GetDelivered() || resp.GetHttpStatusCode() != http.StatusOK || resp.GetAttempts() != 1 || resp.GetErrorMessage() != "" {
		t.Fatalf("unexpected RPC response: %+v", resp)
	}
	if receivedCorrID != "corr-grpc-001" || receivedOrder != "ord-grpc-001" {
		t.Fatalf("unexpected headers: corr=%q order=%q", receivedCorrID, receivedOrder)
	}
	if receivedPayload.OrderCode != "ord-grpc-001" || receivedPayload.Status != "CONFIRMED" ||
		receivedPayload.EventTimestampUnixMs != 1732345678000 {
		t.Fatalf("unexpected payload: %+v", receivedPayload)
	}
}

func TestSendOrderCallback_ValidationErrors(t *testing.T) {
	t.Parallel()

	disp := dispatcher.New(dispatcher.Options{Logger: quietLogger()})
	defer disp.CloseIdleConnections()

	client, svc := startBufconnClient(t, disp)

	// Direct nil request check (cannot be sent as nil wire message over protobuf).
	if _, err := svc.SendOrderCallback(context.Background(), nil); status.Code(err) != codes.InvalidArgument {
		t.Fatalf("nil request code = %v, want InvalidArgument", status.Code(err))
	}

	cases := []struct {
		name string
		req  *webhookv1.SendOrderCallbackRequest
	}{
		{
			name: "empty order_code",
			req:  &webhookv1.SendOrderCallbackRequest{OrderCode: "   ", Status: "CONFIRMED", CallbackUrl: "http://example.com/cb"},
		},
		{
			name: "empty status",
			req:  &webhookv1.SendOrderCallbackRequest{OrderCode: "ord-1", Status: "", CallbackUrl: "http://example.com/cb"},
		},
		{
			name: "empty callback_url",
			req:  &webhookv1.SendOrderCallbackRequest{OrderCode: "ord-1", Status: "CONFIRMED", CallbackUrl: ""},
		},
		{
			name: "ftp scheme rejected",
			req:  &webhookv1.SendOrderCallbackRequest{OrderCode: "ord-1", Status: "CONFIRMED", CallbackUrl: "ftp://example.com/cb"},
		},
		{
			name: "missing host rejected",
			req:  &webhookv1.SendOrderCallbackRequest{OrderCode: "ord-1", Status: "CONFIRMED", CallbackUrl: "http://:8090/cb"},
		},
		{
			name: "malformed URL rejected",
			req:  &webhookv1.SendOrderCallbackRequest{OrderCode: "ord-1", Status: "CONFIRMED", CallbackUrl: "http://[::1"},
		},
		{
			name: "oversized callback_url rejected",
			req: &webhookv1.SendOrderCallbackRequest{
				OrderCode:   "ord-1",
				Status:      "CONFIRMED",
				CallbackUrl: "https://example.com/" + strings.Repeat("a", maxCallbackURLLength+1),
			},
		},
	}

	for _, tc := range cases {
		tc := tc
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			_, err := client.SendOrderCallback(context.Background(), tc.req)
			if status.Code(err) != codes.InvalidArgument {
				t.Fatalf("got code %v (err=%v), want InvalidArgument", status.Code(err), err)
			}
		})
	}
}

func TestSendOrderCallback_FailedDeliveryResponseMapping(t *testing.T) {
	t.Parallel()

	t.Run("non-retryable 400 maps to delivered=false attempts=1", func(t *testing.T) {
		t.Parallel()

		ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			w.WriteHeader(http.StatusBadRequest)
		}))
		defer ts.Close()

		disp := dispatcher.New(dispatcher.Options{
			MaxConcurrent:  4,
			AttemptTimeout: time.Second,
			MaxAttempts:    3,
			BaseBackoff:    2 * time.Millisecond,
			Logger:         quietLogger(),
		})
		defer disp.CloseIdleConnections()

		client, _ := startBufconnClient(t, disp)
		resp, err := client.SendOrderCallback(context.Background(), &webhookv1.SendOrderCallbackRequest{
			OrderCode:   "ord-fail-400",
			Status:      "CONFIRMED",
			CallbackUrl: ts.URL,
		})
		if err != nil {
			t.Fatalf("expected non-error RPC with failed delivery payload, got: %v", err)
		}
		if resp.GetDelivered() || resp.GetHttpStatusCode() != http.StatusBadRequest || resp.GetAttempts() != 1 || resp.GetErrorMessage() == "" {
			t.Fatalf("unexpected response: %+v", resp)
		}
	})

	t.Run("exhausted 503 retries maps to delivered=false attempts=2", func(t *testing.T) {
		t.Parallel()

		ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			w.WriteHeader(http.StatusServiceUnavailable)
		}))
		defer ts.Close()

		disp := dispatcher.New(dispatcher.Options{
			MaxConcurrent:  4,
			AttemptTimeout: time.Second,
			MaxAttempts:    2,
			BaseBackoff:    2 * time.Millisecond,
			Logger:         quietLogger(),
		})
		defer disp.CloseIdleConnections()

		client, _ := startBufconnClient(t, disp)
		resp, err := client.SendOrderCallback(context.Background(), &webhookv1.SendOrderCallbackRequest{
			OrderCode:   "ord-fail-503",
			Status:      "CONFIRMED",
			CallbackUrl: ts.URL,
		})
		if err != nil {
			t.Fatalf("unexpected RPC error: %v", err)
		}
		if resp.GetDelivered() || resp.GetHttpStatusCode() != http.StatusServiceUnavailable || resp.GetAttempts() != 2 || resp.GetErrorMessage() == "" {
			t.Fatalf("unexpected response: %+v", resp)
		}
	})
}

func TestSendOrderCallback_DispatcherErrorCodeMapping(t *testing.T) {
	t.Parallel()

	cases := []struct {
		name     string
		disp     CallbackDispatcher
		wantCode codes.Code
	}{
		{
			name:     "nil dispatcher returns Internal",
			disp:     nil,
			wantCode: codes.Internal,
		},
		{
			name: "backpressure returns ResourceExhausted",
			disp: stubDispatcher{fn: func(context.Context, dispatcher.Request) (dispatcher.Result, error) {
				return dispatcher.Result{}, fmt.Errorf("%w: timeout", dispatcher.ErrBackpressure)
			}},
			wantCode: codes.ResourceExhausted,
		},
		{
			name: "canceled returns Canceled",
			disp: stubDispatcher{fn: func(context.Context, dispatcher.Request) (dispatcher.Result, error) {
				return dispatcher.Result{}, context.Canceled
			}},
			wantCode: codes.Canceled,
		},
		{
			name: "deadline exceeded returns DeadlineExceeded",
			disp: stubDispatcher{fn: func(context.Context, dispatcher.Request) (dispatcher.Result, error) {
				return dispatcher.Result{}, context.DeadlineExceeded
			}},
			wantCode: codes.DeadlineExceeded,
		},
		{
			name: "unexpected error returns Internal",
			disp: stubDispatcher{fn: func(context.Context, dispatcher.Request) (dispatcher.Result, error) {
				return dispatcher.Result{}, errors.New("boom")
			}},
			wantCode: codes.Internal,
		},
	}

	for _, tc := range cases {
		tc := tc
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			client, _ := startBufconnClient(t, tc.disp)
			_, err := client.SendOrderCallback(context.Background(), &webhookv1.SendOrderCallbackRequest{
				OrderCode:   "ord-err",
				Status:      "CONFIRMED",
				CallbackUrl: "https://example.com/callback",
			})
			if status.Code(err) != tc.wantCode {
				t.Fatalf("got status code %v (err=%v), want %v", status.Code(err), err, tc.wantCode)
			}
		})
	}
}

func TestSendOrderCallback_ConcurrentRPCs_Race(t *testing.T) {
	t.Parallel()

	var received atomic.Int32
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		received.Add(1)
		w.WriteHeader(http.StatusOK)
	}))
	defer ts.Close()

	disp := dispatcher.New(dispatcher.Options{
		MaxConcurrent:  6,
		AttemptTimeout: 2 * time.Second,
		MaxAttempts:    2,
		BaseBackoff:    5 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer disp.CloseIdleConnections()

	client, _ := startBufconnClient(t, disp)

	const totalRPCs = 30
	var wg sync.WaitGroup
	for i := 0; i < totalRPCs; i++ {
		i := i
		wg.Add(1)
		go func() {
			defer wg.Done()
			resp, err := client.SendOrderCallback(context.Background(), &webhookv1.SendOrderCallbackRequest{
				OrderCode:            fmt.Sprintf("ord-conc-%02d", i),
				Status:               "CONFIRMED",
				CallbackUrl:          ts.URL + "/callback",
				CorrelationId:        fmt.Sprintf("corr-%02d", i),
				EventTimestampUnixMs: time.Now().UnixMilli(),
			})
			if err != nil {
				t.Errorf("RPC %d failed: %v", i, err)
				return
			}
			if !resp.GetDelivered() || resp.GetHttpStatusCode() != http.StatusOK {
				t.Errorf("RPC %d unexpected response: %+v", i, resp)
			}
		}()
	}

	wg.Wait()
	if received.Load() != totalRPCs {
		t.Fatalf("received %d HTTP callbacks, want %d", received.Load(), totalRPCs)
	}
}

func TestNew_NilLoggerFallsBackToDefault(t *testing.T) {
	t.Parallel()

	srv := New(stubDispatcher{fn: func(context.Context, dispatcher.Request) (dispatcher.Result, error) {
		return dispatcher.Result{Delivered: true, HTTPStatusCode: 200, Attempts: 1}, nil
	}}, nil)
	if srv.logger == nil {
		t.Fatal("expected non-nil default logger")
	}
}
