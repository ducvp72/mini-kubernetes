variable "identity_name" {
  description = "User-Assigned Managed Identity name for CI/CD OIDC push access."
  type        = string
}

variable "resource_group_name" {
  description = "Target Resource Group name."
  type        = string
}

variable "location" {
  description = "Azure region for the Managed Identity."
  type        = string
}

variable "acr_id" {
  description = "Resource ID of the ACR to grant AcrPush access."
  type        = string
}

variable "github_oidc_subject" {
  description = "Optional GitHub Actions OIDC subject claim (e.g., repo:ducvp72/mini-kubernetes:environment:staging). Set null to omit."
  type        = string
  default     = null
}

variable "azdo_oidc_issuer" {
  description = "Optional Azure DevOps Workload Identity Federation issuer URL (e.g., https://vstoken.dev.azure.com/<org-guid>). Set null to omit."
  type        = string
  default     = null
}

variable "azdo_oidc_subject" {
  description = "Optional Azure DevOps Workload Identity Federation subject claim (e.g., sc://<org>/<project>/<service-connection>). Set null to omit."
  type        = string
  default     = null
}

variable "tags" {
  description = "Resource tags applied to the Managed Identity."
  type        = map(string)
  default     = {}
}
