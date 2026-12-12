variable "server_name" {
  description = "Globally unique Azure SQL logical server name."
  type        = string
}

variable "database_name" {
  description = "Azure SQL Database name."
  type        = string
}

variable "resource_group_name" {
  description = "Target Resource Group name."
  type        = string
}

variable "location" {
  description = "Azure region for Azure SQL Server and Database."
  type        = string
}

variable "administrator_login" {
  description = "Azure SQL Server administrator login."
  type        = string
}

variable "administrator_login_password" {
  description = "Azure SQL Server administrator password."
  type        = string
  sensitive   = true
}

variable "sku_name" {
  description = "Azure SQL Database SKU (Serverless General Purpose GP_S_Gen5_2)."
  type        = string
  default     = "GP_S_Gen5_2"
}

variable "min_capacity" {
  description = "Minimum Serverless vCore capacity before auto-pause."
  type        = number
  default     = 0.5
}

variable "auto_pause_delay_in_minutes" {
  description = "Idle minutes before Serverless DB auto-pauses (minimum 60)."
  type        = number
  default     = 60
}

variable "max_size_gb" {
  description = "Maximum database storage size in GB."
  type        = number
  default     = 32
}

variable "allowed_firewall_ips" {
  description = "Explicit IPv4 firewall allow-list (e.g., admin workstation IP and AKS outbound IP). Never enable AllowAllWindowsAzureIps (0.0.0.0)."
  type = map(object({
    start_ip = string
    end_ip   = string
  }))
  default = {}
}

variable "enable_delete_lock" {
  description = "Attach an Azure CanNotDelete management lock to the SQL database (recommended for production)."
  type        = bool
  default     = false
}

variable "tags" {
  description = "Resource tags applied to Azure SQL resources."
  type        = map(string)
  default     = {}
}
