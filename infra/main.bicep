// Tradeground's hosting on Azure Container Apps. The deploy job in .github/workflows/ci.yml applies
// this file on every push to main, so what runs in Azure always matches what is written here.
//
//   az deployment group create --resource-group tradeground --template-file infra/main.bicep \
//     --parameters image=ghcr.io/goldengamer255/tradeground:<commit sha>

@description('The container image to run, tagged with the commit it was built from.')
param image string

@description('Defaults to the resource group\'s region (New Zealand North, the closest to Auckland).')
param location string = resourceGroup().location

param name string = 'tradeground'

// ---- Optional accounts: the app's identity and its database ----

// The app's own identity in Microsoft Entra ID. The app signs in to PostgreSQL as this identity with a
// short-lived token instead of a password, so there is no database secret to store, leak or rotate.
// User-assigned (a resource of its own) rather than system-assigned, so it exists before the container
// app does and the database can be told to trust it first.
resource appIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-app'
  location: location
}

module database 'database.bicep' = {
  name: 'database'
  params: {
    location: location
    // Server names are global across Azure, so a short hash of the resource group keeps ours unique.
    serverName: '${name}-db-${uniqueString(resourceGroup().id)}'
    appIdentityName: appIdentity.name
    appIdentityPrincipalId: appIdentity.properties.principalId
  }
}

// The environment is the shared space container apps run in (networking, scaling).
// No Log Analytics workspace is attached: it bills per GB of logs, and the free plan should stay free.
resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${name}-env'
  location: location
  properties: {}
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: name
  location: location
  // The app runs as appIdentity, which is what lets it ask Azure for a database token.
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${appIdentity.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      // Each deploy replaces the running version instead of running old and new side by side.
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        // 'auto' allows HTTP/1.1 upgrades, which SignalR's WebSockets need.
        transport: 'auto'
        // Azure provides HTTPS; plain HTTP requests are redirected to it.
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'web'
          image: image
          // Using the database module's outputs here also makes Azure create the app only after the
          // database trusts its identity, which matters because the app applies migrations at startup.
          // Accounts switch on because a connection string is set. It holds no password: with
          // UseManagedIdentity the app fetches an Entra token for AZURE_CLIENT_ID and uses that instead.
          env: [
            {
              name: 'ConnectionStrings__Tradeground'
              value: 'Host=${database.outputs.host};Database=${database.outputs.databaseName};Username=${appIdentity.name};Ssl Mode=Require'
            }
            {
              name: 'Database__UseManagedIdentity'
              value: 'true'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: appIdentity.properties.clientId
            }
          ]
          // The smallest size Container Apps offers; plenty for a game server.
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          probes: [
            {
              type: 'Readiness'
              httpGet: { path: '/health', port: 8080 }
              periodSeconds: 10
            }
            {
              type: 'Liveness'
              httpGet: { path: '/health', port: 8080 }
              initialDelaySeconds: 10
              periodSeconds: 30
            }
          ]
        }
      ]
      scale: {
        // Zero when nobody is playing, so idle time costs nothing (the first visitor waits a few seconds).
        minReplicas: 0
        // Never more than one: rooms live in this one server's memory, so a second copy would have
        // different rooms and players would land in the wrong one.
        maxReplicas: 1
      }
    }
  }
}

output url string = 'https://${app.properties.configuration.ingress.fqdn}'
