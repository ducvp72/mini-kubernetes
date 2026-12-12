package config

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func serviceRootDir(t *testing.T) string {
	t.Helper()
	wd, err := os.Getwd()
	if err != nil {
		t.Fatalf("getwd: %v", err)
	}
	return filepath.Clean(filepath.Join(wd, "..", ".."))
}

func TestLoadFromFile_EnvironmentConfigs(t *testing.T) {
	t.Parallel()

	root := serviceRootDir(t)
	cases := []struct {
		name               string
		relPath            string
		wantGRPCPort       int
		wantHealthPort     int
		wantMaxConcurrent  int
		wantTimeout        time.Duration
		wantMaxAttempts    int
		wantBaseBackoff    time.Duration
		wantShutdown       time.Duration
	}{
		{
			name:              "sample-config",
			relPath:           filepath.Join("config", "sample-config", "config.yml"),
			wantGRPCPort:      5002,
			wantHealthPort:    8082,
			wantMaxConcurrent: 64,
			wantTimeout:       3000 * time.Millisecond,
			wantMaxAttempts:   3,
			wantBaseBackoff:   100 * time.Millisecond,
			wantShutdown:      10000 * time.Millisecond,
		},
		{
			name:              "local",
			relPath:           filepath.Join("config", "local", "config.yml"),
			wantGRPCPort:      5002,
			wantHealthPort:    8082,
			wantMaxConcurrent: 64,
			wantTimeout:       3000 * time.Millisecond,
			wantMaxAttempts:   3,
			wantBaseBackoff:   100 * time.Millisecond,
			wantShutdown:      10000 * time.Millisecond,
		},
		{
			name:              "staging",
			relPath:           filepath.Join("config", "staging", "config.yml"),
			wantGRPCPort:      5002,
			wantHealthPort:    8082,
			wantMaxConcurrent: 128,
			wantTimeout:       3000 * time.Millisecond,
			wantMaxAttempts:   3,
			wantBaseBackoff:   150 * time.Millisecond,
			wantShutdown:      15000 * time.Millisecond,
		},
		{
			name:              "production",
			relPath:           filepath.Join("config", "production", "config.yml"),
			wantGRPCPort:      5002,
			wantHealthPort:    8082,
			wantMaxConcurrent: 256,
			wantTimeout:       3000 * time.Millisecond,
			wantMaxAttempts:   4,
			wantBaseBackoff:   200 * time.Millisecond,
			wantShutdown:      20000 * time.Millisecond,
		},
	}

	for _, tc := range cases {
		tc := tc
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			cfg, err := LoadFromFile(filepath.Join(root, tc.relPath))
			if err != nil {
				t.Fatalf("LoadFromFile(%s) failed: %v", tc.relPath, err)
			}
			if cfg.GRPCPort != tc.wantGRPCPort || cfg.HealthPort != tc.wantHealthPort {
				t.Errorf("ports = (%d, %d), want (%d, %d)", cfg.GRPCPort, cfg.HealthPort, tc.wantGRPCPort, tc.wantHealthPort)
			}
			if cfg.MaxConcurrentCallbacks != tc.wantMaxConcurrent {
				t.Errorf("MaxConcurrentCallbacks = %d, want %d", cfg.MaxConcurrentCallbacks, tc.wantMaxConcurrent)
			}
			if cfg.CallbackTimeout != tc.wantTimeout {
				t.Errorf("CallbackTimeout = %v, want %v", cfg.CallbackTimeout, tc.wantTimeout)
			}
			if cfg.CallbackMaxAttempts != tc.wantMaxAttempts {
				t.Errorf("CallbackMaxAttempts = %d, want %d", cfg.CallbackMaxAttempts, tc.wantMaxAttempts)
			}
			if cfg.CallbackBaseBackoff != tc.wantBaseBackoff {
				t.Errorf("CallbackBaseBackoff = %v, want %v", cfg.CallbackBaseBackoff, tc.wantBaseBackoff)
			}
			if cfg.ShutdownTimeout != tc.wantShutdown {
				t.Errorf("ShutdownTimeout = %v, want %v", cfg.ShutdownTimeout, tc.wantShutdown)
			}
			if cfg.GRPCAddr() != ":5002" || cfg.HealthAddr() != ":8082" || cfg.HealthcheckURL() != "http://127.0.0.1:8082/healthz" {
				t.Errorf("unexpected address helpers: grpc=%q health=%q url=%q", cfg.GRPCAddr(), cfg.HealthAddr(), cfg.HealthcheckURL())
			}
		})
	}
}

