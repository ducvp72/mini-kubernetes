output "resource_group_name" {
  description = "Staging Resource Group name."
  value       = azurerm_resource_group.this.name
}

output "aks_name" {
  description = "Staging AKS cluster name."
  value       = module.aks.name
}

output "aks_node_resource_group" {
  description = "Managed node resource group for staging AKS."
  value       = module.aks.node_resource_group
}

output "acr_login_server" {
  description = "Staging ACR login server."
  value       = module.acr.login_server
}

output "sql_server_fqdn" {
  description = "Staging Azure SQL Server FQDN."
  value       = module.azuresql.server_fqdn
}

output "sql_database_name" {
  description = "Staging Azure SQL Database name."
  value       = module.azuresql.database_name
}

output "oidc_client_id" {
  description = "Client ID for staging CI/CD OIDC login."
  value       = module.oidc.client_id
}

output "oidc_tenant_id" {
  description = "Tenant ID for staging CI/CD OIDC login."
  value       = module.oidc.tenant_id
}

output "acr_config" {
  description = "Full non-sensitive staging ACR configuration."
  value       = module.acr.acr_config
}

output "aks_config" {
  description = "Full non-sensitive staging AKS configuration."
  value       = module.aks.aks_config
}

output "sql_server_config" {
  description = "Full non-sensitive staging Azure SQL Server configuration."
  value       = module.azuresql.server_config
}

output "sql_database_config" {
  description = "Full non-sensitive staging Azure SQL Database configuration."
  value       = module.azuresql.database_config
}

output "oidc_config" {
  description = "Full non-sensitive staging CI/CD OIDC configuration."
  value       = module.oidc.oidc_config
}

output "storage_primary_blob_endpoint" {
  description = "Staging Azure Blob Storage primary endpoint URL."
  value       = module.storage.primary_blob_endpoint
}

output "storage_config" {
  description = "Full non-sensitive staging Azure Storage configuration."
  value       = module.storage.storage_config
}
