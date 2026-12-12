package dispatcher

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"math/rand/v2"
	"net"
	"net/http"
	"time"
)

const (
	defaultMaxConcurrent  = 64
	defaultAttemptTimeout = 3 * time.Second
	defaultMaxAttempts    = 3
	defaultBaseBackoff    = 100 * time.Millisecond
	defaultMaxBackoff     = 5 * time.Second
	maxDrainBytes         = 1 << 20 // 1 MiB ceiling prevents unbounded body reads while keeping connections reusable.
)

// ErrBackpressure indicates all outbound webhook worker slots were busy until the caller context expired.
var ErrBackpressure = errors.New("webhook dispatcher concurrency limit reached")

// Options configures a Dispatcher instance.
type Options struct {
	MaxConcurrent  int
	AttemptTimeout time.Duration
	MaxAttempts    int
	BaseBackoff    time.Duration
	MaxBackoff     time.Duration
	HTTPClient     *http.Client
	Logger         *slog.Logger
}

// Request represents an outbound order callback delivery task.
type Request struct {
	OrderCode            string
	Status               string
	CallbackURL          string
	CorrelationID        string
	EventTimestampUnixMs int64
}

// Result summarizes the outcome of a webhook HTTP delivery attempt sequence.
type Result struct {
	Delivered      bool
	HTTPStatusCode int32
	Attempts       int32
	ErrorMessage   string
}

// CallbackPayload is the JSON envelope posted to the client's callback URL.
type CallbackPayload struct {
	OrderCode            string `json:"orderCode"`
	Status               string `json:"status"`
	CorrelationID        string `json:"correlationId"`
	EventTimestampUnixMs int64  `json:"eventTimestampUnixMs"`
}

// Pattern: Bounded Worker Semaphore + Jittered Exponential Backoff — bounds in-flight outbound HTTP
// sockets under burst load and spreads retry delays across attempts to prevent retry storms.
type Dispatcher struct {
	client         *http.Client
	sem            chan struct{}
	attemptTimeout time.Duration
	maxAttempts    int
	baseBackoff    time.Duration
	maxBackoff     time.Duration
	logger         *slog.Logger
}

// New constructs a Dispatcher with pooled HTTP transport and bounded concurrency.
func New(opts Options) *Dispatcher {
	maxConcurrent := opts.MaxConcurrent
	if maxConcurrent <= 0 {
		maxConcurrent = defaultMaxConcurrent
	}

	attemptTimeout := opts.AttemptTimeout
	if attemptTimeout <= 0 {
		attemptTimeout = defaultAttemptTimeout
	}

	maxAttempts := opts.MaxAttempts
	if maxAttempts <= 0 {
		maxAttempts = defaultMaxAttempts
	}

	baseBackoff := opts.BaseBackoff
	if baseBackoff <= 0 {
		baseBackoff = defaultBaseBackoff
	}

	maxBackoff := opts.MaxBackoff
	if maxBackoff <= 0 {
		maxBackoff = defaultMaxBackoff
	}
	if maxBackoff < baseBackoff {
		maxBackoff = baseBackoff
	}

	logger := opts.Logger
	if logger == nil {
		logger = slog.Default()
	}

	client := opts.HTTPClient
	if client == nil {
		client = newPooledHTTPClient(maxConcurrent)
	}

	return &Dispatcher{
		client:         client,
		sem:            make(chan struct{}, maxConcurrent),
		attemptTimeout: attemptTimeout,
		maxAttempts:    maxAttempts,
		baseBackoff:    baseBackoff,
		maxBackoff:     maxBackoff,
		logger:         logger,
	}
}

// newPooledHTTPClient builds a shared HTTP client with bounded keep-alive connection pooling.
func newPooledHTTPClient(maxConcurrent int) *http.Client {
	dialer := &net.Dialer{
		Timeout:   3 * time.Second,
		KeepAlive: 30 * time.Second,
	}
	transport := &http.Transport{
		Proxy:                 http.ProxyFromEnvironment,
		DialContext:           dialer.DialContext,
		ForceAttemptHTTP2:     true,
		MaxIdleConns:          max(128, maxConcurrent*2),
		MaxIdleConnsPerHost:   max(64, maxConcurrent),
		MaxConnsPerHost:       max(64, maxConcurrent*2),
		IdleConnTimeout:       90 * time.Second,
		TLSHandshakeTimeout:   5 * time.Second,
		ExpectContinueTimeout: 1 * time.Second,
	}
	return &http.Client{
		Transport: transport,
	}
}

// CloseIdleConnections releases idle pooled HTTP connections during graceful shutdown.
func (d *Dispatcher) CloseIdleConnections() {
	if d != nil && d.client != nil {
		d.client.CloseIdleConnections()
	}
}

