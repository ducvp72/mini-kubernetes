package config

import (
	"bytes"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"

	"gopkg.in/yaml.v3"
)

const (
	DefaultEnv = "local"

	minPort                  = 1
	maxPort                  = 65535
	minMaxConcurrent         = 1
	maxMaxConcurrent         = 10000
	minCallbackTimeoutMs     = 1
	maxCallbackTimeoutMs     = 60000
	minCallbackMaxAttempts   = 1
	maxCallbackMaxAttempts   = 10
	minCallbackBaseBackoffMs = 1
	maxCallbackBaseBackoffMs = 30000
	minShutdownTimeoutMs     = 1
	maxShutdownTimeoutMs     = 60000
)

// Config holds validated runtime settings for webhook-service loaded from YAML
// configuration with optional environment-variable overrides.
type Config struct {
	GRPCPort               int
	HealthPort             int
	MaxConcurrentCallbacks int
	CallbackTimeout        time.Duration
	CallbackMaxAttempts    int
	CallbackBaseBackoff    time.Duration
	ShutdownTimeout        time.Duration
	SwaggerEnabled         bool
}

type rawConfig struct {
	GRPCPort               *int  `yaml:"grpc_port"`
	HealthPort             *int  `yaml:"health_port"`
	MaxConcurrentCallbacks *int  `yaml:"max_concurrent_callbacks"`
	CallbackTimeoutMs      *int  `yaml:"callback_timeout_ms"`
	CallbackMaxAttempts    *int  `yaml:"callback_max_attempts"`
	CallbackBaseBackoffMs  *int  `yaml:"callback_base_backoff_ms"`
	ShutdownTimeoutMs      *int  `yaml:"shutdown_timeout_ms"`
	SwaggerEnabled         *bool `yaml:"swagger_enabled"`
}

// ResolvePath determines the YAML configuration file path using the precedence:
//  1. CONFIG_PATH (if non-empty, e.g., Kubernetes ConfigMap mount)
//  2. APP_ENV (normalized lowercase, defaulting to "local") -> config/<env>/config.yml
func ResolvePath(getenv func(string) string) (string, error) {
	if getenv == nil {
		return "", fmt.Errorf("getenv function must not be nil")
	}

	if explicitPath := strings.TrimSpace(getenv("CONFIG_PATH")); explicitPath != "" {
		return explicitPath, nil
	}

	env := strings.ToLower(strings.TrimSpace(getenv("APP_ENV")))
	if env == "" {
		env = DefaultEnv
	}

	switch env {
	case "local", "staging", "production":
		return filepath.Join("config", env, "config.yml"), nil
	default:
		return "", fmt.Errorf("unsupported APP_ENV %q: must be one of local, staging, production", env)
	}
}

// Load resolves the configuration file from process environment variables,
// loads and merges env overrides, and validates all fields.
func Load() (Config, error) {
	return LoadFrom(os.Getenv)
}

// LoadFrom resolves the configuration file using getenv, loads YAML, applies
// environment-variable overrides, and validates all fields.
func LoadFrom(getenv func(string) string) (Config, error) {
	path, err := ResolvePath(getenv)
	if err != nil {
		return Config{}, err
	}
	return LoadFromFileWithEnv(path, getenv)
}

// LoadFromFile loads and validates configuration strictly from the given YAML file
// without applying environment-variable overrides.
func LoadFromFile(path string) (Config, error) {
	return LoadFromFileWithEnv(path, nil)
}

// LoadFromFileWithEnv loads configuration from a YAML file with strict key checking,
// applies non-empty environment-variable overrides (when getenv is non-nil), and
// validates the resulting configuration.
func LoadFromFileWithEnv(path string, getenv func(string) string) (Config, error) {
	if strings.TrimSpace(path) == "" {
		return Config{}, fmt.Errorf("config path must not be empty")
	}

	data, err := os.ReadFile(path)
	if err != nil {
		return Config{}, fmt.Errorf("read config file %q: %w", path, err)
	}

	var raw rawConfig
	dec := yaml.NewDecoder(bytes.NewReader(data))
	dec.KnownFields(true)
	if err := dec.Decode(&raw); err != nil {
		if errors.Is(err, io.EOF) {
			return Config{}, fmt.Errorf("parse config file %q: file is empty", path)
		}
		return Config{}, fmt.Errorf("parse config file %q: %w", path, err)
	}

	cfg := Config{
		GRPCPort:               derefInt(raw.GRPCPort),
		HealthPort:             derefInt(raw.HealthPort),
		MaxConcurrentCallbacks: derefInt(raw.MaxConcurrentCallbacks),
		CallbackTimeout:        time.Duration(derefInt(raw.CallbackTimeoutMs)) * time.Millisecond,
		CallbackMaxAttempts:    derefInt(raw.CallbackMaxAttempts),
		CallbackBaseBackoff:    time.Duration(derefInt(raw.CallbackBaseBackoffMs)) * time.Millisecond,
		ShutdownTimeout:        time.Duration(derefInt(raw.ShutdownTimeoutMs)) * time.Millisecond,
		SwaggerEnabled:         derefBoolDefault(raw.SwaggerEnabled, true),
	}

	var errs []error
	if getenv != nil {
		if err := applyEnvInt(getenv, "GRPC_PORT", &cfg.GRPCPort); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvInt(getenv, "HEALTH_PORT", &cfg.HealthPort); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvInt(getenv, "MAX_CONCURRENT_CALLBACKS", &cfg.MaxConcurrentCallbacks); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvDurationMs(getenv, "CALLBACK_TIMEOUT_MS", &cfg.CallbackTimeout); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvInt(getenv, "CALLBACK_MAX_ATTEMPTS", &cfg.CallbackMaxAttempts); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvDurationMs(getenv, "CALLBACK_BASE_BACKOFF_MS", &cfg.CallbackBaseBackoff); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvDurationMs(getenv, "SHUTDOWN_TIMEOUT_MS", &cfg.ShutdownTimeout); err != nil {
			errs = append(errs, err)
		}
		if err := applyEnvBool(getenv, "SWAGGER_ENABLED", &cfg.SwaggerEnabled); err != nil {
			errs = append(errs, err)
		}
	}

	if err := cfg.Validate(); err != nil {
		errs = append(errs, err)
	}

	if len(errs) > 0 {
		return Config{}, fmt.Errorf("config %q validation failed: %w", path, errors.Join(errs...))
	}

	return cfg, nil
}

