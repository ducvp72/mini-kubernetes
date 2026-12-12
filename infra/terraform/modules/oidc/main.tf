resource "azurerm_user_assigned_identity" "this" {
  name                = var.identity_name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags
}

resource "azurerm_role_assignment" "acr_push" {
  scope                = var.acr_id
  role_definition_name = "AcrPush"
  principal_id         = azurerm_user_assigned_identity.this.principal_id
}

resource "azurerm_federated_identity_credential" "github" {
  count = var.github_oidc_subject != null ? 1 : 0

  name                      = "${var.identity_name}-github-oidc"
  user_assigned_identity_id = azurerm_user_assigned_identity.this.id
  audience                  = ["api://AzureADTokenExchange"]
  issuer                    = "https://token.actions.githubusercontent.com"
  subject                   = var.github_oidc_subject
}

resource "azurerm_federated_identity_credential" "azdo" {
  count = var.azdo_oidc_issuer != null && var.azdo_oidc_subject != null ? 1 : 0

  name                      = "${var.identity_name}-azdo-oidc"
  user_assigned_identity_id = azurerm_user_assigned_identity.this.id
  audience                  = ["api://AzureADTokenExchange"]
  issuer                    = var.azdo_oidc_issuer
  subject                   = var.azdo_oidc_subject
}