func TestResolvePath(t *testing.T) {
	t.Parallel()

	if _, err := ResolvePath(nil); err == nil {
		t.Fatal("expected error for nil getenv")
	}

	cases := []struct {
		name    string
		env     map[string]string
		want    string
		wantErr bool
	}{
		{
			name: "default APP_ENV resolves to local",
			env:  map[string]string{},
			want: filepath.Join("config", "local", "config.yml"),
		},
		{
			name: "APP_ENV normalized lowercase and trimmed",
			env:  map[string]string{"APP_ENV": "  Production "},
			want: filepath.Join("config", "production", "config.yml"),
		},
		{
			name: "CONFIG_PATH overrides APP_ENV",
			env:  map[string]string{"CONFIG_PATH": "/etc/webhook/config.yml", "APP_ENV": "invalid"},
			want: "/etc/webhook/config.yml",
		},
		{
			name:    "unsupported APP_ENV fails",
			env:     map[string]string{"APP_ENV": "qa"},
			wantErr: true,
		},
	}

	for _, tc := range cases {
		tc := tc
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			got, err := ResolvePath(func(k string) string { return tc.env[k] })
			if tc.wantErr {
				if err == nil {
					t.Fatalf("expected error, got path %q", got)
				}
				return
			}
			if err != nil {
				t.Fatalf("unexpected error: %v", err)
			}
			if got != tc.want {
				t.Errorf("ResolvePath() = %q, want %q", got, tc.want)
			}
		})
	}
}

func TestLoadFromFileWithEnv_Overrides(t *testing.T) {
	t.Parallel()

	localPath := filepath.Join(serviceRootDir(t), "config", "local", "config.yml")
	env := map[string]string{
		"GRPC_PORT":                " 6002 ",
		"HEALTH_PORT":              "9082",
		"MAX_CONCURRENT_CALLBACKS": "128",
		"CALLBACK_TIMEOUT_MS":      "4500",
		"CALLBACK_MAX_ATTEMPTS":    "5",
		"CALLBACK_BASE_BACKOFF_MS": "250",
		"SHUTDOWN_TIMEOUT_MS":      "15000",
	}

	cfg, err := LoadFromFileWithEnv(localPath, func(k string) string { return env[k] })
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}

	if cfg.GRPCPort != 6002 || cfg.HealthPort != 9082 {
		t.Errorf("ports = (%d, %d), want (6002, 9082)", cfg.GRPCPort, cfg.HealthPort)
	}
	if cfg.MaxConcurrentCallbacks != 128 {
		t.Errorf("MaxConcurrentCallbacks = %d, want 128", cfg.MaxConcurrentCallbacks)
	}
	if cfg.CallbackTimeout != 4500*time.Millisecond {
		t.Errorf("CallbackTimeout = %v, want 4.5s", cfg.CallbackTimeout)
	}
	if cfg.CallbackMaxAttempts != 5 {
		t.Errorf("CallbackMaxAttempts = %d, want 5", cfg.CallbackMaxAttempts)
	}
	if cfg.CallbackBaseBackoff != 250*time.Millisecond {
		t.Errorf("CallbackBaseBackoff = %v, want 250ms", cfg.CallbackBaseBackoff)
	}
	if cfg.ShutdownTimeout != 15*time.Second {
		t.Errorf("ShutdownTimeout = %v, want 15s", cfg.ShutdownTimeout)
	}
}

