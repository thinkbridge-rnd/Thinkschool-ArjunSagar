// Deploys QuotesApi into the EXISTING resource group (thinkschool-rg) and the EXISTING Container Apps environment (thinkschool-env).
// Creates only: one Basic container registry (admin user disabled), one user-assigned managed identity, the AcrPull role
// assignment for that identity, an AcrPush assignment for the deploying user, and one container app.
// Task 5 adds: a Key Vault Secrets User assignment (module, scoped to one secret of the existing vault) and Application Insights settings.
targetScope = 'resourceGroup'

@description('azd environment name; used to tag resources.')
param environmentName string

param location string = resourceGroup().location

@description('Existing Container Apps environment in this resource group.')
param containerAppsEnvironmentName string = 'thinkschool-env'

@description('Object id of the user running azd; receives AcrPush so azd can push the image. Empty to skip.')
param principalId string = ''

@secure()
@description('Base64 HS256 signing key (>= 32 bytes). Stored only as a Container Apps secret; never committed or baked into the image.')
param jwtSigningKey string

@description('Container image to run. No default on purpose: main.parameters.json passes SERVICE_API_IMAGE_NAME (set by azd deploy), so a re-provision can never replace QuotesApi with a placeholder.')
param containerImage string

@description('Exports telemetry to the existing Application Insights resource (connection string read from Key Vault at startup). OTLP/Jaeger export stays off either way.')
@allowed([ 'true', 'false' ])
param azureMonitorEnabled string = 'false'

@description('Existing Key Vault (in another resource group) holding the Application Insights connection string secret.')
param keyVaultName string = 'kv-quotesapi-aafjv'
param keyVaultResourceGroup string = 'rg-quotesapi-task6'
param connectionStringSecretName string = 'ApplicationInsights-ConnectionString'

var tags = { 'azd-env-name': environmentName }
var token = uniqueString(resourceGroup().id, environmentName)

var acrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d'
var acrPushRoleId = '8311e382-0749-4cb8-b61a-304f252e45ec'

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: containerAppsEnvironmentName
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'acrquotesapi${token}'
  location: location
  tags: tags
  sku: { name: 'Basic' }
  properties: {
    adminUserEnabled: false
    anonymousPullEnabled: false
    publicNetworkAccess: 'Enabled'
  }
}

resource pullIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-quotesapi-${token}'
  location: location
  tags: tags
}

resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, pullIdentity.id, acrPullRoleId)
  scope: registry
  properties: {
    principalId: pullIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPullRoleId)
  }
}

resource acrPush 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(principalId)) {
  name: guid(registry.id, principalId, acrPushRoleId)
  scope: registry
  properties: {
    principalId: principalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPushRoleId)
  }
}

// Lets the app identity read only the one secret it needs (Key Vault Secrets User, scoped to that secret).
module keyVaultAccess 'key-vault-access.bicep' = {
  name: 'key-vault-access'
  scope: resourceGroup(keyVaultResourceGroup)
  params: {
    keyVaultName: keyVaultName
    secretName: connectionStringSecretName
    principalId: pullIdentity.properties.principalId
  }
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'quotesapi'
  location: location
  tags: union(tags, { 'azd-service-name': 'api' })
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${pullIdentity.id}': {} }
  }
  dependsOn: [ acrPull, keyVaultAccess ]
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      registries: [
        {
          server: registry.properties.loginServer
          identity: pullIdentity.id
        }
      ]
      secrets: [
        { name: 'jwt-signing-key', value: jwtSigningKey }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: containerImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: [
            // SQLite on the container's ephemeral disk: data is lost on restart, scale-to-zero and new revisions.
            { name: 'Database__Provider', value: 'Sqlite' }
            { name: 'ConnectionStrings__DefaultConnection', value: 'Data Source=/tmp/quotes.db' }
            // Application Insights: the connection string is read from Key Vault by the app with the user-assigned identity
            // (its client id must be explicit because the app has no system-assigned identity). It is never set as an env var here.
            { name: 'Azure__Enabled', value: azureMonitorEnabled }
            { name: 'Azure__KeyVaultUri', value: 'https://${keyVaultName}${az.environment().suffixes.keyvaultDns}' }
            { name: 'Azure__ConnectionStringSecretName', value: connectionStringSecretName }
            { name: 'Azure__Credential', value: 'ManagedIdentity' }
            { name: 'Azure__ManagedIdentityClientId', value: pullIdentity.properties.clientId }
            { name: 'OpenTelemetry__ExportEnabled', value: 'false' }
            { name: 'Jwt__SigningKey', secretRef: 'jwt-signing-key' }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
      }
    }
  }
}

output AZURE_CONTAINER_REGISTRY_ENDPOINT string = registry.properties.loginServer
output AZURE_CONTAINER_REGISTRY_NAME string = registry.name
output SERVICE_API_NAME string = app.name
output SERVICE_API_URI string = 'https://${app.properties.configuration.ingress.fqdn}'
