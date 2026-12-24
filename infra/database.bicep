// The PostgreSQL database behind optional accounts, used from main.bicep as a module. A module because
// the Entra administrator is named after the app identity's object id, which only exists once the identity
// is created; passing it in as a parameter makes it a known value by the time this file runs.
//
// No passwords anywhere: password sign-in is switched off and only Microsoft Entra ID tokens are accepted.
// The app signs in as its own managed identity, which is this server's Entra administrator.

param location string

@description('Globally unique server name: it becomes <name>.postgres.database.azure.com.')
param serverName string

@description('The app\'s user-assigned managed identity: its name (the PostgreSQL user name) and object id.')
param appIdentityName string
param appIdentityPrincipalId string

param databaseName string = 'tradeground'

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: serverName
  location: location
  // The smallest burstable size, covered by Azure's free allowance (750 hours a month of B1ms, 32 GB).
  sku: {
    name: 'Standard_B1ms'
    tier: 'Burstable'
  }
  properties: {
    version: '17'
    storage: {
      storageSizeGB: 32
      autoGrow: 'Disabled' // Growing past 32 GB would start costing money; better to fail loudly.
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled' // A copy in a second region costs extra; game stats don't need it.
    }
    highAvailability: {
      mode: 'Disabled' // A standby server doubles the cost. A few minutes of downtime only pauses saving stats.
    }
    authConfig: {
      activeDirectoryAuth: 'Enabled'
      passwordAuth: 'Disabled'
      tenantId: tenant().tenantId
    }
    network: {
      publicNetworkAccess: 'Enabled'
    }
  }
}

// Only connections from inside Azure can reach the server (0.0.0.0 is Azure's special "Azure services"
// rule). That still includes other people's Azure resources, which is acceptable here because reaching the
// server isn't enough: with password sign-in off, a connection also needs an Entra token for an identity
// this server trusts, and only the app's managed identity is trusted. A private network (VNet) would
// close the door completely but needs paid networking. To query the database by hand, add a rule for
// your own IP address in the portal, sign in with "az login" and use an Entra token as the password.
resource allowAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2024-08-01' = {
  parent: server
  name: 'AllowAllAzureServicesAndResourcesWithinAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

// The server accepts one change at a time, so each step waits for the one before (dependsOn).
resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: server
  name: databaseName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
  dependsOn: [allowAzure]
}

// The app's identity becomes the server's Entra administrator, so it can create the tables (the app applies
// its migrations at startup). It is the only identity that can sign in. The PostgreSQL user name is the
// identity's name; the resource name must be its object id.
resource admin 'Microsoft.DBforPostgreSQL/flexibleServers/administrators@2024-08-01' = {
  parent: server
  name: appIdentityPrincipalId
  properties: {
    principalType: 'ServicePrincipal'
    principalName: appIdentityName
    tenantId: tenant().tenantId
  }
  dependsOn: [database]
}

output host string = server.properties.fullyQualifiedDomainName
output databaseName string = database.name
