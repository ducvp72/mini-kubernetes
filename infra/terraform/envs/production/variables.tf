variable "subscription_id" {
  description = "Azure Subscription ID (or set ARM_SUBSCRIPTION_ID env var)."
  type        = string
  default     = null
}

variable "resource_group_name" {
  description = "Production Resource Group name."
  type        = string
  default     = "rg-mini-k8s-prod"
}

variable "location" {
  description = "Primary Azure region for production RG, ACR, Azure SQL, Storage Account, and Managed Identity."
  type        = string
  default     = "southeastasia"
}

variable "aks_location" {
  description = "Azure region for production AKS cluster."
  type        = string
  default     = "eastasia"
}

variable "aks_name" {
  description = "Production AKS cluster name."
  type        = string
  default     = "aks-mini-k8s-prod"
}

variable "aks_dns_prefix" {
  description = "Production AKS DNS prefix."
  type        = string
  default     = "aks-mini-k8s-prod"
}

variable "aks_node_count" {
  description = "Number of nodes in the production AKS default node pool."
  type        = number
  default     = 2
}

variable "aks_vm_size" {
  description = "VM size for production AKS nodes."
  type        = string
  default     = "Standard_D2s_v5"
}

variable "enable_monitoring" {
  description = "Enable Azure Monitor Container Insights and Log Analytics workspace."
  type        = bool
  default     = false
}

variable "enable_delete_lock" {
  description = "Attach Azure CanNotDelete management locks to critical production resources (SQL DB, ACR, AKS, Storage Account)."
  type        = bool
  default     = true
}

variable "acr_name" {
  description = "Production ACR name (alphanumeric only)."
  type        = string
  default     = "acrminik8sprod"
}

variable "sql_server_name" {
  description = "Production Azure SQL logical server name."
  type        = string
  default     = "sql-mini-k8s-prod"
}

variable "sql_database_name" {
  description = "Production Azure SQL Database name."
  type        = string
  default     = "mini_k8s_prod"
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
  description = "User-Assigned Managed Identity name for production CI/CD OIDC."
  type        = string
  default     = "mini-k8s-prod"
}

variable "github_oidc_subject" {
  description = "GitHub Actions OIDC subject claim for production environment."
  type        = string
  default     = "repo:ducvp72/mini-kubernetes:environment:production"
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
  description = "Globally unique production Azure Storage Account name (3-24 lowercase alphanumeric characters)."
  type        = string
  default     = "stminik8sprod"
}

variable "storage_container_name" {
  description = "Private Blob container name for production order invoices."
  type        = string
  default     = "invoices"
}

variable "storage_soft_delete_retention_days" {
  description = "Soft-delete retention days for production Blob storage."
  type        = number
  default     = 7
}

variable "storage_shared_access_key_enabled" {
  description = "Whether shared access keys are enabled on the production Storage Account."
  type        = bool
  default     = true
}
