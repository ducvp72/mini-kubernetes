variable "name" {
  description = "Globally unique Azure Container Registry name (alphanumeric only)."
  type        = string
}

variable "resource_group_name" {
  description = "Target Resource Group name."
  type        = string
}

variable "location" {
  description = "Azure region for the ACR."
  type        = string
}

variable "sku" {
  description = "ACR SKU tier (Basic, Standard, Premium)."
  type        = string
  default     = "Basic"
}

variable "enable_delete_lock" {
  description = "Attach an Azure CanNotDelete management lock to the ACR (recommended for production)."
  type        = bool
  default     = false
}

variable "tags" {
  description = "Resource tags applied to the ACR."
  type        = map(string)
  default     = {}
}
