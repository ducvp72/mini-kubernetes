variable "subscription_id" {
  description = "Azure Subscription ID (or set ARM_SUBSCRIPTION_ID env var)."
  type        = string
  default     = null
}

variable "resource_group_name" {
  description = "Staging Resource Group name."
  type        = string
  default     = "rg-mini-k8s-staging"
}

variable "location" {
  description = "Primary Azure region for staging RG, ACR, Azure SQL, Storage Account, and Managed Identity."
  type        = string
  default     = "southeastasia"
}

variable "aks_location" {
  description = "Azure region for staging AKS cluster."
  type        = string
  default     = "eastasia"
}

variable "aks_name" {
  description = "Staging AKS cluster name."
  type        = string
  default     = "aks-mini-k8s-staging"
}

variable "aks_dns_prefix" {
  description = "Staging AKS DNS prefix."
  type        = string
  default     = "aks-mini-k8s-staging"
}

variable "aks_node_count" {
  description = "Number of nodes in the staging AKS default node pool."
  type        = number
  default     = 2
}

variable "aks_vm_size" {
  description = "VM size for staging AKS nodes."
  type        = string
  default     = "Standard_D2s_v5"
}

variable "enable_monitoring" {
  description = "Enable Azure Monitor Container Insights and Log Analytics workspace."
  type        = bool
  default     = false
}

variable "enable_delete_lock" {
  description = "Attach Azure CanNotDelete management locks to critical staging resources (SQL DB, ACR, AKS, Storage Account)."
  type        = bool
  default     = false
}

variable "acr_name" {
  description = "Staging ACR name (alphanumeric only)."
  type        = string
  default     = "acrminik8sstaging"
}

variable "sql_server_name" {
  description = "Staging Azure SQL logical server name."
  type        = string
  default     = "sql-mini-k8s-staging"
}

variable "sql_database_name" {
  description = "Staging Azure SQL Database name."
  type        = string
  default     = "mini_k8s_staging"
}

variable "sql_admin_login" {
  description = "Azure SQL Server administrator username."
  type        = string
  default     = "sqladmin"
}

variable "sql_admin_password" {
  description = "Azure SQL Server administrator password (supply via TF_VAR_sql_admin_password or gitignored terraform.tfvars)."
  type        = string
  sensitive   = true
}

variable "sql_allowed_firewall_ips" {
  description = "Explicit IPv4 firewall rules (admin IP + AKS outbound IP; Allow Azure services stays No)."
  type = map(object({
    start_ip = string
    end_ip   = string
  }))
  default = {}
}

variable "oidc_identity_name" {
  description = "User-Assigned Managed Identity name for staging CI/CD OIDC."
  type        = string
  default     = "mini-k8s-staging"
}

variable "github_oidc_subject" {
  description = "GitHub Actions OIDC subject claim for staging environment."
  type        = string
  default     = "repo:ducvp72/mini-kubernetes:environment:staging"
}

variable "azdo_oidc_issuer" {
  description = "Optional Azure DevOps Workload Identity Federation issuer URL."
  type        = string
  default     = null
}

variable "azdo_oidc_subject" {
  description = "Optional Azure DevOps Workload Identity Federation subject claim."
  type        = string
  default     = null
}

variable "storage_account_name" {
  description = "Globally unique staging Azure Storage Account name (3-24 lowercase alphanumeric characters)."
  type        = string
  default     = "stminik8sstaging"
}

variable "storage_container_name" {
  description = "Private Blob container name for staging order invoices."
  type        = string
  default     = "invoices"
}

variable "storage_soft_delete_retention_days" {
  description = "Soft-delete retention days for staging Blob storage."
  type        = number
  default     = 7
}

variable "storage_shared_access_key_enabled" {
  description = "Whether shared access keys are enabled on the staging Storage Account."
  type        = bool
  default     = true
}
