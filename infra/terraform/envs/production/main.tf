locals {
  tags = {
    environment = "production"
    project     = "mini-kubernetes"
    managed_by  = "terraform"
  }
}

resource "azurerm_resource_group" "this" {
  name     = var.resource_group_name
  location = var.location
  tags     = local.tags
}

module "acr" {
  source = "../../modules/acr"

  name                = var.acr_name
  resource_group_name = azurerm_resource_group.this.name
  location            = var.location
  sku                 = "Basic"
  enable_delete_lock  = var.enable_delete_lock
  tags                = local.tags
}

module "aks" {
  source = "../../modules/aks"

  name                = var.aks_name
  resource_group_name = azurerm_resource_group.this.name
  location            = var.aks_location
  dns_prefix          = var.aks_dns_prefix
  node_count          = var.aks_node_count
  vm_size             = var.aks_vm_size
  acr_id              = module.acr.id
  enable_monitoring   = var.enable_monitoring
  enable_delete_lock  = var.enable_delete_lock
  tags                = local.tags
}

module "azuresql" {
  source = "../../modules/azuresql"

  server_name                  = var.sql_server_name
  database_name                = var.sql_database_name
  resource_group_name          = azurerm_resource_group.this.name
  location                     = var.location
  administrator_login          = var.sql_admin_login
  administrator_login_password = var.sql_admin_password
  allowed_firewall_ips         = var.sql_allowed_firewall_ips
  enable_delete_lock           = var.enable_delete_lock
  tags                         = local.tags
}

module "oidc" {
  source = "../../modules/oidc"

  identity_name       = var.oidc_identity_name
  resource_group_name = azurerm_resource_group.this.name
  location            = var.location
  acr_id              = module.acr.id
  github_oidc_subject = var.github_oidc_subject
  azdo_oidc_issuer    = var.azdo_oidc_issuer
  azdo_oidc_subject   = var.azdo_oidc_subject
  tags                = local.tags
}

module "storage" {
  source = "../../modules/storage"

  name                           = var.storage_account_name
  resource_group_name            = azurerm_resource_group.this.name
  location                       = var.location
  container_name                 = var.storage_container_name
  soft_delete_retention_days     = var.storage_soft_delete_retention_days
  shared_access_key_enabled      = var.storage_shared_access_key_enabled
  aks_kubelet_identity_object_id = module.aks.kubelet_identity_object_id
  enable_delete_lock             = var.enable_delete_lock
  tags                           = local.tags
}
