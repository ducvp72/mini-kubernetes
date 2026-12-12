output "server_id" {
  description = "Resource ID of the Azure SQL Server."
  value       = azurerm_mssql_server.this.id
}

output "server_name" {
  description = "Name of the Azure SQL Server."
  value       = azurerm_mssql_server.this.name
}

output "server_fqdn" {
  description = "Fully qualified domain name of the Azure SQL Server."
  value       = azurerm_mssql_server.this.fully_qualified_domain_name
}

output "database_id" {
  description = "Resource ID of the Azure SQL Database."
  value       = azurerm_mssql_database.this.id
}

output "database_name" {
  description = "Name of the Azure SQL Database."
  value       = azurerm_mssql_database.this.name
}

output "server_config" {
  description = "Non-sensitive summary configuration of the Azure SQL Server."
  value = {
    id                            = azurerm_mssql_server.this.id
    name                          = azurerm_mssql_server.this.name
    resource_group_name           = azurerm_mssql_server.this.resource_group_name
    location                      = azurerm_mssql_server.this.location
    version                       = azurerm_mssql_server.this.version
    fqdn                          = azurerm_mssql_server.this.fully_qualified_domain_name
    administrator_login           = azurerm_mssql_server.this.administrator_login
    minimum_tls_version           = azurerm_mssql_server.this.minimum_tls_version
    public_network_access_enabled = azurerm_mssql_server.this.public_network_access_enabled
    firewall_rule_names           = keys(azurerm_mssql_firewall_rule.allowed)
    tags                          = azurerm_mssql_server.this.tags
  }
}

output "database_config" {
  description = "Non-sensitive summary configuration of the Azure SQL Database."
  value = {
    id                          = azurerm_mssql_database.this.id
    name                        = azurerm_mssql_database.this.name
    server_id                   = azurerm_mssql_database.this.server_id
    sku_name                    = azurerm_mssql_database.this.sku_name
    min_capacity                = azurerm_mssql_database.this.min_capacity
    auto_pause_delay_in_minutes = azurerm_mssql_database.this.auto_pause_delay_in_minutes
    max_size_gb                 = azurerm_mssql_database.this.max_size_gb
    zone_redundant              = azurerm_mssql_database.this.zone_redundant
    delete_lock_enabled         = var.enable_delete_lock
    tags                        = azurerm_mssql_database.this.tags
  }
}
