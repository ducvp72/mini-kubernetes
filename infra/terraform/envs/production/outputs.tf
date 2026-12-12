output "resource_group_name" {
  description = "Production Resource Group name."
  value       = azurerm_resource_group.this.name
}

output "aks_name" {
  description = "Production AKS cluster name."
  value       = module.aks.name
}

output "aks_node_resource_group" {
  description = "Managed node resource group for production AKS."
  value       = module.aks.node_resource_group
}

output "acr_login_server" {
  description = "Production ACR login server."
  value       = module.acr.login_server
}

output "sql_server_fqdn" {
  description = "Production Azure SQL Server FQDN."
  value       = module.azuresql.server_fqdn
}

output "sql_database_name" {
  description = "Production Azure SQL Database name."
  value       = module.azuresql.database_name
}

output "oidc_client_id" {
  description = "Client ID for production CI/CD OIDC login."
  value       = module.oidc.client_id
}

output "oidc_tenant_id" {
  description = "Tenant ID for production CI/CD OIDC login."
  value       = module.oidc.tenant_id
}

output "acr_config" {
  description = "Full non-sensitive production ACR configuration."
  value       = module.acr.acr_config
}

output "aks_config" {
  description = "Full non-sensitive production AKS configuration."
  value       = module.aks.aks_config
}

output "sql_server_config" {
  description = "Full non-sensitive production Azure SQL Server configuration."
  value       = module.azuresql.server_config
}

output "sql_database_config" {
  description = "Full non-sensitive production Azure SQL Database configuration."
  value       = module.azuresql.database_config
}

output "oidc_config" {
  description = "Full non-sensitive production CI/CD OIDC configuration."
  value       = module.oidc.oidc_config
}

output "storage_primary_blob_endpoint" {
  description = "Production Azure Blob Storage primary endpoint URL."
  value       = module.storage.primary_blob_endpoint
}

output "storage_config" {
  description = "Full non-sensitive production Azure Storage configuration."
  value       = module.storage.storage_config
}
