resource "azurerm_container_registry" "this" {
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  sku                 = var.sku
  admin_enabled       = false
  tags                = var.tags
}

resource "azurerm_management_lock" "this" {
  count = var.enable_delete_lock ? 1 : 0

  name       = "${var.name}-cannot-delete"
  scope      = azurerm_container_registry.this.id
  lock_level = "CanNotDelete"
  notes      = "Prevents accidental deletion of the Azure Container Registry."
}
