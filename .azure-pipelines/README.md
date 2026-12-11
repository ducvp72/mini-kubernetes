# Azure Pipelines — CI/CD (`mini-kubernetes`)

These pipelines mirror `.github/workflows/*.yml` 1-to-1 with **automatic CI/CD enabled**:
- **PRs to `develop` / `main`:** build, unit test, and dry-run Docker image verification (`pushImage: false`, `updateGitOps: false`).
- **Push / merge to `develop`:** full test suite, ACR + optional Docker Hub push (`staging-<sha>`), and auto-merged `staging` GitOps PR for Argo CD.
- **Push / merge to `main`:** full test suite, ACR + optional Docker Hub push (`prod-<sha>`), and manual-review `production` GitOps PR.
- **Manual run (`Run pipeline`):** respects your UI parameter overrides (`targetEnvironment`, `pushImage`, `updateGitOps`, `testFilter`).

> **Avoid double CI runs:** Disable the matching workflows (`ci-order-service.yml`, `ci-open-api.yml`, `ci-webhook-service.yml`, `ci-infra.yml`) under GitHub -> **Actions -> `...` -> Disable workflow** while running Azure Pipelines automatically.

---

## 1. File Mapping (`.github/workflows/` ↔ `.azure-pipelines/`)

| GitHub Actions | Azure Pipelines | Role |
| :--- | :--- | :--- |
| `.github/workflows/_reusable-dotnet-ci.yml` | `.azure-pipelines/templates/dotnet-ci.yml` | Reusable .NET 8 restore, build, test, and `.trx` result publishing (`PublishTestResults@2`) |
| `.github/workflows/_reusable-go-ci.yml` | `.azure-pipelines/templates/go-ci.yml` | Reusable Go `vet`, `build`, race test, and coverage summary |
| `.github/workflows/_reusable-docker-deploy.yml` | `.azure-pipelines/templates/docker-deploy.yml` | Docker Buildx verification, keyless ACR push (`AzureCLI@2`), and optional GitOps PR |
| `.github/workflows/ci-order-service.yml` | `.azure-pipelines/ci-order-service.yml` | Pipeline for `services/order-service` |
| `.github/workflows/ci-open-api.yml` | `.azure-pipelines/ci-open-api.yml` | Pipeline for `services/open-api` |
| `.github/workflows/ci-webhook-service.yml` | `.azure-pipelines/ci-webhook-service.yml` | Pipeline for `services/webhook-service` |
| `.github/workflows/ci-infra.yml` | `.azure-pipelines/ci-infra.yml` | Validates `docker-compose.yml`, Kustomize (`k8s` + `argocd`), and Terraform stacks |

---

## 2. Concept Mapping (GitHub Actions vs. Azure Pipelines)

| Concept | GitHub Actions | Azure Pipelines |
| :--- | :--- | :--- |
| **Reusable component** | `on: workflow_call` (`uses: ./.github/workflows/...`) | YAML template (`template: templates/...`) |
| **Outputs between steps** | `echo "k=v" >> "$GITHUB_OUTPUT"` | `echo "##vso[task.setvariable variable=k]v"` |
| **Azure OIDC login** | `azure/login@v2` + Federated Credential | Service Connection (`Workload Identity Federation`) + `AzureCLI@2` |
| **Environment secrets/vars** | GitHub Environment (`staging` / `production`) | Variable Group (`mini-k8s-staging` / `mini-k8s-production`) |
| **Manual run toggles** | `workflow_dispatch` inputs | Runtime `parameters` checkboxes in Azure DevOps **Run pipeline** UI |
| **Test reporting UI** | Console log + step summary | Native **Tests** tab via `.trx` + `PublishTestResults@2` |

---

## 3. One-Time Azure DevOps Setup

### Step A — Create Workload Identity Federation Service Connection (`staging`)
1. In Azure DevOps, go to **Project Settings -> Service connections -> New service connection -> Azure Resource Manager**.
2. Choose **Workload Identity federation (automatic)** (or **manual** if you want to link directly to an existing Managed Identity).
3. Select Subscription + Resource Group `rg-mini-k8s-staging`, and name the connection **`azure-mini-k8s-staging`**.
4. For `production` later, create a separate connection named **`azure-mini-k8s-production`** scoped to `rg-mini-k8s-prod`.
5. Grant the Managed Identity `AcrPush` on `acrminik8sstaging`. If you manage federated credentials via `infra/terraform/modules/oidc`, pass the Service Connection's **Issuer** and **Subject identifier** (shown in Azure DevOps Service Connection -> **Manage App registration / Federated credential** details) as `azdo_oidc_issuer` and `azdo_oidc_subject`.

### Step B — Create Variable Group (`mini-k8s-staging`)
1. In Azure DevOps, go to **Pipelines -> Library -> + Variable group**.
2. Name it **`mini-k8s-staging`** (and **`mini-k8s-production`** later for prod).
3. Add variables:
   - `ACR_LOGIN_SERVER` = `<your-acr-login-server>` (e.g. `acrminik8sstaging-....azurecr.io`)
   - *(Optional, only needed for Level 3 `updateGitOps: true`)* `GITHUB_GITOPS_TOKEN` = GitHub Fine-Grained PAT (`Contents: Read & Write`, `Pull requests: Read & Write` on `ducvp72/mini-kubernetes`), marked **Keep this value secret**.
   - *(Optional, secondary Docker Hub tracking mirror)* `DOCKERHUB_USERNAME` = `<your-dockerhub-username>` and `DOCKERHUB_TOKEN` = Docker Hub Personal Access Token marked **Keep this value secret** (pushes `<username>/mini-k8s-<service>:<tag>`; skipped cleanly if unset).

### Step C — Register the 4 Pipelines in Azure DevOps
In **Pipelines -> New pipeline -> GitHub -> `ducvp72/mini-kubernetes` -> Existing Azure Pipelines YAML file**:
1. Select `develop` and path `/.azure-pipelines/ci-order-service.yml` -> Save (rename pipeline to `ci-order-service`).
2. Repeat for `/.azure-pipelines/ci-open-api.yml`, `/.azure-pipelines/ci-webhook-service.yml`, and `/.azure-pipelines/ci-infra.yml`.

---

## 4. Progressive 3-Level Test Guide (Safe Order)

1. **Level 1 — CI + Docker build check (zero Azure config needed):**
   - Run `ci-order-service` (or `ci-infra`) with defaults: `pushImage: false`, `updateGitOps: false`.
   - Verifies `.NET 8` / `Go` build + test reporting and Buildx image compilation without touching ACR or GitHub.
2. **Level 2 — Shadow ACR push (`azdo-*` tags, safe alongside Argo CD):**
   - After creating `azure-mini-k8s-staging` and `mini-k8s-staging`, run with `pushImage: true`, `updateGitOps: false`.
   - Authenticates via keyless OIDC (`AzureCLI@2`) and pushes `azdo-staging-<sha>` and `azdo-staging-latest` to ACR without updating Kustomize or triggering Argo CD.
3. **Level 3 — Full GitOps PR (`staging-*` tag + Argo CD):**
   - Once `GITHUB_GITOPS_TOKEN` is added to the Variable Group, run with `pushImage: true`, `updateGitOps: true`.
   - Pushes `staging-<sha>`, updates `deploy/k8s/overlays/staging/kustomization.yaml` on branch `gitops/azdo-staging-<service>-<tag>`, opens a GitHub PR, and auto-merges on `staging` for Argo CD to sync.
