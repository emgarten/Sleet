# Azure authentication

Sleet needs write access to the Azure Storage container that holds the feed. This page covers the ways to give it access, starting with the recommended one.

## How Sleet picks a credential

Sleet looks at two source properties:

| Settings | What Sleet uses |
| --- | --- |
| `path` set, no `connectionString` | Microsoft Entra ID, through `DefaultAzureCredential` from the Azure Identity library. Sleet takes the storage account URL from `path`. |
| `connectionString` set | The connection string, with an account key or a [shared access signature](#shared-access-signatures). `path` is optional, and is only checked against the container URL. |

Use `path` without a connection string whenever you can. Tokens from Entra ID expire on their own, and access is controlled with Azure roles instead of a shared account key.

## Microsoft Entra ID

`DefaultAzureCredential` tries these credentials in order, and uses the first one that works:

1. Environment variables for a service principal.
1. Workload identity, for example on Azure Kubernetes Service.
1. Managed identity, on Azure hosts such as virtual machines and App Service.
1. Visual Studio sign-in.
1. Azure CLI sign-in (`az login`).
1. Azure PowerShell sign-in (`Connect-AzAccount`).
1. Azure Developer CLI sign-in (`azd auth login`).

Sleet never opens a browser to sign in. See Microsoft's [credential chains](https://learn.microsoft.com/en-us/dotnet/azure/sdk/authentication/credential-chains) article for details on each credential.

sleet.json:

```json
{
  "sources": [
    {
      "name": "feed",
      "type": "azure",
      "container": "feed",
      "path": "https://myaccount.blob.core.windows.net/feed/"
    }
  ]
}
```

## Assign a data role

The identity that runs Sleet needs the **Storage Blob Data Contributor** role. This role lets Sleet read, write, and delete blobs, list the container, and take the lease that [locks the feed](locking.md).

> [!NOTE]
> The Owner and Contributor roles manage the storage account, but they don't grant access to blob data through Entra ID. Assign Storage Blob Data Contributor even if you own the account.

Assign the role on the storage account:

```bash
az role assignment create \
  --assignee <user-or-app-id> \
  --role "Storage Blob Data Contributor" \
  --scope /subscriptions/<subscription-id>/resourceGroups/my-resource-group/providers/Microsoft.Storage/storageAccounts/myaccount
```

To limit access to the feed container, add `/blobServices/default/containers/feed` to the end of the scope. The container must exist before you can assign a role on it, so create it first.

New role assignments can take a few minutes to apply. Until then, Sleet fails with a 403 `AuthorizationPermissionMismatch` error.

## Sign in on your machine

Sign in with the Azure CLI, then run Sleet in the same shell:

```bash
az login
sleet push ./nupkgs
```

A Visual Studio or Azure PowerShell sign-in also works.

## Service principal

For a build server that isn't on Azure, create a service principal (an app registration) and set these environment variables. Sleet passes them to the Azure Identity library.

| Variable | Value |
| --- | --- |
| `AZURE_TENANT_ID` | The Entra ID tenant ID. |
| `AZURE_CLIENT_ID` | The app's client ID. |
| `AZURE_CLIENT_SECRET` | A client secret for the app. |
| `AZURE_CLIENT_CERTIFICATE_PATH` | Path to a certificate, instead of a client secret. |
| `AZURE_CLIENT_CERTIFICATE_PASSWORD` | Password for the certificate, if it has one. |

Store the secret in your CI secret store. A certificate or a federated credential is safer than a client secret. For the full list of variables, see the [Azure Identity README](https://github.com/Azure/azure-sdk-for-net/blob/main/sdk/identity/Azure.Identity/README.md#environment-variables).

## Managed identity

When Sleet runs on an Azure host with a managed identity, such as a virtual machine or a self-hosted build agent, no secrets are needed. Assign the role to the managed identity.

For a user-assigned managed identity, set `AZURE_CLIENT_ID` to the identity's client ID so Sleet uses the right one.

## CI systems

- GitHub Actions: sign in with `azure/login` and OpenID Connect, then run Sleet in a later step. See [GitHub Actions to Azure with OIDC](ci-server.md#github-actions-to-azure-with-oidc), and [set up Azure](github-actions.md#set-up-azure) to create a managed identity that trusts GitHub.
- Azure Pipelines: run Sleet inside an `AzureCLI@2` task with an Azure Resource Manager service connection. See [Azure Pipelines](ci-server.md#azure-pipelines-to-azure-with-a-service-connection).

## Connection strings

A connection string with an account key also works. The key gives full access to the whole storage account, and it doesn't expire, so use it only when Entra ID isn't an option. A [shared access signature](#shared-access-signatures) can limit access to the feed container instead.

```text
DefaultEndpointsProtocol=https;AccountName=myaccount;AccountKey=<account-key>;EndpointSuffix=core.windows.net
```

Don't put the key in a file that is checked in. Use one of these instead:

- A [token](client-settings.md#tokens) in `sleet.json`, such as `"connectionString": "$AZURE_STORAGE_CONNECTION_STRING$"`.
- The `SLEET_FEED_CONNECTIONSTRING` [environment variable](environment-variables.md#feed-variables) with `--config none`.

With an account key, Sleet logs a warning at the `detailed` verbosity level. You can ignore it if you chose this option on purpose.

## Shared access signatures

A shared access signature (SAS) is a token that gives limited access to storage until it expires. Put the SAS in a connection string with the storage account's blob endpoint:

```text
BlobEndpoint=https://myaccount.blob.core.windows.net/;SharedAccessSignature=<sas-token>
```

The SAS token is the query string of a SAS URL, without the `?`. Sleet keeps the SAS out of the feed files and its logs. Don't add the SAS to `path`, because Sleet writes `path` into the feed files. Sleet rejects a `path` with a query.

These kinds of SAS work:

| SAS | Resource | Signed with | Can create the container |
| --- | --- | --- | --- |
| User delegation SAS | The feed container (`sr=c`) | Entra ID | No |
| Service SAS | The feed container (`sr=c`) | Account key | No |
| Account SAS | The blob service (`ss=b`), with container and object resource types (`srt=co`) | Account key | Yes |

Give the SAS read, write, delete, and list permissions (`sp=rwdl`). Sleet only lists blobs for `destroy` and `recreate`.

A SAS for the container can't create it, so create the container before the first `push` or `init`. Choose its access level when you create it, since Sleet doesn't change the level of an existing container. See [push packages](feed-type-azure.md#push-packages).

Prefer a user delegation SAS. It's valid for 7 days at most, and it works when the storage account doesn't allow Shared Key access. It can't grant more than the role of the identity that creates it, so that identity needs Storage Blob Data Contributor.

The identity also needs permission to get the user delegation key that signs the SAS, and Azure only accepts that permission on the storage account or a broader scope, such as the resource group. Storage Blob Data Contributor on the storage account includes it. If you [limited the role to the container](#assign-a-data-role), also assign the **Storage Blob Delegator** role on the storage account.

Create the SAS with the Azure CLI after `az login`:

```bash
az storage container generate-sas \
  --account-name myaccount \
  --name feed \
  --permissions rwdl \
  --expiry <expiry> \
  --auth-mode login \
  --as-user \
  --https-only \
  --output tsv
```

Set `<expiry>` to a UTC time in the format `YYYY-MM-DDTHH:MMZ`. The command prints the SAS token.

Keep the SAS out of files that are checked in, the same as an account key. This `sleet.json` reads it from the `FEED_SAS` environment variable with a [token](client-settings.md#tokens):

```json
{
  "sources": [
    {
      "name": "feed",
      "type": "azure",
      "container": "feed",
      "connectionString": "BlobEndpoint=https://myaccount.blob.core.windows.net/;SharedAccessSignature=$FEED_SAS$"
    }
  ]
}
```

The SAS only lets Sleet write the feed. It doesn't change how NuGet reads the feed, see [private feeds](private-feeds.md).

## Local testing with Azurite

[Azurite](https://learn.microsoft.com/en-us/azure/storage/common/storage-use-azurite) is a local emulator for Azure Storage. Use the `UseDevelopmentStorage=true` connection string to point Sleet at it:

```json
{
  "sources": [
    {
      "name": "test",
      "type": "azure",
      "container": "feed",
      "connectionString": "UseDevelopmentStorage=true"
    }
  ]
}
```

## Troubleshooting

| Error | Fix |
| --- | --- |
| `AuthorizationPermissionMismatch` or `This request is not authorized to perform this operation using this permission.` | The identity is missing Storage Blob Data Contributor, or the role assignment hasn't applied yet. With a SAS, the SAS is missing a [permission](#shared-access-signatures). |
| `AuthenticationFailed` or `Server failed to authenticate the request.` | The account key or SAS is wrong, or the SAS expired or isn't valid yet. Create a new SAS. |
| `KeyBasedAuthenticationNotPermitted` | The storage account doesn't allow Shared Key access, so account keys, service SAS, and account SAS don't work. Use Entra ID or a user delegation SAS. |
| `DefaultAzureCredential failed to retrieve a token` | No credential in the chain could sign in. Run `az login`, or set the service principal variables. |
| `Missing connectionString for azure account.` | Set `path`, or remove the empty `connectionString` property. |
| `Invalid connectionString for azure account.` | The connection string is still the placeholder that `create-config` wrote before Sleet 8.0. Remove it and use `path`, or fill it in. |
| `Invalid feed path. Azure container ... does not match the provided URI` | `path` must start with the container URL, for example `https://myaccount.blob.core.windows.net/feed/`. |
| `Invalid path for azure account. The path can't contain a query` | Remove the SAS from `path`, and put it in the connection string. See [shared access signatures](#shared-access-signatures). |
| `Unable to create container ... the credentials don't have permission to create containers` | Create the container, or use credentials that can create it. See [unable to create an Azure container](troubleshooting.md#unable-to-create-an-azure-container). |
| `PublicAccessNotPermitted` | The storage account doesn't allow anonymous access, so Sleet can't create the container with anonymous read access. See [allow anonymous read access](feed-type-azure.md#allow-anonymous-read-access). To keep the feed private instead, create the container yourself. See [keep the storage private](private-feeds.md#keep-the-storage-private). |

For other problems, see [troubleshooting](troubleshooting.md).
