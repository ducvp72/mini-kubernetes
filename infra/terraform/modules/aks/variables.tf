variable "name" {
  description = "AKS cluster name."
  type        = string
}

variable "resource_group_name" {
  description = "Target Resource Group name."
  type        = string
}

variable "location" {
  description = "Azure region for the AKS cluster."
  type        = string
}

variable "dns_prefix" {
  description = "DNS prefix for the AKS API server."
  type        = string
}

variable "kubernetes_version" {
  description = "Optional Kubernetes version (null uses Azure default)."
  type        = string
  default     = null
}

variable "sku_tier" {
  description = "AKS control plane SKU tier (Free, Standard, or Premium)."
  type        = string
  default     = "Free"
}

variable "node_count" {
  description = "Number of nodes in the default AKS node pool."
  type        = number
  default     = 1

  validation {
    condition     = var.node_count >= 1
    error_message = "node_count must be at least 1."
  }
}

variable "vm_size" {
  description = "VM size for AKS nodes (e.g., Standard_D2s_v5 or Standard_B2s, 2 vCPU each)."
  type        = string
  default     = "Standard_D2s_v5"
}

variable "availability_zones" {
  description = "Availability zones for the default node pool."
  type        = list(string)
  default     = ["1", "2", "3"]
}

variable "os_disk_size_gb" {
  description = "OS disk size in GB per AKS node."
  type        = number
  default     = 128
}

variable "acr_id" {
  description = "Resource ID of the ACR to grant AcrPull access to AKS kubelet identity."
  type        = string
}

variable "enable_monitoring" {
  description = "Enable Azure Monitor Container Insights and Log Analytics workspace."
  type        = bool
  default     = false
}

variable "log_analytics_daily_quota_gb" {
  description = "Daily Log Analytics ingestion quota in GB when enable_monitoring is true."
  type        = number
  default     = 0.5
}

variable "log_analytics_retention_days" {
  description = "Log retention in days when enable_monitoring is true."
  type        = number
  default     = 30
}

variable "enable_delete_lock" {
  description = "Attach an Azure CanNotDelete management lock to the AKS cluster (recommended for production)."
  type        = bool
  default     = false
}

variable "tags" {
  description = "Resource tags applied to AKS and optional monitoring resources."
  type        = map(string)
  default     = {}
}
