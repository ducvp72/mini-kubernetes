#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
IMAGE_TAG="${SQUID_VALIDATE_IMAGE:-mini-k8s-squid-validate:local}"

echo "[1/3] Building Squid proxy image (${IMAGE_TAG})..."
docker build -t "${IMAGE_TAG}" "${SCRIPT_DIR}"

echo "[2/3] Validating /etc/squid/squid.local.conf..."
docker run --rm "${IMAGE_TAG}" squid -k parse -f /etc/squid/squid.local.conf

echo "[3/3] Validating /etc/squid/squid.k8s.conf..."
docker run --rm "${IMAGE_TAG}" squid -k parse -f /etc/squid/squid.k8s.conf

echo "Squid configs validated successfully."
