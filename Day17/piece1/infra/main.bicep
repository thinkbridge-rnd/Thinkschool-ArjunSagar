// Day 17: adds the Static Web App and the gateway to the EXISTING resource group (thinkschool-rg), Container Apps environment
// and registry. It does not contain, and therefore cannot change, the existing `quotesapi` app: see DEPLOY.md for that step.
// No secret is a parameter, a setting or an output.
targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Static Web Apps is not offered in every region; its content is served globally either way.')
param staticWebAppLocation string = 'eastasia'

param environmentName string = 'thinkschool-env'
param registryName string = 'acrquotesapimfrk4hsbtrzgk'

@description('Base URL of the existing QuotesApi.')
param apiBaseUrl string = 'https://quotesapi.wonderfulplant-3fd38584.centralindia.azurecontainerapps.io'

@description('Application (client) ID of the app registration that represents QuotesApi. A public identifier.')
param apiAudience string

@description('Gateway image, already pushed to the registry.')
param gatewayImage string

@description('Only workflow runs with exactly this subject can sign in. This repository uses immutable (ID-based) subjects.')
param githubSubject string = 'repo:thinkbridge-rnd@161419152/Thinkschool-ArjunSagar@1490734737:ref:refs/heads/main'

var acrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d'

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: environmentName
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: registryName
}

// ---------- Frontend ----------

resource web 'Microsoft.Web/staticSites@2024-04-01' = {
  name: 'swa-quotesweb'
  location: staticWebAppLocation
  sku: { name: 'Free', tier: 'Free' }
  properties: {
    allowConfigFileUpdates: true
    stagingEnvironmentPolicy: 'Disabled'
  }
}

// ---------- Gateway ----------

// Its own identity: the API's identity can also read a Key Vault secret, which the gateway must not be able to do.
resource gatewayIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-quotes-gateway'
  location: location
}

resource gatewayPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, gatewayIdentity.id, acrPullRoleId)
  scope: registry
  properties: {
    principalId: gatewayIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPullRoleId)
  }
}

resource gateway 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'quotes-gateway'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${gatewayIdentity.id}': {} }
  }
  dependsOn: [ gatewayPull ]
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
        { server: registry.properties.loginServer, identity: gatewayIdentity.id }
      ]
    }
    template: {
      containers: [
        {
          name: 'gateway'
          image: gatewayImage
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          env: [
            { name: 'Gateway__ApiBaseUrl', value: apiBaseUrl }
            { name: 'Gateway__ApiAudience', value: apiAudience }
            { name: 'Gateway__IdentityClientId', value: gatewayIdentity.properties.clientId }
            { name: 'Gateway__AllowedOrigin', value: 'https://${web.properties.defaultHostname}' }
          ]
        }
      ]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

// ---------- GitHub Actions sign-in (OIDC, no stored credential) ----------

resource deployIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-github-quotesweb'
  location: location

  resource github 'federatedIdentityCredentials' = {
    name: 'github-main'
    properties: {
      issuer: 'https://token.actions.githubusercontent.com'
      subject: githubSubject
      audiences: [ 'api://AzureADTokenExchange' ]
    }
  }
}

// The only two actions the workflow needs; Contributor would also allow changing or deleting the site.
resource deployRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: guid(resourceGroup().id, 'static-web-app-deployer')
  properties: {
    roleName: 'Static Web App Deployer (thinkschool-rg)'
    description: 'Read a Static Web App and its deployment token.'
    type: 'CustomRole'
    assignableScopes: [ resourceGroup().id ]
    permissions: [
      { actions: [ 'Microsoft.Web/staticSites/read', 'Microsoft.Web/staticSites/listSecrets/action' ] }
    ]
  }
}

resource deployAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(web.id, deployIdentity.id, deployRole.id)
  scope: web
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: deployRole.id
  }
}

output webUrl string = 'https://${web.properties.defaultHostname}'
output gatewayUrl string = 'https://${gateway.properties.configuration.ingress.fqdn}'
output gatewayPrincipalId string = gatewayIdentity.properties.principalId
output githubClientId string = deployIdentity.properties.clientId
