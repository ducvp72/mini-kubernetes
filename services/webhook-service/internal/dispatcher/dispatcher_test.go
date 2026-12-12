package dispatcher

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

func quietLogger() *slog.Logger {
	return slog.New(slog.NewTextHandler(io.Discard, nil))
}

func TestDispatcher_HappyPath(t *testing.T) {
	t.Parallel()

	var (
		gotMethod      string
		gotContentType string
		gotCorrID      string
		gotOrderHeader string
		gotPayload     CallbackPayload
	)

	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotMethod = r.Method
		gotContentType = r.Header.Get("Content-Type")
		gotCorrID = r.Header.Get("X-Correlation-Id")
		gotOrderHeader = r.Header.Get("X-Order-Code")
		if err := json.NewDecoder(r.Body).Decode(&gotPayload); err != nil {
			t.Errorf("decode body: %v", err)
		}
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte(`{"ok":true}`))
	}))
	defer ts.Close()

	d := New(Options{
		MaxConcurrent:  4,
		AttemptTimeout: time.Second,
		MaxAttempts:    3,
		BaseBackoff:    5 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	res, err := d.Dispatch(context.Background(), Request{
		OrderCode:            "ord-001",
		Status:               "CONFIRMED",
		CallbackURL:          ts.URL + "/callback",
		CorrelationID:        "corr-001",
		EventTimestampUnixMs: 1732345678901,
	})
	if err != nil {
		t.Fatalf("Dispatch() returned unexpected error: %v", err)
	}
	if !res.Delivered || res.HTTPStatusCode != http.StatusOK || res.Attempts != 1 || res.ErrorMessage != "" {
		t.Fatalf("unexpected result: %+v", res)
	}
	if gotMethod != http.MethodPost {
		t.Errorf("method = %q, want POST", gotMethod)
	}
	if gotContentType != "application/json" {
		t.Errorf("Content-Type = %q, want application/json", gotContentType)
	}
	if gotCorrID != "corr-001" {
		t.Errorf("X-Correlation-Id = %q, want corr-001", gotCorrID)
	}
	if gotOrderHeader != "ord-001" {
		t.Errorf("X-Order-Code = %q, want ord-001", gotOrderHeader)
	}
	if gotPayload.OrderCode != "ord-001" || gotPayload.Status != "CONFIRMED" ||
		gotPayload.CorrelationID != "corr-001" || gotPayload.EventTimestampUnixMs != 1732345678901 {
		t.Errorf("unexpected payload: %+v", gotPayload)
	}
}

func TestDispatcher_Transient503RetrySucceeds(t *testing.T) {
	t.Parallel()

	var calls atomic.Int32
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		if calls.Add(1) == 1 {
			w.WriteHeader(http.StatusServiceUnavailable)
			return
		}
		w.WriteHeader(http.StatusOK)
	}))
	defer ts.Close()

	d := New(Options{
		MaxConcurrent:  4,
		AttemptTimeout: time.Second,
		MaxAttempts:    3,
		BaseBackoff:    5 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	res, err := d.Dispatch(context.Background(), Request{
		OrderCode:   "ord-retry-503",
		Status:      "CONFIRMED",
		CallbackURL: ts.URL,
	})
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	if !res.Delivered || res.HTTPStatusCode != http.StatusOK || res.Attempts != 2 {
		t.Fatalf("unexpected result: %+v", res)
	}
	if calls.Load() != 2 {
		t.Fatalf("expected 2 HTTP calls, got %d", calls.Load())
	}
}

func TestDispatcher_Retryable429ThenSucceeds(t *testing.T) {
	t.Parallel()

	var calls atomic.Int32
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		switch calls.Add(1) {
		case 1:
			w.WriteHeader(http.StatusTooManyRequests)
		case 2:
			w.WriteHeader(http.StatusBadGateway)
		default:
			w.WriteHeader(http.StatusAccepted)
		}
	}))
	defer ts.Close()

	d := New(Options{
		MaxConcurrent:  4,
		AttemptTimeout: time.Second,
		MaxAttempts:    3,
		BaseBackoff:    2 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	res, err := d.Dispatch(context.Background(), Request{
		OrderCode:   "ord-retry-429",
		Status:      "CONFIRMED",
		CallbackURL: ts.URL,
	})
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	if !res.Delivered || res.HTTPStatusCode != http.StatusAccepted || res.Attempts != 3 {
		t.Fatalf("unexpected result: %+v", res)
	}
}

func TestDispatcher_NonRetryable4xxDoesNotRetry(t *testing.T) {
	t.Parallel()

	statuses := []int{
		http.StatusBadRequest,
		http.StatusUnauthorized,
		http.StatusForbidden,
		http.StatusNotFound,
		http.StatusUnprocessableEntity,
	}

	for _, statusCode := range statuses {
		statusCode := statusCode
		t.Run(http.StatusText(statusCode), func(t *testing.T) {
			t.Parallel()

			var calls atomic.Int32
			ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
				calls.Add(1)
				w.WriteHeader(statusCode)
			}))
			defer ts.Close()

			d := New(Options{
				MaxConcurrent:  4,
				AttemptTimeout: time.Second,
				MaxAttempts:    3,
				BaseBackoff:    2 * time.Millisecond,
				Logger:         quietLogger(),
			})
			defer d.CloseIdleConnections()

			res, err := d.Dispatch(context.Background(), Request{
				OrderCode:   "ord-4xx",
				Status:      "CONFIRMED",
				CallbackURL: ts.URL,
			})
			if err != nil {
				t.Fatalf("unexpected error: %v", err)
			}
			if res.Delivered || res.Attempts != 1 || int(res.HTTPStatusCode) != statusCode || res.ErrorMessage == "" {
				t.Fatalf("unexpected result: %+v", res)
			}
			if calls.Load() != 1 {
				t.Fatalf("expected exactly 1 call, got %d", calls.Load())
			}
		})
	}
}

