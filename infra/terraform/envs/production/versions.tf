terraform {
  required_version = ">= 1.6.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
  }

  # Remote Azure Storage state backend (uncomment once a state storage account is provisioned):
  # backend "azurerm" {
  #   resource_group_name  = "rg-mini-k8s-tfstate"
  #   storage_account_name = "<unique-tfstate-storage-account>"
  #   container_name       = "tfstate"
  #   key                  = "production.terraform.tfstate"
  #   use_oidc             = true
  # }
}