// Dispatch delivers an outbound HTTP POST callback with bounded concurrency and retry backoff.
func (d *Dispatcher) Dispatch(ctx context.Context, req Request) (Result, error) {
	if err := ctx.Err(); err != nil {
		return Result{ErrorMessage: err.Error()}, err
	}

	// Acquire a bounded worker slot without blocking past the caller's deadline.
	select {
	case d.sem <- struct{}{}:
	default:
		select {
		case d.sem <- struct{}{}:
		case <-ctx.Done():
			return Result{ErrorMessage: ctx.Err().Error()}, fmt.Errorf("%w: %w", ErrBackpressure, ctx.Err())
		}
	}
	defer func() { <-d.sem }()

	payloadBytes, err := json.Marshal(CallbackPayload{
		OrderCode:            req.OrderCode,
		Status:               req.Status,
		CorrelationID:        req.CorrelationID,
		EventTimestampUnixMs: req.EventTimestampUnixMs,
	})
	if err != nil {
		return Result{ErrorMessage: err.Error()}, fmt.Errorf("marshal callback payload: %w", err)
	}

	var (
		lastStatus int32
		lastErrMsg string
	)

	for attempt := 1; attempt <= d.maxAttempts; attempt++ {
		if err := ctx.Err(); err != nil {
			return Result{
				Delivered:      false,
				HTTPStatusCode: lastStatus,
				Attempts:       int32(attempt - 1),
				ErrorMessage:   err.Error(),
			}, err
		}

		statusCode, attemptErr := d.doAttempt(ctx, req, payloadBytes)
		if attemptErr == nil {
			lastStatus = int32(statusCode)
			if statusCode >= http.StatusOK && statusCode < http.StatusMultipleChoices {
				return Result{
					Delivered:      true,
					HTTPStatusCode: lastStatus,
					Attempts:       int32(attempt),
				}, nil
			}

			if !shouldRetryStatus(statusCode) {
				return Result{
					Delivered:      false,
					HTTPStatusCode: lastStatus,
					Attempts:       int32(attempt),
					ErrorMessage:   fmt.Sprintf("non-retryable HTTP status %d", statusCode),
				}, nil
			}

			lastErrMsg = fmt.Sprintf("retryable HTTP status %d", statusCode)
		} else {
			if ctx.Err() != nil {
				return Result{
					Delivered:      false,
					HTTPStatusCode: lastStatus,
					Attempts:       int32(attempt),
					ErrorMessage:   ctx.Err().Error(),
				}, ctx.Err()
			}
			lastStatus = 0
			lastErrMsg = attemptErr.Error()
		}

		if attempt < d.maxAttempts {
			delay := d.backoffDelay(attempt)
			d.logger.WarnContext(ctx, "webhook delivery attempt failed; scheduling retry",
				slog.String("order_code", req.OrderCode),
				slog.String("correlation_id", req.CorrelationID),
				slog.Int("attempt", attempt),
				slog.Int("max_attempts", d.maxAttempts),
				slog.Int("http_status", int(lastStatus)),
				slog.Duration("backoff", delay),
				slog.String("error", lastErrMsg),
			)
			if err := sleepWithContext(ctx, delay); err != nil {
				return Result{
					Delivered:      false,
					HTTPStatusCode: lastStatus,
					Attempts:       int32(attempt),
					ErrorMessage:   err.Error(),
				}, err
			}
		}
	}

	return Result{
		Delivered:      false,
		HTTPStatusCode: lastStatus,
		Attempts:       int32(d.maxAttempts),
		ErrorMessage:   lastErrMsg,
	}, nil
}

func (d *Dispatcher) doAttempt(parentCtx context.Context, req Request, payloadBytes []byte) (int, error) {
	attemptCtx, cancel := context.WithTimeout(parentCtx, d.attemptTimeout)
	defer cancel()

	httpReq, err := http.NewRequestWithContext(attemptCtx, http.MethodPost, req.CallbackURL, bytes.NewReader(payloadBytes))
	if err != nil {
		return 0, fmt.Errorf("build callback HTTP request: %w", err)
	}
	httpReq.Header.Set("Content-Type", "application/json")
	httpReq.Header.Set("X-Correlation-Id", req.CorrelationID)
	httpReq.Header.Set("X-Order-Code", req.OrderCode)

	resp, err := d.client.Do(httpReq)
	if err != nil {
		return 0, fmt.Errorf("execute callback HTTP POST: %w", err)
	}

	// Drain and close the response body so the underlying TCP connection returns to the keep-alive pool.
	drainAndClose(resp.Body)
	return resp.StatusCode, nil
}

func drainAndClose(body io.ReadCloser) {
	if body == nil {
		return
	}
	_, _ = io.Copy(io.Discard, io.LimitReader(body, maxDrainBytes))
	_ = body.Close()
}

func shouldRetryStatus(statusCode int) bool {
	return statusCode == http.StatusTooManyRequests || statusCode >= http.StatusInternalServerError
}

// backoffDelay computes equal-jitter exponential backoff in [exp/2, exp] capped at maxBackoff.
func (d *Dispatcher) backoffDelay(attempt int) time.Duration {
	shift := min(max(attempt-1, 0), 10)
	exp := d.baseBackoff << shift
	if exp <= 0 || exp > d.maxBackoff {
		exp = d.maxBackoff
	}
	half := exp / 2
	jitterRange := exp - half
	if jitterRange <= 0 {
		return exp
	}
	return half + time.Duration(rand.Int64N(int64(jitterRange)+1))
}

func sleepWithContext(ctx context.Context, delay time.Duration) error {
	if delay <= 0 {
		return ctx.Err()
	}
	timer := time.NewTimer(delay)
	defer timer.Stop()

	select {
	case <-timer.C:
		return nil
	case <-ctx.Done():
		return ctx.Err()
	}
}