func TestDispatcher_MaxAttemptsExhausted_HTTP500(t *testing.T) {
	t.Parallel()

	var calls atomic.Int32
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		calls.Add(1)
		w.WriteHeader(http.StatusInternalServerError)
	}))
	defer ts.Close()

	d := New(Options{
		MaxConcurrent:  4,
		AttemptTimeout: time.Second,
		MaxAttempts:    3,
		BaseBackoff:    2 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	res, err := d.Dispatch(context.Background(), Request{
		OrderCode:   "ord-500",
		Status:      "CONFIRMED",
		CallbackURL: ts.URL,
	})
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	if res.Delivered || res.HTTPStatusCode != http.StatusInternalServerError || res.Attempts != 3 || res.ErrorMessage == "" {
		t.Fatalf("unexpected result: %+v", res)
	}
	if calls.Load() != 3 {
		t.Fatalf("expected 3 attempts, got %d", calls.Load())
	}
}

func TestDispatcher_MaxAttemptsExhausted_NetworkError(t *testing.T) {
	t.Parallel()

	// Start and immediately close a test server to get a guaranteed refused loopback port.
	ts := httptest.NewServer(http.HandlerFunc(func(http.ResponseWriter, *http.Request) {}))
	closedURL := ts.URL
	ts.Close()

	d := New(Options{
		MaxConcurrent:  4,
		AttemptTimeout: 200 * time.Millisecond,
		MaxAttempts:    2,
		BaseBackoff:    2 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	res, err := d.Dispatch(context.Background(), Request{
		OrderCode:   "ord-neterr",
		Status:      "CONFIRMED",
		CallbackURL: closedURL,
	})
	if err != nil {
		t.Fatalf("expected nil transport error on exhausted retries, got: %v", err)
	}
	if res.Delivered || res.HTTPStatusCode != 0 || res.Attempts != 2 || res.ErrorMessage == "" {
		t.Fatalf("unexpected result: %+v", res)
	}
}

func TestDispatcher_PerAttemptTimeoutAbortAndRetry(t *testing.T) {
	t.Parallel()

	unblock := make(chan struct{})

	var calls atomic.Int32
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		calls.Add(1)
		select {
		case <-r.Context().Done():
		case <-unblock:
			w.WriteHeader(http.StatusOK)
		}
	}))
	defer ts.Close()
	// Close unblock before ts.Close() runs (LIFO defer order) so slow handlers exit immediately.
	defer close(unblock)

	d := New(Options{
		MaxConcurrent:  4,
		AttemptTimeout: 40 * time.Millisecond,
		MaxAttempts:    2,
		BaseBackoff:    5 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	res, err := d.Dispatch(context.Background(), Request{
		OrderCode:   "ord-timeout",
		Status:      "CONFIRMED",
		CallbackURL: ts.URL,
	})
	if err != nil {
		t.Fatalf("expected nil error on per-attempt timeouts with live parent ctx, got: %v", err)
	}
	if res.Delivered || res.Attempts != 2 || !strings.Contains(res.ErrorMessage, "context deadline exceeded") {
		t.Fatalf("unexpected result: %+v", res)
	}
	if calls.Load() != 2 {
		t.Fatalf("expected 2 timed-out attempts, got %d", calls.Load())
	}
}

func TestDispatcher_ContextCanceledAbort(t *testing.T) {
	t.Parallel()

	t.Run("pre-canceled context makes zero HTTP calls", func(t *testing.T) {
		t.Parallel()

		var calls atomic.Int32
		ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			calls.Add(1)
			w.WriteHeader(http.StatusOK)
		}))
		defer ts.Close()

		d := New(Options{MaxConcurrent: 2, Logger: quietLogger()})
		defer d.CloseIdleConnections()

		ctx, cancel := context.WithCancel(context.Background())
		cancel()

		_, err := d.Dispatch(ctx, Request{OrderCode: "ord-pre", Status: "CONFIRMED", CallbackURL: ts.URL})
		if !errors.Is(err, context.Canceled) {
			t.Fatalf("expected context.Canceled, got %v", err)
		}
		if calls.Load() != 0 {
			t.Fatalf("expected 0 calls, got %d", calls.Load())
		}
	})

	t.Run("canceled during backoff aborts before retry", func(t *testing.T) {
		t.Parallel()

		var calls atomic.Int32
		ctx, cancel := context.WithCancel(context.Background())
		defer cancel()

		ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			calls.Add(1)
			w.WriteHeader(http.StatusServiceUnavailable)
			go func() {
				time.Sleep(15 * time.Millisecond)
				cancel()
			}()
		}))
		defer ts.Close()

		d := New(Options{
			MaxConcurrent:  2,
			AttemptTimeout: time.Second,
			MaxAttempts:    3,
			BaseBackoff:    2 * time.Second,
			Logger:         quietLogger(),
		})
		defer d.CloseIdleConnections()

		res, err := d.Dispatch(ctx, Request{OrderCode: "ord-backoff-cancel", Status: "CONFIRMED", CallbackURL: ts.URL})
		if !errors.Is(err, context.Canceled) {
			t.Fatalf("expected context.Canceled, got %v", err)
		}
		if res.Delivered || res.Attempts != 1 || calls.Load() != 1 {
			t.Fatalf("expected abort after 1 attempt, got res=%+v calls=%d", res, calls.Load())
		}
	})

	t.Run("canceled in-flight aborts immediately", func(t *testing.T) {
		t.Parallel()

		started := make(chan struct{})
		unblock := make(chan struct{})
		ts := httptest.NewServer(http.HandlerFunc(func(_ http.ResponseWriter, r *http.Request) {
			close(started)
			select {
			case <-r.Context().Done():
			case <-unblock:
			}
		}))
		defer ts.Close()
		defer close(unblock)

		d := New(Options{
			MaxConcurrent:  2,
			AttemptTimeout: 5 * time.Second,
			MaxAttempts:    3,
			BaseBackoff:    10 * time.Millisecond,
			Logger:         quietLogger(),
		})
		defer d.CloseIdleConnections()

		ctx, cancel := context.WithCancel(context.Background())
		go func() {
			<-started
			cancel()
		}()

		res, err := d.Dispatch(ctx, Request{OrderCode: "ord-inflight-cancel", Status: "CONFIRMED", CallbackURL: ts.URL})
		if !errors.Is(err, context.Canceled) {
			t.Fatalf("expected context.Canceled, got %v", err)
		}
		if res.Attempts != 1 {
			t.Fatalf("expected 1 attempt before cancel, got %d", res.Attempts)
		}
	})
}

