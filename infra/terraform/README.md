# Terraform Infrastructure as Code (`mini-kubernetes`)

Isolated, modular Azure infrastructure stacks for `staging` and `production`, sharing reusable modules under `modules/`.

## Structure

```text
infra/terraform/
├── modules/
│   ├── acr/        # Azure Container Registry (Basic SKU, admin disabled)
│   ├── aks/        # AKS cluster (Azure CNI Overlay, AcrPull role, optional Log Analytics)
│   ├── azuresql/   # Azure SQL Server + Serverless GP_S_Gen5_2 DB + explicit IP firewall allow-list
│   ├── oidc/       # User-Assigned Managed Identity + AcrPush + GitHub & Azure DevOps OIDC
│   └── storage/    # Azure Storage Account (Standard_LRS, StorageV2) + private 'invoices' container + Blob RBAC
└── envs/
    ├── staging/    # rg-mini-k8s-staging (isolated state & resources)
    └── production/ # rg-mini-k8s-prod    (isolated state & resources)
```

## Guardrails

- **Strict Environment Isolation:** `staging` and `production` never share Resource Groups, ACRs, AKS clusters, Azure SQL servers, Managed Identities, or Terraform state files.
- **Parameterized AKS Sizing:** `sku_tier`, `aks_node_count`, and `aks_vm_size` are configurable per environment (`default_node_pool` uses Azure CNI Overlay and availability zones `1,2,3`).
- **Optional Monitoring:** `enable_monitoring = false` by default; when enabled, Log Analytics sets `daily_quota_gb` (`0.5` GB default) and `retention_in_days` (`30` days default).
- **No Secrets in Git:** Never commit `terraform.tfvars` or `*.tfstate*` (gitignored). Supply secrets via `TF_VAR_sql_admin_password` or local `terraform.tfvars`.

## Delete Protection (`CanNotDelete` Locks)

- `modules/azuresql` (locked at the **SQL database** scope), `modules/acr`, `modules/aks`, and `modules/storage` support an optional `azurerm_management_lock` (`lock_level = "CanNotDelete"`) controlled by `var.enable_delete_lock` (`false` in `staging`, `true` in `production`).
- Locking the SQL database blocks accidental deletion of the database, its parent SQL Server, and its Resource Group from both Terraform and Azure Portal/`az` CLI, while still allowing `azurerm_mssql_firewall_rule` updates on the server.
- `modules/oidc` is intentionally left unlocked so federated identity credentials can be rotated cleanly.
- To intentionally destroy a locked environment, set `enable_delete_lock = false` and run `terraform apply` first so Terraform removes the Azure locks before running `terraform destroy`.

## Local Validation

```bash
make tf-validate
```

## Importing Existing `staging` Resources (Zero-Downtime Adoption)

If `rg-mini-k8s-staging` was provisioned manually via `az` CLI, adopt it into Terraform state before running `terraform plan`:

```bash
cd infra/terraform/envs/staging
cp terraform.tfvars.example terraform.tfvars   # fill in subscription_id & firewall IPs (never commit)
export TF_VAR_sql_admin_password="<your-sql-admin-password>"
terraform init

SUB_ID="$(az account show --query id -o tsv)"
terraform import azurerm_resource_group.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging"
terraform import module.acr.azurerm_container_registry.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging/providers/Microsoft.ContainerRegistry/registries/acrminik8sstaging"
terraform import module.aks.azurerm_kubernetes_cluster.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging/providers/Microsoft.ContainerService/managedClusters/aks-mini-k8s-staging"
terraform import module.azuresql.azurerm_mssql_server.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging/providers/Microsoft.Sql/servers/sql-mini-k8s-staging"
terraform import module.azuresql.azurerm_mssql_database.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging/providers/Microsoft.Sql/servers/sql-mini-k8s-staging/databases/mini_k8s_staging"
terraform import module.oidc.azurerm_user_assigned_identity.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging/providers/Microsoft.ManagedIdentity/userAssignedIdentities/mini-k8s-staging"
terraform import module.storage.azurerm_storage_account.this "/subscriptions/${SUB_ID}/resourceGroups/rg-mini-k8s-staging/providers/Microsoft.Storage/storageAccounts/stminik8sstaging"

terraform plan
```

## Dual CI/CD OIDC Support (`modules/oidc`)

- **GitHub Actions:** Configured via `github_oidc_subject` (`repo:ducvp72/mini-kubernetes:environment:<env>`).
- **Azure DevOps Pipelines:** Set `azdo_oidc_issuer` and `azdo_oidc_subject` in `terraform.tfvars` to attach a second federated credential on the same Managed Identity (`AcrPush`).

## Invoice Blob Storage (`modules/storage`)

- **Private-by-Default Storage:** Provisions a `StorageV2` (`Standard_LRS`) Storage Account with `TLS1_2`, `allow_nested_items_to_be_public = false`, blob versioning enabled, `7`-day soft-delete retention, and a `private` `invoices` container.
- **Keyless Pod Access:** Grants `Storage Blob Data Contributor` on the Storage Account scope to the AKS kubelet managed identity (`module.aks.kubelet_identity_object_id`) so `order-service` authenticates via `DefaultAzureCredential` without embedding storage keys or connection strings.
- **Non-Sensitive Outputs:** Exports `storage_primary_blob_endpoint` and `storage_config` without exposing storage account keys or SAS tokens.

## Remote State & Teardown

- To switch from local state to Azure Storage remote state, uncomment the `backend "azurerm"` block in `envs/<env>/versions.tf` and run `terraform init -migrate-state`.
- End-of-session teardown (Guided Cloud Mode):
  ```bash
  terraform -chdir=infra/terraform/envs/staging destroy
  ```