// Validate checks all required fields and bounds, returning an aggregated error
// listing every violation.
func (c Config) Validate() error {
	var errs []error

	if c.GRPCPort < minPort || c.GRPCPort > maxPort {
		errs = append(errs, fmt.Errorf("grpc_port (%d) must be between %d and %d", c.GRPCPort, minPort, maxPort))
	}
	if c.HealthPort < minPort || c.HealthPort > maxPort {
		errs = append(errs, fmt.Errorf("health_port (%d) must be between %d and %d", c.HealthPort, minPort, maxPort))
	}
	if c.GRPCPort >= minPort && c.GRPCPort <= maxPort && c.HealthPort >= minPort && c.HealthPort <= maxPort && c.GRPCPort == c.HealthPort {
		errs = append(errs, fmt.Errorf("grpc_port (%d) and health_port (%d) must be distinct", c.GRPCPort, c.HealthPort))
	}
	if c.MaxConcurrentCallbacks < minMaxConcurrent || c.MaxConcurrentCallbacks > maxMaxConcurrent {
		errs = append(errs, fmt.Errorf("max_concurrent_callbacks (%d) must be between %d and %d", c.MaxConcurrentCallbacks, minMaxConcurrent, maxMaxConcurrent))
	}
	if err := validateDurationMs("callback_timeout_ms", c.CallbackTimeout, minCallbackTimeoutMs, maxCallbackTimeoutMs); err != nil {
		errs = append(errs, err)
	}
	if c.CallbackMaxAttempts < minCallbackMaxAttempts || c.CallbackMaxAttempts > maxCallbackMaxAttempts {
		errs = append(errs, fmt.Errorf("callback_max_attempts (%d) must be between %d and %d", c.CallbackMaxAttempts, minCallbackMaxAttempts, maxCallbackMaxAttempts))
	}
	if err := validateDurationMs("callback_base_backoff_ms", c.CallbackBaseBackoff, minCallbackBaseBackoffMs, maxCallbackBaseBackoffMs); err != nil {
		errs = append(errs, err)
	}
	if err := validateDurationMs("shutdown_timeout_ms", c.ShutdownTimeout, minShutdownTimeoutMs, maxShutdownTimeoutMs); err != nil {
		errs = append(errs, err)
	}

	if len(errs) > 0 {
		return errors.Join(errs...)
	}
	return nil
}

// GRPCAddr returns the TCP listen address for the plaintext h2c gRPC server.
func (c Config) GRPCAddr() string {
	return fmt.Sprintf(":%d", c.GRPCPort)
}

// HealthAddr returns the TCP listen address for the HTTP health probe server.
func (c Config) HealthAddr() string {
	return fmt.Sprintf(":%d", c.HealthPort)
}

// HealthcheckURL returns the loopback liveness URL used by the --healthcheck CLI flag.
func (c Config) HealthcheckURL() string {
	return fmt.Sprintf("http://127.0.0.1:%d/healthz", c.HealthPort)
}

func derefInt(v *int) int {
	if v == nil {
		return 0
	}
	return *v
}

func derefBoolDefault(v *bool, defaultVal bool) bool {
	if v == nil {
		return defaultVal
	}
	return *v
}

func applyEnvBool(getenv func(string) string, key string, dst *bool) error {
	raw := strings.TrimSpace(getenv(key))
	if raw == "" {
		return nil
	}
	val, err := strconv.ParseBool(raw)
	if err != nil {
		return fmt.Errorf("invalid %s=%q: must be a boolean: %w", key, raw, err)
	}
	*dst = val
	return nil
}

func applyEnvInt(getenv func(string) string, key string, dst *int) error {
	raw := strings.TrimSpace(getenv(key))
	if raw == "" {
		return nil
	}
	val, err := strconv.Atoi(raw)
	if err != nil {
		return fmt.Errorf("invalid %s=%q: must be an integer: %w", key, raw, err)
	}
	*dst = val
	return nil
}

func applyEnvDurationMs(getenv func(string) string, key string, dst *time.Duration) error {
	raw := strings.TrimSpace(getenv(key))
	if raw == "" {
		return nil
	}
	val, err := strconv.Atoi(raw)
	if err != nil {
		return fmt.Errorf("invalid %s=%q: must be an integer: %w", key, raw, err)
	}
	*dst = time.Duration(val) * time.Millisecond
	return nil
}

func validateDurationMs(name string, d time.Duration, minMs, maxMs int) error {
	minDur := time.Duration(minMs) * time.Millisecond
	maxDur := time.Duration(maxMs) * time.Millisecond
	if d < minDur || d > maxDur {
		return fmt.Errorf("%s (%dms) must be between %d and %d", name, d.Milliseconds(), minMs, maxMs)
	}
	return nil
}