func TestDispatcher_BackpressureWhenSemaphoreSaturated(t *testing.T) {
	t.Parallel()

	entered := make(chan struct{}, 2)
	release := make(chan struct{})

	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		entered <- struct{}{}
		<-release
		w.WriteHeader(http.StatusOK)
	}))
	defer ts.Close()
	defer close(release)

	d := New(Options{
		MaxConcurrent:  2,
		AttemptTimeout: 5 * time.Second,
		MaxAttempts:    1,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	var wg sync.WaitGroup
	for i := 0; i < 2; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			_, _ = d.Dispatch(context.Background(), Request{
				OrderCode:   "ord-blocker",
				Status:      "CONFIRMED",
				CallbackURL: ts.URL,
			})
		}()
	}

	// Wait deterministically until both semaphore slots are occupied inside the HTTP handler.
	<-entered
	<-entered

	waitCtx, cancel := context.WithTimeout(context.Background(), 30*time.Millisecond)
	defer cancel()

	_, err := d.Dispatch(waitCtx, Request{
		OrderCode:   "ord-shed",
		Status:      "CONFIRMED",
		CallbackURL: ts.URL,
	})
	if !errors.Is(err, ErrBackpressure) {
		t.Fatalf("expected ErrBackpressure when semaphore saturated, got %v", err)
	}

	// Unblock holders and wait cleanly.
	release <- struct{}{}
	release <- struct{}{}
	wg.Wait()
}

