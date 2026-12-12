variable "name" {
  description = "Globally unique Azure Storage Account name (3-24 lowercase alphanumeric characters)."
  type        = string

  validation {
    condition     = can(regex("^[a-z0-9]{3,24}$", var.name))
    error_message = "Storage account name must be 3 to 24 lowercase alphanumeric characters."
  }
}

variable "resource_group_name" {
  description = "Target Resource Group name."
  type        = string
}

variable "location" {
  description = "Azure region for the Storage Account."
  type        = string
}

variable "container_name" {
  description = "Private Blob container name for storing order invoice PDFs."
  type        = string
  default     = "invoices"

  validation {
    condition     = can(regex("^[a-z0-9]([a-z0-9-]{1,61}[a-z0-9])?$", var.container_name))
    error_message = "Blob container name must be 3 to 63 lowercase letters, numbers, or hyphens."
  }
}

variable "soft_delete_retention_days" {
  description = "Number of days to retain soft-deleted blobs."
  type        = number
  default     = 7

  validation {
    condition     = var.soft_delete_retention_days >= 1 && var.soft_delete_retention_days <= 365
    error_message = "soft_delete_retention_days must be between 1 and 365."
  }
}

variable "shared_access_key_enabled" {
  description = "Whether Storage Account shared key access is enabled (pods authenticate via RBAC/DefaultAzureCredential without keys)."
  type        = bool
  default     = true
}

variable "aks_kubelet_identity_object_id" {
  description = "Object ID of the AKS kubelet managed identity granted Storage Blob Data Contributor."
  type        = string
}

variable "additional_principal_ids" {
  description = "Optional map of additional Entra ID principal object IDs granted Storage Blob Data Contributor."
  type        = map(string)
  default     = {}
}

variable "enable_delete_lock" {
  description = "Attach an Azure CanNotDelete management lock to the Storage Account (recommended for production)."
  type        = bool
  default     = false
}

variable "tags" {
  description = "Resource tags applied to the Storage Account."
  type        = map(string)
  default     = {}
}
