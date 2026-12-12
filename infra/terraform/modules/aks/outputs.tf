output "id" {
  description = "Resource ID of the AKS cluster."
  value       = azurerm_kubernetes_cluster.this.id
}

output "name" {
  description = "Name of the AKS cluster."
  value       = azurerm_kubernetes_cluster.this.name
}

output "node_resource_group" {
  description = "Managed resource group containing AKS nodes and Standard Load Balancer."
  value       = azurerm_kubernetes_cluster.this.node_resource_group
}

output "kubelet_identity_object_id" {
  description = "Object ID of the AKS kubelet managed identity."
  value       = azurerm_kubernetes_cluster.this.kubelet_identity[0].object_id
}

output "log_analytics_workspace_id" {
  description = "Resource ID of the Log Analytics Workspace when monitoring is enabled."
  value       = var.enable_monitoring ? azurerm_log_analytics_workspace.this[0].id : null
}

output "aks_config" {
  description = "Non-sensitive summary configuration of the AKS cluster."
  value = {
    id                         = azurerm_kubernetes_cluster.this.id
    name                       = azurerm_kubernetes_cluster.this.name
    resource_group_name        = azurerm_kubernetes_cluster.this.resource_group_name
    node_resource_group        = azurerm_kubernetes_cluster.this.node_resource_group
    location                   = azurerm_kubernetes_cluster.this.location
    dns_prefix                 = azurerm_kubernetes_cluster.this.dns_prefix
    fqdn                       = azurerm_kubernetes_cluster.this.fqdn
    kubernetes_version         = azurerm_kubernetes_cluster.this.kubernetes_version
    sku_tier                   = azurerm_kubernetes_cluster.this.sku_tier
    node_count                 = var.node_count
    vm_size                    = var.vm_size
    availability_zones         = var.availability_zones
    os_disk_size_gb            = var.os_disk_size_gb
    network_plugin             = azurerm_kubernetes_cluster.this.network_profile[0].network_plugin
    network_plugin_mode        = azurerm_kubernetes_cluster.this.network_profile[0].network_plugin_mode
    monitoring_enabled         = var.enable_monitoring
    log_analytics_workspace_id = var.enable_monitoring ? azurerm_log_analytics_workspace.this[0].id : null
    delete_lock_enabled        = var.enable_delete_lock
    tags                       = azurerm_kubernetes_cluster.this.tags
  }
}