func TestDispatcher_BoundedSemaphoreConcurrencyStress(t *testing.T) {
	t.Parallel()

	const (
		maxSlots       = 4
		totalRequests  = 50
		handlerLatency = 10 * time.Millisecond
	)

	var (
		inFlight    atomic.Int32
		maxObserved atomic.Int32
	)

	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		cur := inFlight.Add(1)
		for {
			prev := maxObserved.Load()
			if cur <= prev || maxObserved.CompareAndSwap(prev, cur) {
				break
			}
		}
		time.Sleep(handlerLatency)
		inFlight.Add(-1)
		w.WriteHeader(http.StatusOK)
	}))
	defer ts.Close()

	d := New(Options{
		MaxConcurrent:  maxSlots,
		AttemptTimeout: 2 * time.Second,
		MaxAttempts:    2,
		BaseBackoff:    5 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer d.CloseIdleConnections()

	var (
		wg        sync.WaitGroup
		succeeded atomic.Int32
	)

	for i := 0; i < totalRequests; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			res, err := d.Dispatch(context.Background(), Request{
				OrderCode:   "ord-stress",
				Status:      "CONFIRMED",
				CallbackURL: ts.URL,
			})
			if err != nil {
				t.Errorf("unexpected dispatch error: %v", err)
				return
			}
			if !res.Delivered {
				t.Errorf("expected delivered=true, got %+v", res)
				return
			}
			succeeded.Add(1)
		}()
	}

	wg.Wait()

	if succeeded.Load() != totalRequests {
		t.Fatalf("succeeded = %d, want %d", succeeded.Load(), totalRequests)
	}
	if peak := maxObserved.Load(); peak > maxSlots {
		t.Fatalf("concurrency semaphore breached: max observed in-flight = %d, limit = %d", peak, maxSlots)
	}
}