func TestLoadFromFile_ErrorCases(t *testing.T) {
	t.Parallel()

	dir := t.TempDir()

	writeFile := func(name, content string) string {
		t.Helper()
		p := filepath.Join(dir, name)
		if err := os.WriteFile(p, []byte(content), 0o600); err != nil {
			t.Fatalf("write %s: %v", name, err)
		}
		return p
	}

	cases := []struct {
		name        string
		path        string
		wantContain string
	}{
		{
			name:        "missing file",
			path:        filepath.Join(dir, "does-not-exist.yml"),
			wantContain: "read config file",
		},
		{
			name:        "empty file",
			path:        writeFile("empty.yml", "# only comments\n"),
			wantContain: "file is empty",
		},
		{
			name:        "malformed yaml",
			path:        writeFile("malformed.yml", "grpc_port: [unclosed\n"),
			wantContain: "parse config file",
		},
		{
			name: "unknown yaml key rejected by KnownFields",
			path: writeFile("unknown-key.yml", `
grpc_port: 5002
health_port: 8082
max_concurrent_callbacks: 64
callback_timeout_ms: 3000
callback_max_attempts: 3
callback_base_backoff_ms: 100
shutdown_timeout_ms: 10000
unknown_typo_field: 123
`),
			wantContain: "unknown_typo_field",
		},
		{
			name: "incomplete config reports missing fields",
			path: writeFile("incomplete.yml", `
grpc_port: 5002
health_port: 8082
`),
			wantContain: "max_concurrent_callbacks",
		},
		{
			name: "duplicate ports fail validation",
			path: writeFile("dup-ports.yml", `
grpc_port: 8082
health_port: 8082
max_concurrent_callbacks: 64
callback_timeout_ms: 3000
callback_max_attempts: 3
callback_base_backoff_ms: 100
shutdown_timeout_ms: 10000
`),
			wantContain: "must be distinct",
		},
		{
			name: "out of range bounds fail validation",
			path: writeFile("out-of-range.yml", `
grpc_port: 70000
health_port: 8082
max_concurrent_callbacks: 0
callback_timeout_ms: 0
callback_max_attempts: 25
callback_base_backoff_ms: -10
shutdown_timeout_ms: 999999
`),
			wantContain: "validation failed",
		},
	}

	for _, tc := range cases {
		tc := tc
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			_, err := LoadFromFile(tc.path)
			if err == nil {
				t.Fatalf("expected error for %s, got nil", tc.name)
			}
			if !strings.Contains(err.Error(), tc.wantContain) {
				t.Errorf("error %q does not contain %q", err.Error(), tc.wantContain)
			}
		})
	}
}

func TestLoadFromFileWithEnv_InvalidEnvOverride(t *testing.T) {
	t.Parallel()

	localPath := filepath.Join(serviceRootDir(t), "config", "local", "config.yml")
	_, err := LoadFromFileWithEnv(localPath, func(k string) string {
		if k == "GRPC_PORT" {
			return "not-an-int"
		}
		return ""
	})
	if err == nil || !strings.Contains(err.Error(), "GRPC_PORT") {
		t.Fatalf("expected GRPC_PORT parse error, got: %v", err)
	}
}

func TestLoad_UsesProcessEnvAndAppEnv(t *testing.T) {
	root := serviceRootDir(t)
	origWD, err := os.Getwd()
	if err != nil {
		t.Fatalf("getwd: %v", err)
	}
	if err := os.Chdir(root); err != nil {
		t.Fatalf("chdir %s: %v", root, err)
	}
	t.Cleanup(func() {
		_ = os.Chdir(origWD)
	})

	t.Setenv("CONFIG_PATH", "")
	t.Setenv("APP_ENV", "staging")
	t.Setenv("GRPC_PORT", "5102")
	t.Setenv("HEALTH_PORT", "8182")

	cfg, err := Load()
	if err != nil {
		t.Fatalf("Load() failed: %v", err)
	}
	if cfg.GRPCPort != 5102 || cfg.HealthPort != 8182 || cfg.MaxConcurrentCallbacks != 128 {
		t.Fatalf("unexpected config loaded from staging + env override: %+v", cfg)
	}
}
