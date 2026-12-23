# SharpAI Deployment Guide

Complete guide for deploying, configuring, and testing SharpAI across all platforms.

---

## Table of Contents

1. [Quick Start](#quick-start)
2. [System Requirements](#system-requirements)
3. [Installation](#installation)
   - [Docker (Recommended)](#docker-recommended)
   - [Docker Compose](#docker-compose)
   - [Windows](#windows)
   - [macOS](#macos)
   - [Linux/Ubuntu](#linuxubuntu)
4. [Configuration](#configuration)
5. [Using SharpAI](#using-sharpai)
6. [Testing & Verification](#testing--verification)
7. [Troubleshooting](#troubleshooting)
8. [Production Deployment](#production-deployment)

---

## Quick Start

**Fastest way to get running:**

```bash
# CPU mode
docker run -d -p 8000:8000 --name sharpai jchristn77/sharpai:v5.0.0

# GPU mode (NVIDIA GPU required)
docker run -d --gpus all -p 8000:8000 --name sharpai jchristn77/sharpai:v5.0.0

# Verify
curl http://localhost:8000/health
```

**That's it!** Skip to [Using SharpAI](#using-sharpai).

---

## System Requirements

### Hardware

**Minimum:**
- CPU: x86_64 (64-bit) or ARM64. 32-bit x86 and 32-bit ARM are not supported.
- RAM: Minimum 8GB of RAM recommended, have enough RAM for running models if using CPU
- Disk: 20GB+ of disk space recommended, have enough capacity for downloaded models

**For GPU Acceleration (Optional):**

*NVIDIA CUDA (Windows/Linux):*
- NVIDIA GPU with Compute Capability 6.0+ (Pascal or newer)
- 8GB+ VRAM (16GB+ for larger models)
- NVIDIA proprietary drivers
- CUDA 12.9 runtime and cuBLAS (bare-metal only), and a driver that supports CUDA 12.9 (R575 or newer)
- NVIDIA Container Toolkit (Docker only)

*Apple Metal (macOS Apple Silicon):*
- Apple M1, M2, M3, or M4 chip
- macOS 15 (Sequoia) or later (LLamaSharp 1.1.2 native libraries)
- Bare-metal installation only (Docker containers run Linux and cannot access Metal)

**Note:** AMD (ROCm), Intel (SYCL), and Vulkan GPU backends are not supported. See the
[compatibility matrix](COMPATIBILITY.md) for every OS, architecture, and accelerator combination.

### Software

- **.NET 10 SDK** to build from source. The library, server, and `sharpai` tool target `net10.0`
  only, as does the C# SDK; `SharpAI.Client` and the TUI also build for `net8.0`, using the .NET 8
  targeting packs (restored automatically).
- **.NET 10 Runtime** to run the server or `sharpai`. The `SharpAI` NuGet library requires
  `net10.0` applications; .NET 8 applications can use `SharpAI.Sdk` 4.1.1 against a 5.0.0 server.
- The Docker image already contains the .NET 10 ASP.NET Core runtime; nothing else is needed there.
- **Docker** (for container deployments)
- **Git** (for building from source)
- **HuggingFace API Key** (required for downloading models)
  - Get free key: https://huggingface.co/settings/tokens

### Supported Platforms

| Platform | CPU | GPU |
|----------|-----|-----|
| Windows x64 | ✅ | ✅ NVIDIA CUDA 12 |
| Windows ARM64 | ✅ | ❌ |
| Linux x64 (glibc) | ✅ | ✅ NVIDIA CUDA 12 |
| Linux ARM64 (glibc) | ✅ | ❌ |
| Linux x64 (musl, e.g. Alpine) | ✅ | ❌ |
| macOS Apple Silicon (ARM64) | ✅ | ✅ Metal |
| macOS Intel (x64) | ✅ | ❌ |
| Docker `linux/amd64` | ✅ | ✅ NVIDIA CUDA 12 (with NVIDIA Container Toolkit) |
| Docker `linux/arm64` (incl. Apple Silicon hosts) | ✅ | ❌ (Metal requires bare-metal macOS) |
| Any 32-bit OS or process (x86, ARM) | ❌ | ❌ |

See [COMPATIBILITY.md](COMPATIBILITY.md) for the full matrix, backend auto-selection rules, and
known limitations.

---

## Installation

### Docker (Recommended)

**Why Docker?**
- No platform-specific dependencies
- Automatic backend detection (CPU/GPU)
- Clean, isolated environment
- Easy updates

**Prerequisites:** Docker installed
- Windows/Mac: [Docker Desktop](https://www.docker.com/products/docker-desktop)
- Linux: `sudo apt install docker.io`

**CPU Mode:**
```bash
docker run -d -p 8000:8000 --name sharpai jchristn77/sharpai:v5.0.0
```

**Force CPU Mode (even with GPU available):**
```bash
docker run -d -e SHARPAI_FORCE_BACKEND=cpu -p 8000:8000 --name sharpai jchristn77/sharpai:v5.0.0
```

**GPU Mode:**
```bash
docker run -d --gpus all \
  -e SHARPAI_FORCE_BACKEND=cuda \
  -e SHARPAI_REQUIRE_BACKEND=true \
  -p 8000:8000 \
  --name sharpai \
  jchristn77/sharpai:v5.0.0
```

**With persistent storage:**
```bash
touch sharpai.db
docker run -d \
  -p 8000:8000 \
  -v $(pwd)/sharpai.json:/app/sharpai.json \
  --mount type=bind,source="$(pwd)/sharpai.db",target=/app/sharpai.db \
  -v $(pwd)/logs:/app/logs \
  -v $(pwd)/models:/app/models \
  --name sharpai \
  jchristn77/sharpai:v5.0.0
```

The image includes a Docker-safe `/app/sharpai.json` default, so a config mount is optional for quick smoke tests. Mount `sharpai.json`, `sharpai.db`, `logs`, and `models` for persistent deployments.

### Docker Compose

The current server/dashboard image tag is `v5.0.0`. From the repository's `docker/` directory,
run `./update.sh` to initialize a missing SQLite file and update/start the bundled stack.
If starting Compose manually for the first time, run `touch sharpai.db` before `docker compose up -d`.
The database source must be a file, never a directory. The database bind mount refuses to create
missing host paths so Docker cannot silently create a directory called `sharpai.db`.

A UI container stuck in `Created` is often waiting for `sharpai` to become healthy. Check
`docker logs sharpai` and `docker inspect sharpai --format '{{json .State.Health}}'`.
If logs show SQLite error 14 and `sharpai.db` is an empty directory, stop `sharpai`, remove only
that empty directory with `rmdir sharpai.db`, create the file with `touch sharpai.db`, and run
`docker compose up -d --force-recreate sharpai sharpai-ui`. Preserve any existing database contents.

`SchemaVersion` identifies the settings schema and remains `2.0.0`; it is independent of the
`v5.0.0` application/image release.


Create `docker-compose.yml`:

**CPU Mode:**
```yaml
services:
  sharpai:
    image: jchristn77/sharpai:v5.0.0
    ports:
      - "8000:8000"
    volumes:
      - ./sharpai.json:/app/sharpai.json
      - type: bind
        source: ./sharpai.db
        target: /app/sharpai.db
        bind:
          create_host_path: false
      - ./logs:/app/logs
      - ./models:/app/models
    environment:
      DOTNET_GC_SERVER: "1"
      SHARPAI_FORCE_BACKEND: "cpu"
      SHARPAI_CPU_VARIANT: "auto"
      SHARPAI_REQUIRE_BACKEND: "true"
      SHARPAI_ENABLE_NATIVE_LOGGING: "false"
      SHARPAI_NUM_THREADS: "0"
      SHARPAI_BATCH_THREADS: "0"
      SHARPAI_GPU_LAYERS: "auto"
      SHARPAI_MAIN_GPU: "0"
      SHARPAI_CONTEXT_SIZE: "0"
      SHARPAI_BATCH_SIZE: "0"
      SHARPAI_UBATCH_SIZE: "0"
      SHARPAI_USE_MMAP: "true"
      SHARPAI_USE_MLOCK: "false"
      SHARPAI_FLASH_ATTENTION: "false"
    healthcheck:
      test: ["CMD-SHELL", "curl --fail http://localhost:8000/ready || exit 1"]
      interval: 30s
      timeout: 10s
      retries: 5
      start_period: 30s
    restart: unless-stopped
```

**GPU Mode:**
```yaml
services:
  sharpai:
    image: jchristn77/sharpai:v5.0.0
    ports:
      - "8000:8000"
    volumes:
      - ./sharpai.json:/app/sharpai.json
      - type: bind
        source: ./sharpai.db
        target: /app/sharpai.db
        bind:
          create_host_path: false
      - ./logs:/app/logs
      - ./models:/app/models
    environment:
      DOTNET_GC_SERVER: "1"
      SHARPAI_FORCE_BACKEND: "cuda"
      SHARPAI_CPU_VARIANT: "auto"
      SHARPAI_REQUIRE_BACKEND: "true"
      SHARPAI_ENABLE_NATIVE_LOGGING: "false"
      SHARPAI_NUM_THREADS: "0"
      SHARPAI_BATCH_THREADS: "0"
      SHARPAI_GPU_LAYERS: "auto"
      SHARPAI_MAIN_GPU: "0"
      SHARPAI_CONTEXT_SIZE: "0"
      SHARPAI_BATCH_SIZE: "0"
      SHARPAI_UBATCH_SIZE: "0"
      SHARPAI_USE_MMAP: "true"
      SHARPAI_USE_MLOCK: "false"
      SHARPAI_FLASH_ATTENTION: "false"
      NVIDIA_VISIBLE_DEVICES: "all"
      NVIDIA_DRIVER_CAPABILITIES: "compute,utility"
    healthcheck:
      test: ["CMD-SHELL", "curl --fail http://localhost:8000/ready || exit 1"]
      interval: 30s
      timeout: 10s
      retries: 5
      start_period: 30s
    restart: unless-stopped
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: all
              capabilities: [gpu]
```

**Start:**
```bash
docker-compose up -d
```

**View logs:**
```bash
docker-compose logs -f
```

**Stop:**
```bash
docker-compose down
```

### Windows

1. **Install .NET 10 SDK**
   ```powershell
   # Download: https://dotnet.microsoft.com/download/dotnet/10.0
   # Or use winget:
   winget install Microsoft.DotNet.SDK.10
   ```

2. **Clone and build**
   ```powershell
   git clone https://github.com/jchristn/sharpai.git
   cd sharpai\src
   dotnet build SharpAI.sln
   ```

3. **Configure HuggingFace API key**
   ```powershell
   cd SharpAI.Server
   @"
   {
     "HuggingFace": {
       "ApiKey": "hf_YOUR_API_KEY_HERE"
     }
   }
   "@ | Out-File -FilePath "sharpai.json" -Encoding UTF8
   ```

4. **Run**
   ```powershell
   cd bin\Debug\net10.0
   .\start-windows.bat
   ```

**Startup script automatically:**
- Detects CPU/GPU
- Loads correct native libraries
- Configures backend

**GPU Support on Windows:**
- Requires NVIDIA GPU with latest drivers
- Install CUDA Toolkit 12.x from: https://developer.nvidia.com/cuda-downloads
- Server auto-detects GPU

### macOS

**Prerequisites:**

1. **Xcode Command Line Tools**
   ```bash
   xcode-select --install
   ```

2. **Install .NET 10 SDK (ARM64 for Apple Silicon)**
   - Download: https://dotnet.microsoft.com/download/dotnet/10.0
   - Choose: **macOS ARM64 Installer** (M1/M2/M3/M4); an x64 SDK runs under Rosetta 2 and is CPU-only
   - Or: `brew install dotnet`

   **Verify ARM64:**
   ```bash
   dotnet --info | grep RID
   # Should show: osx-arm64
   ```

**Installation:**

1. **Clone and build**
   ```bash
   git clone https://github.com/jchristn/sharpai.git
   cd sharpai/src
   dotnet build SharpAI.sln
   ```

2. **Configure HuggingFace API key**
   ```bash
   cd SharpAI.Server
   cat > sharpai.json << 'EOF'
   {
     "HuggingFace": {
       "ApiKey": "hf_YOUR_API_KEY_HERE"
     }
   }
   EOF
   ```

3. **Run**
   ```bash
   cd bin/Debug/net10.0
   chmod +x start-mac.sh
   ./start-mac.sh
   ```

**The startup script automatically:**
- Detects architecture (Intel/Apple Silicon)
- Validates dependencies exist
- Fixes library path references (macOS-specific issue)
- Starts the server

**Apple Silicon Note:**
- Metal GPU acceleration is auto-detected on bare-metal macOS
- Force Metal: `"Runtime": {"ForceBackend": "metal"}` or `SHARPAI_FORCE_BACKEND=metal`
- Docker on Apple Silicon runs Linux containers — Metal is not available, CPU is used instead

**Troubleshooting macOS:**

If you get library loading errors:

1. **Run diagnostics:**
   ```bash
   ./diagnose-mac.sh
   ```

2. **Fix dependencies:**
   ```bash
   ./fix-mac-dependencies.sh
   ```

3. **Restart server:**
   ```bash
   ./start-mac.sh
   ```

### Linux/Ubuntu

**Prerequisites:**

1. **System updates**
   ```bash
   sudo apt update && sudo apt upgrade -y
   ```

2. **Install .NET 10 SDK**
   ```bash
   wget https://packages.microsoft.com/config/ubuntu/$(lsb_release -rs)/packages-microsoft-prod.deb -O packages-microsoft-prod.deb
   sudo dpkg -i packages-microsoft-prod.deb
   rm packages-microsoft-prod.deb

   sudo apt update
   sudo apt install -y dotnet-sdk-10.0
   ```

3. **Install build essentials**
   ```bash
   sudo apt install -y build-essential libgomp1
   ```

4. **GPU Support (Optional, x64 only)**

   CUDA binaries are published for Linux x64 only; Linux ARM64 (including Jetson and Grace) runs on CPU.

   **NVIDIA Drivers:**
   ```bash
   # Check for GPU
   lspci | grep -i nvidia

   # Install drivers
   sudo apt install -y nvidia-driver-535
   sudo reboot

   # Verify
   nvidia-smi
   ```

   **CUDA Toolkit:**
   ```bash
   # Install CUDA 12.x
   wget https://developer.download.nvidia.com/compute/cuda/repos/ubuntu2204/x86_64/cuda-keyring_1.1-1_all.deb
   sudo dpkg -i cuda-keyring_1.1-1_all.deb
   sudo apt update
   sudo apt install -y cuda-toolkit-12-4
   ```

**Installation:**

1. **Clone and build**
   ```bash
   git clone https://github.com/jchristn/sharpai.git
   cd sharpai/src
   dotnet build SharpAI.sln
   ```

2. **Configure HuggingFace API key**
   ```bash
   cd SharpAI.Server
   cat > sharpai.json << 'EOF'
   {
     "HuggingFace": {
       "ApiKey": "hf_YOUR_API_KEY_HERE"
     }
   }
   EOF
   ```

3. **Run**
   ```bash
   cd bin/Debug/net10.0
   chmod +x start-linux.sh
   ./start-linux.sh
   ```

**The startup script automatically:**
- Detects architecture (x64/ARM64)
- Detects CPU features (AVX2/AVX)
- Pre-loads library dependencies
- Validates all dependencies exist
- Starts the server

**Run as systemd service:**

```bash
sudo nano /etc/systemd/system/sharpai.service
```

Add (adjust paths for your username):
```ini
[Unit]
Description=SharpAI Server
After=network.target

[Service]
Type=simple
User=yourusername
WorkingDirectory=/home/yourusername/sharpai/src/SharpAI.Server/bin/Debug/net10.0
ExecStart=/home/yourusername/sharpai/src/SharpAI.Server/bin/Debug/net10.0/start-linux.sh
Restart=on-failure
RestartSec=10
KillSignal=SIGINT

[Install]
WantedBy=multi-user.target
```

Enable and start:
```bash
sudo systemctl daemon-reload
sudo systemctl enable sharpai
sudo systemctl start sharpai
sudo systemctl status sharpai
```

---

## Configuration

### Configuration File

All settings are in `sharpai.json` (auto-created on first run if missing).

**Minimal configuration:**
```json
{
  "HuggingFace": {
    "ApiKey": "hf_YOUR_API_KEY_HERE"
  }
}
```

**Complete configuration (2.0):**
```json
{
  "SchemaVersion": "2.0.0",
  "SoftwareVersion": "5.0.0",
  "HuggingFace": {
    "ApiKey": "hf_YOUR_API_KEY_HERE"
  },
  "Runtime": {
    "ForceBackend": null,
    "CpuBackendPath": null,
    "GpuBackendPath": null,
    "EnableNativeLogging": false
  },
  "Storage": {
    "ModelsDirectory": "./models/",
    "FilesDirectory": "./files/",
    "MaxUploadBytes": 104857600
  },
  "Rest": {
    "Port": 8000,
    "Host": "localhost"
  },
  "Logging": {
    "ConsoleLogging": true,
    "LogDirectory": "./logs/"
  },
  "Database": {
    "Type": "Sqlite",
    "Filename": "./sharpai.db"
  },
  "Auth": {
    "Enabled": true,
    "AdminApiKeys": [],
    "TokenSigningKey": "",
    "SessionTtlMinutes": 60
  },
  "Telemetry": {
    "Enable": true,
    "ServiceName": "sharpai",
    "OtlpEndpoint": "http://otel-collector:4317",
    "OtlpProtocol": "grpc",
    "PrometheusEnable": false,
    "EnableMetrics": true,
    "EnableTraces": true,
    "EnableLogs": false
  },
  "RequestHistory": {
    "Enabled": true,
    "RetentionDays": 7
  }
}
```

### Version 2.0 configuration blocks

- **`Database`** — the metadata store. `Type` is one of `Sqlite` (default), `Mysql`, `Postgresql`, or
  `SqlServer`. SQLite uses `Filename`; the server databases use `Hostname`/`Port`/`DatabaseName`/`Username`/
  `Password`. Schema migrations run automatically on startup.
- **`Auth`** requires bearer authentication for the dashboard and every API route except the exact
  health/readiness probes and `POST /v1.0/token`. Legacy `Enabled: false` and `AdminApiKeys` values
  cannot disable authentication or grant access. Set `TokenSigningKey` to a stable secret to keep
  interactive sessions valid across restarts.
- **`Telemetry`** — OpenTelemetry metrics/traces/logs over OTLP plus a Prometheus `/metrics` exposition.
  See [`docs/OBSERVABILITY.md`](OBSERVABILITY.md) for the metrics catalog and the bundled Grafana
  stack.
- **`Storage`** — `ModelsDirectory` holds pulled models. `FilesDirectory` holds uploads to the OpenAI-compatible `/v1/files` API, one folder per tenant; the Compose files mount it as the `sharpai-files` volume. `MaxUploadBytes` caps one upload (default 104857600, 100 MiB); larger uploads get 413.
- **`RequestHistory`** — captures every request for the history API and dashboard; `RetentionDays` controls
  the automatic prune.

Concurrency and model-lifecycle limits (max concurrent generations, keep-alive/eviction, memory budget)
are additional tunables; the defaults are safe for a single-GPU or CPU host.

### Dashboard sign-in credentials

Authentication is mandatory. The dashboard shows only the sign-in screen until a session is validated.
On the first start with an initialized metadata database, SharpAI creates the `default` tenant and
`admin@sharpai` with the initial password `password`. The seeded tenant ID is `default`.
Existing accounts keep their saved password; startup does not reset credentials. Installations created by an earlier release keep their existing
`admin@sharpai.local` account and its password; upgrading does not add a second administrator. Change the initial password
under **Access → Users** after signing in. Passwords are stored as hashes and cannot be recovered.

Leave the dashboard's Tenant field blank for the default tenant. Manage accounts in **Access → Users**,
tenant organizations in **Tenants**, integration keys in **Credentials**, and RBAC through **Roles**,
**Permissions**, and **Assignments**. Select the tenant before managing its records. See
[Dashboard administration](DASHBOARD_ADMINISTRATION.md) for the complete workflow. The API also creates users through
`POST /v1.0/tenants/{tenantGuid}/users` (available in API Explorer); tenant IDs are listed by
`GET /v1.0/tenants`. User creation accepts `Email`, `Password`, `FirstName`, `LastName`, `IsAdmin`, and
`IsTenantAdmin`. These operations require an authenticated administrator. Accounts persist in the configured
metadata database. `AdminApiKeys`, `x-api-key`, `x-access-key`, `x-secret-key`, and `x-token` do not
provide server API authentication.

### API bearer credentials

On first startup, SharpAI provisions **Default API bearer token** for the default administrator. It holds a
full-access grant (resource type `All`, permission `All`), so it acts with the administrator's rights, including
settings, tenants, and accounts. Treat it like the administrator password. Upgrading from an earlier release
upgrades the original, unmodified bootstrap grant (Read and Execute on Model and Inference) to full access; a
grant you changed is left alone. Any credential acts as an administrator only when it holds a full-access grant
and its owner is an administrator; narrower grants stay least-privilege. The
256-bit random token is written to `auth/default-bearer-token` in the server working directory, with
owner-only permissions on Unix. Docker Compose persists it at `docker/auth/default-bearer-token`.
Only digests are stored in the database. Revealable tokens are stored as AES-GCM ciphertext in the private auth directory, alongside a separate durable encryption key. Never commit or share this directory. Override its location with
`SHARPAI_AUTH_DIRECTORY` when running the server directly; preserve it alongside database backups.

Send the token as `Authorization: Bearer <token>` for both Ollama and OpenAI endpoints. For example,
from the repository root:

```bash
export SHARPAI_BEARER_TOKEN="$(cat docker/auth/default-bearer-token)"
curl -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/v1/models
```

Administrators can create additional bearer credentials in **Access → Credentials**, assign their
permissions in **Assignments**, and copy the token from its creation result. Credential administrators can use the eye icon to reveal it again. Deactivate,
expire, or delete credentials to revoke access. Startup does not reactivate or recreate a revoked/deleted
bootstrap credential. The original private bootstrap file remains for provisioning/auditing and stops
working when revoked. Interactive session tokens from `POST /v1.0/token` also work as bearer credentials
with the signed-in user's permissions.

The bundled Prometheus service reads the private bootstrap token through a read-only mount for `/metrics`.
If you revoke that token, configure a replacement token file for Prometheus. Health/readiness probes
continue to work without a token. API documentation, Swagger, and metrics require authentication.

### Reveal and regenerate API bearer tokens

Use the eye icon in **Access → Credentials** to reveal or hide a token and its copy icon to copy the complete value.
The refresh icon in the token column regenerates it after confirmation, immediately invalidating the previous token.
Both operations require **Credential Admin** permission for the target tenant. Resource-scoped grants and explicit denies are evaluated against the addressed credential ID. Credential Read permission alone
cannot reveal a secret; tenant administrators are limited to their own tenant, and platform administrators can
manage any tenant. Reveal does not activate disabled or expired credentials.

| Method | Route | Behavior |
| --- | --- | --- |
| GET | `/v1.0/tenants/{tenantGuid}/credentials/{credentialGuid}/token` | Return `{ "token": "sharpai_...", "tokenType": "Bearer" }` with `Cache-Control: no-store`. |
| POST | `/v1.0/tenants/{tenantGuid}/credentials/{credentialGuid}/token/rotate` | No request body. Return a new token, preserving credential ID, grants, active status and expiration. |

Both endpoints require `Authorization: Bearer <administrator-session-or-authorized-credential>`. They return
401 for missing/invalid authentication, 403 for insufficient permission or prohibited tenant access, and 404
when the credential does not belong to the addressed tenant. Reveal returns 409 for a token that was never
retained. Regeneration returns 403 for protected credentials. Regular lists and detail reads never return tokens.
Reveals and regeneration are audited; request history redacts their token values. Do not store raw reveal
responses in application logs or browser storage.

Earlier hash-only credentials cannot be reconstructed. The default bootstrap token is imported from its existing
private file at startup, preserving its value. Regenerate other legacy credentials to enable reveal and update
clients using their old token. Regenerating the default credential also updates the bootstrap token file and its
restricted Prometheus mirror so the bundled scraper follows the replacement automatically.

Back up the **entire auth directory together with the database**. Files named `credential-*.token` contain
nonce, authentication tag and ciphertext; `credential-encryption.key` contains the private 256-bit encryption key.
Losing the key prevents reveal of existing ciphertext, although digest-based authentication remains independent
of this key. Restore the matching key/files backup. The Prometheus container mounts only `auth/metrics/` and
cannot read the encryption key or other tenants' encrypted credentials. Session token signing keys remain separate.

The live OpenAPI document includes these endpoints. The Postman collection has a **Credential token management**
folder using private `adminBearerToken`, `tenantGuid` and `credentialGuid` environment variables. Its regeneration
request is deliberately mutating; run it only for a credential you intend to replace. It stores the replacement in
the environment variable `revealedBearerToken`, never in a checked-in collection.

### Dashboard & observability

The server ships a management **dashboard** (served by the `sharpai-ui` container in `docker/compose.yaml`)
covering model management, an inference playground, request history, an API explorer, live metrics, and
settings. For a full observability stack (Prometheus, Loki, Tempo, Grafana with provisioned dashboards),
bring up `docker/compose.yaml`; Grafana is at `http://localhost:9400`. Details in
[`docs/OBSERVABILITY.md`](OBSERVABILITY.md).

### Runtime Backend Options

**Environment Variable: SHARPAI_FORCE_BACKEND** (Highest Priority)
- Override backend selection via environment variable
- Takes precedence over configuration file settings
- Values: `cpu`, `cuda`, or `metal`
- Usage examples:
  ```bash
  # Docker
  docker run -e SHARPAI_FORCE_BACKEND=cpu -p 8000:8000 jchristn77/sharpai:v5.0.0

  # Bare metal (Linux/Mac)
  export SHARPAI_FORCE_BACKEND=cpu
  ./start-linux.sh

  # Bare metal (Windows)
  set SHARPAI_FORCE_BACKEND=cpu
  start-windows.bat
  ```

**ForceBackend** (Configuration File)
- Override automatic detection in `sharpai.json`
- Values: `null` (default), `"cpu"`, `"cuda"`, or `"metal"`
- Note: Environment variable takes precedence over this setting

**CpuBackendPath** - Custom CPU library path
- Default: Auto-detected from NuGet packages
- Supports environment variables: `$HOME`, `%USERPROFILE%`

**GpuBackendPath** - Custom GPU (CUDA) library path
- Default: Auto-detected from NuGet packages
- Supports environment variables

**MetalBackendPath** - Custom Metal library path (macOS Apple Silicon only)
- Default: Auto-detected from NuGet packages
- Supports environment variables

**EnableNativeLogging** - Show llama.cpp debug output
- `false` (default) - Clean console
- `true` - Verbose native library logs (debugging only)

**Backend Selection Priority:**
1. `SHARPAI_FORCE_BACKEND` environment variable (highest)
2. `Runtime.ForceBackend` in configuration file
3. Automatic GPU detection (lowest)

### Container Runtime Environment Variables

The Docker image exposes these environment variables. The compose files under `docker/` include placeholders for all of them so deployments can be tuned without rebuilding the image.

| Variable | Default | Values / Notes |
|----------|---------|----------------|
| `DOTNET_GC_SERVER` | `1` | Enables .NET server GC. The Docker entrypoint maps this to .NET's canonical `DOTNET_gcServer` setting. |
| `SHARPAI_FORCE_BACKEND` | `auto` | `auto`, `cpu`, `cuda`, or `metal`. Docker cannot use Metal because containers run Linux. |
| `SHARPAI_CPU_VARIANT` | `auto` | `auto`, `avx512`, `avx2`, `avx`, or `noavx`. Automatic mode selects the fastest CPU variant supported by the host and falls back to `noavx`. |
| `SHARPAI_REQUIRE_BACKEND` | `false` | Set `true` for strict CPU/CUDA deployments; failed backend load exits instead of falling back. |
| `SHARPAI_ENABLE_NATIVE_LOGGING` | `false` | Enables llama.cpp native logs. Useful for diagnosing GPU fallback. |
| `SHARPAI_NUM_THREADS` | `0` | Generation thread count; `0` means automatic. |
| `SHARPAI_BATCH_THREADS` | `0` | Batch thread count; `0` means use generation thread count. |
| `SHARPAI_GPU_LAYERS` | `auto` | `auto`, `-1`, `0`, or a positive layer count. Use lower values to reduce VRAM pressure. |
| `SHARPAI_MAIN_GPU` | `0` | Main GPU index when multiple GPUs are visible. |
| `SHARPAI_CONTEXT_SIZE` | `0` | Context size override; `0` uses the model's trained context. Set it when running natively: Qwen4's 1,048,576-token trained context exhausts GPU memory on Apple Silicon (`llama_decode failed`), while `32768` runs well. |
| `SHARPAI_BATCH_SIZE` | `0` | Prompt batch size override; `0` keeps library defaults. |
| `SHARPAI_UBATCH_SIZE` | `0` | Physical micro-batch size override; `0` keeps library defaults. |
| `SHARPAI_USE_MMAP` | `true` | Keeps model loading memory-mapped. |
| `SHARPAI_USE_MLOCK` | `false` | Locks model pages in memory. Requires container `memlock` ulimit if enabled. |
| `SHARPAI_FLASH_ATTENTION` | `false` | Enables flash attention when supported. Validate before enabling in production. |
| `NVIDIA_VISIBLE_DEVICES` | `all` | CUDA compose only. Selects visible NVIDIA GPUs. |
| `NVIDIA_DRIVER_CAPABILITIES` | `compute,utility` | CUDA compose only. Required for CUDA compute and `nvidia-smi`. |

### How Auto-Detection Works

At startup, SharpAI:

1. **Detects platform** - Windows/Linux/macOS, and musl vs. glibc on Linux
2. **Detects architecture** - x64/ARM64 (32-bit processes fail with `PlatformNotSupportedException`)
3. **Checks for GPU**:
   - Apple Silicon (macOS ARM64): Checks for `libggml-metal.dylib` → Metal backend
   - NVIDIA driver files
   - Environment variables (`NVIDIA_VISIBLE_DEVICES`)
   - `nvidia-smi` command
   - CUDA libraries
4. **Selects backend**:
   - Metal: If Apple Silicon detected and Metal library present (macOS bare-metal only)
   - CUDA: If NVIDIA GPU detected (Windows/Linux)
   - CPU: If no GPU detected, or in Docker on Apple Silicon. On x64 the fastest supported
     AVX512/AVX2/AVX/no-AVX build is chosen; x64 processes under Rosetta 2 use the dedicated
     `rosetta2` build.
5. **Falls back to CPU** if an automatically chosen GPU backend fails to load, unless
   `SHARPAI_REQUIRE_BACKEND=true`.

See the [compatibility matrix](COMPATIBILITY.md) for every supported platform combination.

---

## Using SharpAI

Once running, SharpAI is accessible at `http://localhost:8000`

### Pull a Model

**Required first step** - Download a GGUF format model:

**Embeddings:**
```bash
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/pull \
  -H "Content-Type: application/json" \
  -d '{"model":"leliuga/all-MiniLM-L6-v2-GGUF"}'
```

**Completions:**
```bash
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/pull \
  -H "Content-Type: application/json" \
  -d '{"model":"QuantFactory/Qwen2.5-3B-GGUF"}'
```

**Note:** Only GGUF format models are supported. Search HuggingFace: https://huggingface.co/models?search=gguf

### Generate Embeddings

```bash
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/embed \
  -H "Content-Type: application/json" \
  -d '{"model":"leliuga/all-MiniLM-L6-v2-GGUF","input":"Hello, World!"}'
```

### Generate Text

```bash
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/generate \
  -H "Content-Type: application/json" \
  -d '{"model":"QuantFactory/Qwen2.5-3B-GGUF","prompt":"Once upon a time","stream":false}'
```

### Chat Completion

```bash
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/chat \
  -H "Content-Type: application/json" \
  -d '{
    "model":"QuantFactory/Qwen2.5-3B-GGUF",
    "messages":[
      {"role":"user","content":"What is the capital of France?"}
    ],
    "stream":false
  }'
```

### List Models

```bash
curl -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/tags
```

### Delete a Model

```bash
curl -X DELETE -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/delete \
  -H "Content-Type: application/json" \
  -d '{"name":"leliuga/all-MiniLM-L6-v2-GGUF"}'
```

---

## Testing & Verification

### Quick Test Sequence

After installation, verify everything works:

```bash
# 1. Check server health
curl http://localhost:8000/health

# 2. Pull test model
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/pull \
  -H "Content-Type: application/json" \
  -d '{"model":"leliuga/all-MiniLM-L6-v2-GGUF"}'

# 3. Test embeddings
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/embed \
  -H "Content-Type: application/json" \
  -d '{"model":"leliuga/all-MiniLM-L6-v2-GGUF","input":"test"}'

# 4. Pull completion model
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/pull \
  -H "Content-Type: application/json" \
  -d '{"model":"QuantFactory/Qwen2.5-3B-GGUF"}'

# 5. Test completions
curl -X POST -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" http://localhost:8000/api/generate \
  -H "Content-Type: application/json" \
  -d '{"model":"QuantFactory/Qwen2.5-3B-GGUF","prompt":"Hello","stream":false}'
```

### Expected Startup Logs

**CPU Mode:**
```
[NativeLibraryBootstrapper] detected platform: <PLATFORM>, architecture: X64
[NativeLibraryBootstrapper] no GPU detected, selecting CPU backend
[NativeLibraryBootstrapper] found library at <path>
[NativeLibraryBootstrapper] successfully configured cpu backend
[NativeLibraryBootstrapper] library loaded successfully, 0 device(s) reported
```

**GPU Mode:**
```
[NativeLibraryBootstrapper] detected platform: <PLATFORM>, architecture: X64
[NativeLibraryBootstrapper] GPU detected, selecting CUDA backend
[NativeLibraryBootstrapper] found library at <path>
[NativeLibraryBootstrapper] successfully configured cuda backend
[NativeLibraryBootstrapper] library loaded successfully, 1 device(s) reported
[LlamaSharpEngine] CUDA backend selected, 1 GPU device(s) available
```

### Verify GPU Usage

**Monitor GPU:**
```bash
watch -n 1 nvidia-smi
```

During inference, you should see:
- GPU memory allocated
- GPU utilization >0%

---

## Troubleshooting

### Docker: Container Won't Start

**Check logs:**
```bash
docker logs sharpai
```

**Common issues:**
- Missing HuggingFace API key
- Port 8000 already in use

**Fix:**
```bash
# Change port
docker run -d -p 8080:8000 --name sharpai jchristn77/sharpai:v5.0.0

# Or stop conflicting process
sudo lsof -i :8000
kill <PID>
```

### Docker: GPU Not Detected

**Verify NVIDIA Docker:**
```bash
docker run --rm --gpus all nvidia/cuda:12.0-base nvidia-smi
```

**If fails, install NVIDIA Container Toolkit:**
```bash
curl -fsSL https://nvidia.github.io/libnvidia-container/gpgkey | sudo gpg --dearmor -o /usr/share/keyrings/nvidia-container-toolkit-keyring.gpg
curl -s -L https://nvidia.github.io/libnvidia-container/stable/deb/nvidia-container-toolkit.list | \
  sed 's#deb https://#deb [signed-by=/usr/share/keyrings/nvidia-container-toolkit-keyring.gpg] https://#g' | \
  sudo tee /etc/apt/sources.list.d/nvidia-container-toolkit.list

sudo apt-get update
sudo apt-get install -y nvidia-container-toolkit
sudo systemctl restart docker
```

### Model Download Fails

**Error: "Unauthorized"**
- Missing/invalid HuggingFace API key
- Add key to `sharpai.json`
- Restart server

**Error: "Not Found"**
- Model doesn't exist or wrong name
- Only GGUF format supported
- Search: https://huggingface.co/models?search=gguf

### Library Loading Fails (Bare-Metal)

**Windows:**
- Usually works without issues
- Ensure the .NET 10 SDK is installed
- Rebuild: `dotnet build SharpAI.sln`

**macOS:**
```bash
# Run diagnostics
cd bin/Debug/net10.0
./diagnose-mac.sh

# Fix dependencies
./fix-mac-dependencies.sh

# Restart
./start-mac.sh
```

**Linux:**
```bash
# Check dependencies
cd bin/Debug/net10.0/runtimes/linux-x64/native/avx2
ldd libllama.so

# Install missing libraries
sudo apt install build-essential libgomp1

# Restart
cd ../../../..
./start-linux.sh
```

### Port Already in Use

**Change in config:**
```json
{
  "Rest": {
    "Port": 8080
  }
}
```

**Or kill process:**
```bash
# Linux/Mac
lsof -i :8000
kill <PID>

# Windows
netstat -ano | findstr :8000
taskkill /PID <PID> /F
```

### Out of Memory

**Symptoms:**
- Server crashes during inference
- "Out of memory" errors

**Solutions:**

1. **Use smaller model:**
   - CPU: <3B parameters
   - GPU (8GB): <7B parameters

2. **Use more quantized model:**
   - Q4_K_M instead of Q5_K_M
   - Q3_K_M for smallest size

3. **Close other applications**

4. **Docker: Increase memory limit:**
   ```bash
   docker run --memory=8g ...
   ```

---

## Production Deployment

### Checklist

- [ ] Use Docker Compose for easy management
- [ ] Configure HuggingFace API key
- [ ] Set resource limits (RAM/VRAM)
- [ ] Enable persistent storage (volumes)
- [ ] Configure logging directory
- [ ] Set up monitoring (health check on `/health`, readiness check on `/ready`)
- [ ] Configure reverse proxy (nginx/traefik) if public
- [ ] Enable HTTPS if public
- [ ] Set up backup for models directory
- [ ] Document deployed models

### Performance Recommendations

**CPU Mode:**
- Use Q4_K_M or Q5_K_M quantized models
- Limit to models <7B parameters
- Close unnecessary applications

**GPU Mode:**
- 2-10x faster than CPU
- Ensure sufficient VRAM
- Monitor with `nvidia-smi`
- Q4_K_M works on 8GB VRAM
- Larger models need 12GB+ VRAM

### Model Recommendations by Hardware

**CPU Only (8GB RAM):**
- Embeddings: `leliuga/all-MiniLM-L6-v2-GGUF`
- Completions: `QuantFactory/Qwen2.5-3B-GGUF`

**GPU (8GB VRAM):**
- Embeddings: `leliuga/all-MiniLM-L6-v2-GGUF`
- Completions: `QuantFactory/Qwen2.5-7B-GGUF` (Q4_K_M)

**GPU (16GB+ VRAM):**
- Models up to 13B parameters (Q4/Q5 quantization)

### Monitoring

**Health check:**
```bash
curl http://localhost:8000/health
curl http://localhost:8000/ready
```

**View logs:**
```bash
# Docker
docker logs -f sharpai

# Docker Compose
docker-compose logs -f

# Systemd
sudo journalctl -u sharpai -f
```

### Backup

**Models directory:**
```bash
tar -czf models-backup-$(date +%Y%m%d).tar.gz models/
```

**Configuration:**
```bash
cp sharpai.json sharpai.json.backup
```

---

## Getting Help

- **GitHub Issues:** https://github.com/jchristn/sharpai/issues
- **Discussions:** https://github.com/jchristn/sharpai/discussions
- **Documentation:** https://github.com/jchristn/sharpai

---

**Last Updated:** 2025-10-10

### Docker context size

The v5.0.0 Compose files default `SHARPAI_CONTEXT_SIZE` to `4096`, rather than the model's potentially much larger trained context. This keeps models such as Qwen3-8B practical in a Docker VM with limited memory. Increase the context explicitly when memory permits, for example `SHARPAI_CONTEXT_SIZE=8192 docker compose up -d`. An exit code of 137 during model loading can indicate memory pressure; account for model weights, KV cache, compute buffers, and other containers.

## Terminal client

The terminal dashboard connects to the existing server over HTTP and adds no container service or port.
See [the terminal guide](TUI.md) for source builds, authentication and remote profiles, and
[model pull sources](MODEL_PULL_SOURCES.md) for repository and exact GGUF URLs.
