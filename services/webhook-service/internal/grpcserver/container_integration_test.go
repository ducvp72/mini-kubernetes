package grpcserver

import (
	"context"
	"fmt"
	"net"
	"net/http"
	"os/exec"
	"strings"
	"testing"
	"time"

	webhookv1 "github.com/ducvp72/mini-kubernetes/services/webhook-service/gen/webhook/v1"
	"github.com/ducvp72/mini-kubernetes/services/webhook-service/internal/dispatcher"
	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"
)

func runDocker(ctx context.Context, args ...string) ([]byte, error) {
	cmd := exec.CommandContext(ctx, "docker", args...)
	cmd.WaitDelay = 5 * time.Second
	return cmd.CombinedOutput()
}

// TestSendOrderCallback_DockerEchoContainerIntegration verifies a real plaintext h2c gRPC call
// delivering an outbound HTTP POST callback to a live containerized mendhak/http-https-echo:35 receiver.
func TestSendOrderCallback_DockerEchoContainerIntegration(t *testing.T) {
	if testing.Short() {
		t.Skip("skipping Docker container-scoped integration test in -short mode")
	}

	if err := exec.Command("docker", "info").Run(); err != nil {
		t.Skipf("skipping Docker integration test: docker daemon unavailable: %v", err)
	}

	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Minute)
	defer cancel()

	// Start an ephemeral mock-webhook container bound to an OS-assigned loopback port.
	containerName := fmt.Sprintf("mini-k8s-webhook-it-%d", time.Now().UnixNano())
	runOut, err := runDocker(ctx,
		"run", "-d", "--rm",
		"--name", containerName,
		"-e", "HTTP_PORT=8090",
		"-e", "LOG_WITHOUT_NEWLINE=true",
		"-p", "127.0.0.1:0:8090",
		"mendhak/http-https-echo:35",
	)
	if err != nil {
		t.Fatalf("failed to start mendhak/http-https-echo:35 container: %v\noutput: %s", err, string(runOut))
	}
	// docker run may print image pull progress before the final container ID line.
	lines := strings.Split(strings.TrimSpace(string(runOut)), "\n")
	containerID := strings.TrimSpace(lines[len(lines)-1])

	t.Cleanup(func() {
		cleanupCtx, cleanupCancel := context.WithTimeout(context.Background(), 10*time.Second)
		defer cleanupCancel()
		_, _ = runDocker(cleanupCtx, "rm", "-f", containerID)
	})

	portOut, err := runDocker(ctx, "port", containerID, "8090/tcp")
	if err != nil {
		t.Fatalf("failed to resolve mapped port for container %s: %v\noutput: %s", containerID, err, string(portOut))
	}
	hostPort := strings.TrimSpace(strings.Split(strings.TrimSpace(string(portOut)), "\n")[0])
	baseURL := "http://" + hostPort

	waitForHTTPReady(t, ctx, baseURL+"/healthz")

	// Start a real TCP plaintext h2c gRPC server on an ephemeral loopback port.
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("listen gRPC TCP: %v", err)
	}
	defer func() { _ = ln.Close() }()

	disp := dispatcher.New(dispatcher.Options{
		MaxConcurrent:  8,
		AttemptTimeout: 3 * time.Second,
		MaxAttempts:    3,
		BaseBackoff:    50 * time.Millisecond,
		Logger:         quietLogger(),
	})
	defer disp.CloseIdleConnections()

	grpcSrv := NewGRPCServer(New(disp, quietLogger()))
	go func() { _ = grpcSrv.Serve(ln) }()
	defer grpcSrv.GracefulStop()

	conn, err := grpc.NewClient(
		ln.Addr().String(),
		grpc.WithTransportCredentials(insecure.NewCredentials()),
	)
	if err != nil {
		t.Fatalf("dial gRPC h2c server: %v", err)
	}
	defer func() { _ = conn.Close() }()

	client := webhookv1.NewWebhookServiceClient(conn)
	orderCode := fmt.Sprintf("ord-it-%d", time.Now().UnixNano())
	correlationID := "corr-docker-it-001"

	resp, err := client.SendOrderCallback(ctx, &webhookv1.SendOrderCallbackRequest{
		OrderCode:            orderCode,
		Status:               "CONFIRMED",
		CallbackUrl:          baseURL + "/callback",
		CorrelationId:        correlationID,
		EventTimestampUnixMs: time.Now().UnixMilli(),
	})
	if err != nil {
		t.Fatalf("SendOrderCallback RPC failed: %v", err)
	}

	if !resp.GetDelivered() || resp.GetHttpStatusCode() != http.StatusOK || resp.GetAttempts() != 1 || resp.GetErrorMessage() != "" {
		t.Fatalf("unexpected RPC response: %+v", resp)
	}

	// Verify the live container logs received our callback body and headers.
	logsOut, err := runDocker(ctx, "logs", containerID)
	if err != nil {
		t.Fatalf("failed to read container logs: %v", err)
	}
	logs := string(logsOut)
	for _, want := range []string{orderCode, "CONFIRMED", correlationID} {
		if !strings.Contains(logs, want) {
			t.Fatalf("expected mock-webhook container logs to contain %q, got:\n%s", want, logs)
		}
	}
}

func waitForHTTPReady(t *testing.T, ctx context.Context, url string) {
	t.Helper()

	client := &http.Client{Timeout: time.Second}
	deadline := time.Now().Add(20 * time.Second)
	for time.Now().Before(deadline) {
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, url, nil)
		if err == nil {
			resp, reqErr := client.Do(req)
			if reqErr == nil {
				_ = resp.Body.Close()
				if resp.StatusCode == http.StatusOK {
					return
				}
			}
		}
		select {
		case <-ctx.Done():
			t.Fatalf("context ended while waiting for %s: %v", url, ctx.Err())
		case <-time.After(200 * time.Millisecond):
		}
	}
	t.Fatalf("timed out waiting for container HTTP endpoint %s", url)
}