func TestDispatcher_DefaultsAndHelpers(t *testing.T) {
	t.Parallel()

	d := New(Options{
		BaseBackoff: 200 * time.Millisecond,
		MaxBackoff:  100 * time.Millisecond, // MaxBackoff < BaseBackoff clamps to BaseBackoff.
	})
	if d.maxAttempts != defaultMaxAttempts || d.attemptTimeout != defaultAttemptTimeout {
		t.Fatalf("expected defaults applied, got maxAttempts=%d timeout=%v", d.maxAttempts, d.attemptTimeout)
	}
	if d.maxBackoff != 200*time.Millisecond {
		t.Fatalf("maxBackoff = %v, want 200ms", d.maxBackoff)
	}

	delay := d.backoffDelay(5)
	if delay < 100*time.Millisecond || delay > 200*time.Millisecond {
		t.Fatalf("backoffDelay(5) = %v, expected within [100ms, 200ms]", delay)
	}

	drainAndClose(nil)
	var nilDisp *Dispatcher
	nilDisp.CloseIdleConnections()
	d.CloseIdleConnections()

	if err := sleepWithContext(context.Background(), 0); err != nil {
		t.Fatalf("sleepWithContext(0) returned error: %v", err)
	}
}

func TestDispatcher_HTTPProxyAndNoProxy(t *testing.T) {
	// t.Setenv mutates process-wide environment variables, so this test and its subtests must not run in parallel.
	// Note: Go's http.ProxyFromEnvironment caches environment variables once per process via sync.Once,
	// so all proxy/no-proxy scenarios share one proxy server and one environment configuration.
	var (
		upstreamCalls atomic.Int32
		proxyCalls    atomic.Int32
		ssrfCalls     atomic.Int32
		gotProxyHost  string
		gotPayload    CallbackPayload
		mu            sync.Mutex
	)

	upstream := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		upstreamCalls.Add(1)
		var payload CallbackPayload
		if err := json.NewDecoder(r.Body).Decode(&payload); err != nil {
			t.Errorf("decode upstream payload: %v", err)
		}
		mu.Lock()
		gotPayload = payload
		mu.Unlock()
		w.WriteHeader(http.StatusOK)
	}))
	defer upstream.Close()

	directClient := &http.Client{Timeout: time.Second}
	proxy := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		proxyCalls.Add(1)

		if r.URL.Hostname() == "169.254.169.254" {
			ssrfCalls.Add(1)
			w.Header().Set("X-Squid-Error", "ERR_ACCESS_DENIED 0")
			w.WriteHeader(http.StatusForbidden)
			return
		}

		mu.Lock()
		gotProxyHost = r.Host
		mu.Unlock()

		body, err := io.ReadAll(r.Body)
		if err != nil {
			t.Errorf("read proxy body: %v", err)
			w.WriteHeader(http.StatusBadGateway)
			return
		}

		fwdReq, err := http.NewRequestWithContext(r.Context(), r.Method, upstream.URL+r.URL.Path, strings.NewReader(string(body)))
		if err != nil {
			t.Errorf("build forwarded request: %v", err)
			w.WriteHeader(http.StatusBadGateway)
			return
		}
		fwdReq.Header = r.Header.Clone()

		resp, err := directClient.Do(fwdReq)
		if err != nil {
			t.Errorf("forward request to upstream: %v", err)
			w.WriteHeader(http.StatusBadGateway)
			return
		}
		defer resp.Body.Close()
		w.WriteHeader(resp.StatusCode)
	}))
	defer proxy.Close()

	t.Setenv("http_proxy", "")
	t.Setenv("https_proxy", "")
	t.Setenv("no_proxy", "")
	t.Setenv("HTTP_PROXY", proxy.URL)
	t.Setenv("HTTPS_PROXY", proxy.URL)
	t.Setenv("NO_PROXY", "localhost,127.0.0.1,10.255.255.1")

	t.Run("routes outbound callback through HTTP_PROXY", func(t *testing.T) {
		d := New(Options{
			MaxConcurrent:  2,
			AttemptTimeout: time.Second,
			MaxAttempts:    2,
			BaseBackoff:    5 * time.Millisecond,
			Logger:         quietLogger(),
		})
		defer d.CloseIdleConnections()

		res, err := d.Dispatch(context.Background(), Request{
			OrderCode:            "ord-proxy-001",
			Status:               "CONFIRMED",
			CallbackURL:          "http://callback.example.test:8090/webhook",
			CorrelationID:        "corr-proxy-001",
			EventTimestampUnixMs: 1732345678902,
		})
		if err != nil {
			t.Fatalf("Dispatch() returned unexpected error: %v", err)
		}
		if !res.Delivered || res.HTTPStatusCode != http.StatusOK || res.Attempts != 1 {
			t.Fatalf("unexpected result: %+v", res)
		}
		if proxyCalls.Load() != 1 || upstreamCalls.Load() != 1 {
			t.Fatalf("expected 1 proxy call and 1 upstream call, got proxy=%d upstream=%d", proxyCalls.Load(), upstreamCalls.Load())
		}
		mu.Lock()
		host := gotProxyHost
		payload := gotPayload
		mu.Unlock()
		if host != "callback.example.test:8090" {
			t.Errorf("proxy saw Host = %q, want callback.example.test:8090", host)
		}
		if payload.OrderCode != "ord-proxy-001" || payload.CorrelationID != "corr-proxy-001" {
			t.Errorf("unexpected forwarded payload: %+v", payload)
		}
	})

	t.Run("handles proxy 403 Forbidden SSRF rejection cleanly without retrying", func(t *testing.T) {
		beforeProxyCalls := proxyCalls.Load()
		d := New(Options{
			MaxConcurrent:  2,
			AttemptTimeout: time.Second,
			MaxAttempts:    3,
			BaseBackoff:    5 * time.Millisecond,
			Logger:         quietLogger(),
		})
		defer d.CloseIdleConnections()

		res, err := d.Dispatch(context.Background(), Request{
			OrderCode:     "ord-ssrf-403",
			Status:        "CONFIRMED",
			CallbackURL:   "http://169.254.169.254/latest/meta-data/",
			CorrelationID: "corr-ssrf-403",
		})
		if err != nil {
			t.Fatalf("expected nil transport error on proxy 403, got: %v", err)
		}
		if res.Delivered || res.HTTPStatusCode != http.StatusForbidden || res.Attempts != 1 {
			t.Fatalf("unexpected result for proxy 403: %+v", res)
		}
		if !strings.Contains(res.ErrorMessage, "403") {
			t.Errorf("ErrorMessage = %q, expected status 403 detail", res.ErrorMessage)
		}
		if proxyCalls.Load()-beforeProxyCalls != 1 || ssrfCalls.Load() != 1 {
			t.Fatalf("expected exactly 1 SSRF proxy attempt, got delta=%d ssrf=%d", proxyCalls.Load()-beforeProxyCalls, ssrfCalls.Load())
		}
	})

	t.Run("respects NO_PROXY bypass for excluded destinations", func(t *testing.T) {
		beforeProxyCalls := proxyCalls.Load()
		d := New(Options{
			MaxConcurrent:  2,
			AttemptTimeout: 50 * time.Millisecond,
			MaxAttempts:    1,
			Logger:         quietLogger(),
		})
		defer d.CloseIdleConnections()

		res, err := d.Dispatch(context.Background(), Request{
			OrderCode:   "ord-noproxy-bypass",
			Status:      "CONFIRMED",
			CallbackURL: "http://10.255.255.1:8080/callback",
		})
		if err != nil {
			t.Fatalf("expected nil error on direct timeout/dial failure, got: %v", err)
		}
		if res.Delivered {
			t.Fatalf("expected Delivered=false for unreachable direct NO_PROXY target, got %+v", res)
		}
		if proxyCalls.Load() != beforeProxyCalls {
			t.Fatalf("expected NO_PROXY to bypass HTTP_PROXY, got %d extra proxy calls", proxyCalls.Load()-beforeProxyCalls)
		}
	})
}
