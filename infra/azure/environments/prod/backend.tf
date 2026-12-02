terraform {
  # State lives in HCP Terraform (constitution v1.4.0) - never committed. The workspace must
  # use the Local execution mode: HCP only stores the state, plans and applies run where the Azure
  # credentials are (`az login` on a laptop, OIDC in deploy-azure.yml). Organization and workspace come
  # from TF_CLOUD_ORGANIZATION and TF_WORKSPACE (one workspace per cloud and environment, for
  # example birrapoint-azure-prod), so nothing account-specific is committed; the API token comes from
  # `terraform login` or TF_TOKEN_app_terraform_io.
  cloud {}
}
