output "id" {
  description = "Resource ID of the Azure Storage Account."
  value       = azurerm_storage_account.this.id
}

output "name" {
  description = "Name of the Azure Storage Account."
  value       = azurerm_storage_account.this.name
}

output "primary_blob_endpoint" {
  description = "Primary Blob service endpoint URL for the Azure Storage Account."
  value       = azurerm_storage_account.this.primary_blob_endpoint
}

output "container_name" {
  description = "Name of the private Azure Blob container."
  value       = azurerm_storage_container.invoices.name
}

output "storage_config" {
  description = "Non-sensitive summary configuration of the Azure Storage Account and invoice container."
  value = {
    id                         = azurerm_storage_account.this.id
    name                       = azurerm_storage_account.this.name
    resource_group_name        = azurerm_storage_account.this.resource_group_name
    location                   = azurerm_storage_account.this.location
    account_tier               = azurerm_storage_account.this.account_tier
    account_replication_type   = azurerm_storage_account.this.account_replication_type
    account_kind               = azurerm_storage_account.this.account_kind
    min_tls_version            = azurerm_storage_account.this.min_tls_version
    public_blob_access_enabled = azurerm_storage_account.this.allow_nested_items_to_be_public
    shared_access_key_enabled  = azurerm_storage_account.this.shared_access_key_enabled
    primary_blob_endpoint      = azurerm_storage_account.this.primary_blob_endpoint
    container_name             = azurerm_storage_container.invoices.name
    container_access_type      = azurerm_storage_container.invoices.container_access_type
    versioning_enabled         = true
    soft_delete_retention_days = var.soft_delete_retention_days
    delete_lock_enabled        = var.enable_delete_lock
    tags                       = azurerm_storage_account.this.tags
  }
}
