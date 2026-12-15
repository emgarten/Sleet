# Publish with GitHub Actions

This guide sets up a GitHub Actions workflow that pushes your packages to a Sleet feed for every commit to `main`. The workflow signs in to Azure or AWS with OpenID Connect (OIDC), so GitHub doesn't store any storage keys or passwords.

For shorter examples and other CI systems, see [Publish from CI](ci-server.md).

## How it works

```mermaid
flowchart LR
    A[Push to main] --> B[build job]
    B -->|packages artifact| C[publish job]
    C -->|GitHub OIDC token| D[Azure or AWS]
    D -->|short-lived credentials| E[sleet push]
    E --> F[(Feed)]
```

1. A push to `main` starts the workflow. The build job builds, tests, and packs your code, then uploads the packages as an artifact.
1. The publish job starts after the build job passes. It downloads the packages, and doesn't check out or run your code.
1. The publish job gets an OIDC token from GitHub, and exchanges it for short-lived Azure or AWS credentials. Azure and AWS only accept tokens from jobs that use the `sleet-feed` GitHub environment, and only `main` can use that environment.
1. Sleet pushes the packages to the feed.

## Best practices

The setup in this guide follows these practices:

- Sign in with OIDC. GitHub stores no keys, and the credentials expire on their own.
- Use a GitHub environment that only `main` can use, so pull requests and other branches can't get credentials for the feed.
- Give the workflow access to the feed's container or bucket only.
- Build and publish in separate jobs. The job that has the credentials doesn't run your build or tests.
- Run one publish at a time, and don't cancel a publish that has started.
- Pin the major version of Sleet.

Also consider these:

- Protect `main` with a [ruleset](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets) that requires pull requests, because every commit to `main` is published.
- Pin actions to a full commit SHA. See [using third-party actions](https://docs.github.com/en/actions/reference/security/secure-use#using-third-party-actions).
- Turn on [retention](retention.md), so the feed doesn't keep every build.

## Prerequisites

- A .NET project that you pack with `dotnet pack`.
- Admin access to the GitHub repository.
- The [GitHub CLI](https://cli.github.com/), signed in with `gh auth login`. You can use the GitHub website instead.
- For Azure, the [Azure CLI](https://learn.microsoft.com/en-us/cli/azure/install-azure-cli), signed in with `az login`, and permission to create resources and assign roles in a resource group.
- For AWS, the [AWS CLI](https://docs.aws.amazon.com/cli/latest/userguide/getting-started-install.html), with permission to create IAM roles and S3 buckets.

The commands are for bash on Linux, macOS, or WSL. Replace `OWNER/REPO` with your repository, such as `octo-org/octo-repo`.

## Create the GitHub environment

An [environment](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) holds the feed's secrets, and its deployment branch rule lets only jobs from `main` use it. This guide names it `sleet-feed`.

On the GitHub website:

1. In the repository, open **Settings** > **Environments**, and select **New environment**.
1. Enter `sleet-feed`, and select **Configure environment**.
1. In the **Deployment branches** dropdown, select **Selected branches and tags**.
1. Select **Add deployment branch or tag rule**, set **Ref type** to **Branch**, enter `main`, and select **Add rule**.

Or with the GitHub CLI:

```bash
gh api --method PUT repos/OWNER/REPO/environments/sleet-feed \
  -F "deployment_branch_policy[protected_branches]=false" \
  -F "deployment_branch_policy[custom_branch_policies]=true"

gh api --method POST repos/OWNER/REPO/environments/sleet-feed/deployment-branch-policies \
  -f name=main -f type=branch
```

You add the secrets after you set up Azure or AWS.

> [!NOTE]
> GitHub Free supports environments only in public repositories. Private repositories need GitHub Pro, Team, or Enterprise. Otherwise, see [private repositories on GitHub Free](#private-repositories-on-github-free).

### Find the OIDC subject

Azure and AWS trust a GitHub token only when its subject matches the subject that you register with them. For a job that uses the `sleet-feed` environment, the default subject is:

```text
repo:OWNER/REPO:environment:sleet-feed
```

Check the subject format of your repository:

```bash
gh api repos/OWNER/REPO/actions/oidc/customization/sub
```

```json
{"use_default":true,"use_immutable_subject":false,"sub_claim_prefix":"repo:octo-org/octo-repo"}
```

If `use_default` is `true`, the subject is `sub_claim_prefix` followed by `:environment:sleet-feed`. Copy it exactly, because the match is case-sensitive. If `use_default` is `false`, the repository uses a custom subject template. See [customizing the subject claims](https://docs.github.com/en/actions/reference/security/oidc#customizing-the-subject-claims-for-an-organization-or-repository).

Repositories that are created, renamed, or transferred after July 15, 2026, and repositories that opt in, use [immutable subject claims](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims). These include the owner and repository IDs, such as `repo:octo-org@123456/octo-repo@456789:environment:sleet-feed`.

If you rename or transfer the repository later, its subject changes. Update the subject in Azure or AWS, or the workflow can't sign in.

## Set up Azure

This section creates a storage account and container, a managed identity that the workflow signs in as, and the GitHub secrets. A user-assigned managed identity doesn't need permission to create app registrations in Entra ID, and it has no client secret to manage.

The examples use the storage account `myaccount`, the container `feed`, and the resource group `my-resource-group`.

### Prepare the storage account

Create a storage account with secure settings:

```bash
az storage account create \
  --name myaccount \
  --resource-group my-resource-group \
  --kind StorageV2 \
  --sku Standard_LRS \
  --access-tier Hot \
  --https-only true \
  --min-tls-version TLS1_2 \
  --allow-shared-key-access false \
  --allow-blob-public-access true
```

For an existing account, run `az storage account update --name myaccount --resource-group my-resource-group` with the last four options.

| Option | Effect |
| --- | --- |
| `--https-only true` | Rejects requests over plain HTTP. |
| `--min-tls-version TLS1_2` | Rejects TLS 1.0 and 1.1. |
| `--allow-shared-key-access false` | Turns off the account keys, so every client must sign in with Entra ID. There's no key to leak. |
| `--allow-blob-public-access true` | Lets containers allow anonymous reads, which NuGet needs for a public feed. See [allow anonymous read access](feed-type-azure.md#allow-anonymous-read-access). For a private feed, use `false` and see [private feeds](private-feeds.md). |

> [!NOTE]
> With Shared Key turned off, connection strings with an account key stop working, and so do shared access signatures signed with a key. Other tools must sign in with Entra ID too, for example `az storage blob` commands with `--auth-mode login`. If something else uses the account keys, move it to Entra ID first, or leave Shared Key on.

### Create the container

Create the container yourself, so that you choose its access level and can give the identity a role on the container alone:

```bash
az storage container-rm create \
  --storage-account myaccount \
  --resource-group my-resource-group \
  --name feed \
  --public-access blob
```

The `blob` level lets anyone read a file whose URL they know, which is all that NuGet needs, but not list the container. For a private feed, use `off`. This command works through Azure Resource Manager, so it works with Shared Key turned off.

### Create the managed identity

Create the identity, then add a federated credential that trusts GitHub tokens from the `sleet-feed` environment. Use the subject from [find the OIDC subject](#find-the-oidc-subject):

```bash
az identity create \
  --name sleet-publisher \
  --resource-group my-resource-group

az identity federated-credential create \
  --name github-sleet-feed \
  --identity-name sleet-publisher \
  --resource-group my-resource-group \
  --issuer https://token.actions.githubusercontent.com \
  --subject repo:OWNER/REPO:environment:sleet-feed \
  --audiences api://AzureADTokenExchange
```

Give the identity the Storage Blob Data Contributor role on the container, and nothing else:

```bash
PRINCIPAL_ID=$(az identity show --name sleet-publisher --resource-group my-resource-group --query principalId --output tsv)
ACCOUNT_ID=$(az storage account show --name myaccount --resource-group my-resource-group --query id --output tsv)

az role assignment create \
  --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role "Storage Blob Data Contributor" \
  --scope "$ACCOUNT_ID/blobServices/default/containers/feed"
```

To assign roles, you need the Owner, User Access Administrator, or Role Based Access Control Administrator role on the storage account or above it. See [assign a data role](auth-azure.md#assign-a-data-role) for what the role allows.

### Add the Azure secrets

Save the identity's client ID and tenant ID as secrets in the environment:

```bash
gh secret set AZURE_CLIENT_ID --env sleet-feed --repo OWNER/REPO \
  --body "$(az identity show --name sleet-publisher --resource-group my-resource-group --query clientId --output tsv)"

gh secret set AZURE_TENANT_ID --env sleet-feed --repo OWNER/REPO \
  --body "$(az identity show --name sleet-publisher --resource-group my-resource-group --query tenantId --output tsv)"
```

The IDs aren't credentials, but secrets keep them out of the workflow file and the logs. On the GitHub website, add them on the environment's page under **Environment secrets**, with **Add environment secret**.

## Set up Amazon S3

This section creates the bucket, an IAM role that the workflow assumes, and the GitHub secret. The examples use the bucket `my-bucket-feed` in `us-west-2`, and the AWS account `123456789012`.

### Create the bucket

Create the bucket yourself, as shown in [create the bucket yourself](feed-type-s3.md#create-the-bucket-yourself). The role then only needs access to the files in the bucket, not permission to create buckets and change their policies. To keep the bucket private, see [keep the bucket private with CloudFront](feed-type-s3.md#keep-the-bucket-private-with-cloudfront).

### Add GitHub as an identity provider

Each AWS account needs one IAM OIDC identity provider for GitHub. Check whether yours has one:

```bash
aws iam list-open-id-connect-providers
```

If no ARN ends with `oidc-provider/token.actions.githubusercontent.com`, create the provider:

```bash
aws iam create-open-id-connect-provider \
  --url https://token.actions.githubusercontent.com \
  --client-id-list sts.amazonaws.com
```

### Create the IAM role

Save the trust policy as `trust-policy.json`, with your account ID and the subject from [find the OIDC subject](#find-the-oidc-subject):

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Principal": {
        "Federated": "arn:aws:iam::123456789012:oidc-provider/token.actions.githubusercontent.com"
      },
      "Action": "sts:AssumeRoleWithWebIdentity",
      "Condition": {
        "StringEquals": {
          "token.actions.githubusercontent.com:aud": "sts.amazonaws.com",
          "token.actions.githubusercontent.com:sub": "repo:OWNER/REPO:environment:sleet-feed"
        }
      }
    }
  ]
}
```

`StringEquals` on `sub` lets only jobs that use the `sleet-feed` environment assume the role. Don't use `StringLike` with a wildcard such as `repo:OWNER/REPO:*`, which matches every branch and pull request in the repository.

Save the permissions as `feed-policy.json`. This is the [publishing policy](auth-aws.md#iam-policy-for-publishing), which lets Sleet read, write, delete, and list files in the bucket:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Sid": "SleetObjectAccess",
      "Effect": "Allow",
      "Action": [
        "s3:GetObject",
        "s3:PutObject",
        "s3:DeleteObject",
        "s3:AbortMultipartUpload"
      ],
      "Resource": "arn:aws:s3:::my-bucket-feed/*"
    },
    {
      "Sid": "SleetBucketList",
      "Effect": "Allow",
      "Action": [
        "s3:ListBucket"
      ],
      "Resource": "arn:aws:s3:::my-bucket-feed"
    }
  ]
}
```

Add `s3:PutObjectAcl` to the first statement only if your feed sets `acl`.

Create the role, and add the policy to it:

```bash
aws iam create-role \
  --role-name sleet-publisher \
  --assume-role-policy-document file://trust-policy.json

aws iam put-role-policy \
  --role-name sleet-publisher \
  --policy-name sleet-feed \
  --policy-document file://feed-policy.json
```

### Add the AWS secret

Save the role ARN as a secret in the environment:

```bash
gh secret set AWS_ROLE_TO_ASSUME --env sleet-feed --repo OWNER/REPO \
  --body "$(aws iam get-role --role-name sleet-publisher --query Role.Arn --output text)"
```

## Create the workflow

This workflow builds and tests every push and pull request, and publishes the builds of `main` to an Azure feed. Save it as `.github/workflows/build.yml`:

```yaml
name: build

on:
  push:
    branches: [main]
  pull_request:
    branches: [main]

permissions:
  contents: read

concurrency:
  group: ${{ github.workflow }}-${{ github.event.pull_request.number || github.ref }}
  cancel-in-progress: ${{ github.event_name == 'pull_request' }}

jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
        with:
          persist-credentials: false

      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: 10.0.x

      - name: Test
        run: dotnet test --configuration Release

      - name: Pack
        run: dotnet pack --configuration Release --output artifacts/packages

      - name: Upload packages
        if: github.event_name == 'push' && github.ref == 'refs/heads/main'
        uses: actions/upload-artifact@v7
        with:
          name: packages
          path: artifacts/packages/*.nupkg
          if-no-files-found: error
          retention-days: 7

  publish:
    needs: build
    if: github.event_name == 'push' && github.ref == 'refs/heads/main'
    runs-on: ubuntu-latest
    timeout-minutes: 30
    environment:
      name: sleet-feed
      url: https://myaccount.blob.core.windows.net/feed/index.html
    permissions:
      id-token: write
    steps:
      - name: Download packages
        uses: actions/download-artifact@v8
        with:
          name: packages
          path: packages

      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: 10.0.x

      - name: Install Sleet
        run: dotnet tool install sleet --tool-path tools --version "8.*"

      - name: Azure login
        uses: azure/login@v3
        with:
          client-id: ${{ secrets.AZURE_CLIENT_ID }}
          tenant-id: ${{ secrets.AZURE_TENANT_ID }}
          allow-no-subscriptions: true

      - name: Push to the feed
        run: tools/sleet push packages --skip-existing --config none
        env:
          SLEET_FEED_TYPE: azure
          SLEET_FEED_CONTAINER: feed
          SLEET_FEED_PATH: https://myaccount.blob.core.windows.net/feed/
```

What each part does:

- `permissions` gives the jobs read-only access to the repository. The publish job replaces it with `id-token: write`, which lets the job request an OIDC token. It doesn't need `contents: read`, because it doesn't check out the repository.
- `persist-credentials: false` keeps the GitHub token out of the checked-out repository, where your build and tests could read it.
- The test and pack steps are examples. Replace them with your own build. The publish job pushes every `.nupkg` file that the build job uploads.
- The build job uploads the packages only for pushes to `main`. The publish job runs only for those pushes, after the build job passes.
- `environment` gives the publish job the `sleet-feed` secrets, and the token subject that Azure trusts. `url` adds a link to the feed's [package gallery](gallery.md) to the run.
- `concurrency` runs one workflow run at a time for each branch. A newer run on `main` doesn't cancel the one in progress, so a publish isn't stopped halfway. When several runs are waiting, GitHub cancels all but the newest, so the newest build is published and the builds in between are skipped. For pull requests, a new commit cancels the older run.
- `timeout-minutes: 30` stops a stuck publish. The default is 360 minutes.
- `--version "8.*"` pins the major version of Sleet. See [pin a version in CI](install.md#pin-a-version-in-ci).
- `azure/login` runs right before the push, because the GitHub token that it signs in with expires after a few minutes. `allow-no-subscriptions: true` lets it sign in, although the identity has no access to a subscription.
- `sleet push` adds the packages to the feed. If the container or bucket doesn't have a feed yet, the first push creates one, so you don't need to run `sleet init`.
- The push doesn't replace a package version that's already on the feed. `--skip-existing` skips those packages instead of failing, so a rerun succeeds. A build adds packages only if their versions aren't on the feed yet.
- `--config none` makes Sleet use only the `SLEET_FEED_*` variables, and ignore any `sleet.json` file.

If other workflows push to the same feed, Sleet's [lock](locking.md) makes them take turns.

### Publish to Amazon S3

For an S3 feed, change the environment `url` to `https://my-bucket-feed.s3.us-west-2.amazonaws.com/index.html`, and replace the last two steps of the publish job with these:

```yaml
      - name: AWS login
        uses: aws-actions/configure-aws-credentials@v6
        with:
          role-to-assume: ${{ secrets.AWS_ROLE_TO_ASSUME }}
          aws-region: us-west-2

      - name: Push to the feed
        run: |
          tools/sleet unlock --older-than 120 --config none
          tools/sleet push packages --skip-existing --config none
        env:
          SLEET_FEED_TYPE: s3
          SLEET_FEED_BUCKETNAME: my-bucket-feed
          SLEET_FEED_REGION: us-west-2
          SLEET_FEED_PATH: https://my-bucket-feed.s3.us-west-2.amazonaws.com/
```

`configure-aws-credentials` assumes the role, and exports temporary credentials as `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, and `AWS_SESSION_TOKEN`, which Sleet uses. By default, they last one hour.

The S3 feed lock is a file. If a job is canceled while it holds the lock, the file stays, and later pushes wait for it. `unlock --older-than 120` removes the lock only if it's more than 2 hours old. That's longer than the job timeout, so it can't remove the lock of a publish from this workflow that's still running. See [Amazon S3 locks](locking.md#amazon-s3-locks). Azure locks expire on their own, so the Azure workflow doesn't need this.

## Private repositories on GitHub Free

GitHub Free doesn't support environments in private repositories. To publish without one:

1. Remove `environment` from the publish job.
1. Save the secrets in the repository instead. Run the `gh secret set` commands without `--env sleet-feed`.
1. In the federated credential or the trust policy, use the `sub_claim_prefix` from [find the OIDC subject](#find-the-oidc-subject), followed by `:ref:refs/heads/main`. For example:

```text
repo:OWNER/REPO:ref:refs/heads/main
```

> [!WARNING]
> This subject matches every job on `main` that has `id-token: write`, in any workflow, including manual and scheduled runs. Give `id-token: write` only to the publish job, protect `main`, and review changes to workflows.

## Troubleshooting

| Problem | Fix |
| --- | --- |
| `Failed to fetch federated token from GitHub. Please make sure to give write permissions to id-token in the workflow.` | Add `id-token: write` to the publish job's `permissions`. |
| ``It looks like you might be trying to authenticate with OIDC. Did you mean to set the `id-token` permission?`` | Add `id-token: write` to the publish job's `permissions`. |
| `Ensure 'subscription-id' is supplied or 'allow-no-subscriptions' is 'true'.` | Add `allow-no-subscriptions: true` to the `azure/login` step. |
| `AADSTS700213: No matching federated identity record found for presented assertion subject` | The token's subject doesn't match the federated credential. Compare the `subject claim` that `azure/login` logs with the credential's subject. The match is case-sensitive. |
| `AADSTS700024: Client assertion is not within its valid time range` | The GitHub token expired before Sleet used it. Run `azure/login` right before the push step. |
| 403 `AuthorizationPermissionMismatch` | The identity doesn't have Storage Blob Data Contributor on the container, or the role assignment is still being applied. Check the role's scope, and wait a few minutes. |
| `Could not assume role with OIDC: Not authorized to perform sts:AssumeRoleWithWebIdentity` | The trust policy doesn't match the token. Check the subject with [find the OIDC subject](#find-the-oidc-subject), and the provider ARN and audience in the trust policy. AWS CloudTrail records the failed `AssumeRoleWithWebIdentity` call. |
| The push logs `Skip existing package` and the feed doesn't change | That version is already on the feed, and Sleet doesn't replace it. Each build needs a version that isn't on the feed yet. |
| `Waiting to obtain feed lock` on an S3 feed | A canceled job left the lock. Run `unlock` before the push, as in [publish to Amazon S3](#publish-to-amazon-s3), or see [remove a stuck lock](locking.md#remove-a-stuck-lock). |
| NuGet doesn't show the new version | NuGet caches the feed for about 30 minutes. See [see new versions right away](consume-feed.md#see-new-versions-right-away). |

## Next steps

- [Package retention](retention.md)
- [Feed locking](locking.md)
- [Azure authentication](auth-azure.md)
- [AWS authentication](auth-aws.md)
- [Use a feed with NuGet](consume-feed.md)
- [Publish from CI](ci-server.md)
