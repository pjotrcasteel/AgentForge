@description('Existing Container Apps environment resource ID')
param environmentId string
@description('Existing user-assigned managed identity resource ID')
param identityResourceId string
param identityClientId string
@description('Approved accessible container image; registry permissions are provisioned separately')
param image string
param responsesUrl string
param tokenScope string
param model string
param jobName string = 'technical-debt-fixture'
param location string = resourceGroup().location

resource job 'Microsoft.App/jobs@2024-03-01' = {
  name: jobName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityResourceId}': {}
    }
  }
  properties: {
    environmentId: environmentId
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 240
      replicaRetryLimit: 0
      manualTriggerConfig: {
        parallelism: 1
        replicaCompletionCount: 1
      }
    }
    template: {
      containers: [
        {
          name: 'agent'
          image: image
          env: [
            { name: 'DEBT_RESPONSES_URL', value: responsesUrl }
            { name: 'DEBT_TOKEN_SCOPE', value: tokenScope }
            { name: 'DEBT_MODEL', value: model }
            { name: 'DEBT_IDENTITY_CLIENT_ID', value: identityClientId }
          ]
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
        }
      ]
    }
  }
}
