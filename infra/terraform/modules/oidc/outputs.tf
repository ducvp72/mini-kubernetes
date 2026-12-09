output "identity_id" {
  description = "Resource ID of the User-Assigned Managed Identity."
  value       = azurerm_user_assigned_identity.this.id
}

output "client_id" {
  description = "Application/Client ID used for AZURE_CLIENT_ID in GitHub Actions or Azure DevOps."
  value       = azurerm_user_assigned_identity.this.client_id
}

output "principal_id" {
  description = "Principal (Object) ID of the User-Assigned Managed Identity."
  value       = azurerm_user_assigned_identity.this.principal_id
}

output "tenant_id" {
  description = "Entra ID Tenant ID of the User-Assigned Managed Identity."
  value       = azurerm_user_assigned_identity.this.tenant_id
}

output "oidc_config" {
  description = "Non-sensitive summary configuration of the CI/CD OIDC Managed Identity."
  value = {
    id                  = azurerm_user_assigned_identity.this.id
    name                = azurerm_user_assigned_identity.this.name
    resource_group_name = azurerm_user_assigned_identity.this.resource_group_name
    location            = azurerm_user_assigned_identity.this.location
    client_id           = azurerm_user_assigned_identity.this.client_id
    principal_id        = azurerm_user_assigned_identity.this.principal_id
    tenant_id           = azurerm_user_assigned_identity.this.tenant_id
    github_oidc_subject = var.github_oidc_subject
    azdo_oidc_issuer    = var.azdo_oidc_issuer
    azdo_oidc_subject   = var.azdo_oidc_subject
    tags                = azurerm_user_assigned_identity.this.tags
  }
}
