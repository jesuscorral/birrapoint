terraform {
  # State lives in HCP Terraform (constitution v1.5.0, ADR-0023) in this root's own workspace
  # (one workspace per cloud and environment, for example birrapoint-aws-prod) - never committed.
  # The workspace must use the Local execution mode: HCP only stores the state, plans and applies
  # run where the AWS credentials are (`aws configure sso` on a laptop, an OIDC role in
  # deploy-aws.yml). Organization and workspace come from TF_CLOUD_ORGANIZATION and TF_WORKSPACE, so
  # nothing account-specific is committed; the API token comes from `terraform login` or
  # TF_TOKEN_app_terraform_io.
  cloud {}
}
