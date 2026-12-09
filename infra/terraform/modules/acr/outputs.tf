output "id" {
  description = "Resource ID of the Azure Container Registry."
  value       = azurerm_container_registry.this.id
}

output "name" {
  description = "Name of the Azure Container Registry."
  value       = azurerm_container_registry.this.name
}

output "login_server" {
  description = "Login server FQDN of the Azure Container Registry."
  value       = azurerm_container_registry.this.login_server
}

output "acr_config" {
  description = "Non-sensitive summary configuration of the Azure Container Registry."
  value = {
    id                  = azurerm_container_registry.this.id
    name                = azurerm_container_registry.this.name
    resource_group_name = azurerm_container_registry.this.resource_group_name
    location            = azurerm_container_registry.this.location
    sku                 = azurerm_container_registry.this.sku
    admin_enabled       = azurerm_container_registry.this.admin_enabled
    login_server        = azurerm_container_registry.this.login_server
    delete_lock_enabled = var.enable_delete_lock
    tags                = azurerm_container_registry.this.tags
  }
}
