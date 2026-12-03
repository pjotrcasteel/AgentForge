param environmentId string
param apiIdentityResourceId string
param apiIdentityClientId string
param workerIdentityResourceId string
param workerIdentityClientId string
param image string
param taskContainerUrl string
param tenantId string
param apiAudience string
param responsesUrl string
param tokenScope string
param model string
param apiName string = 'technical-debt-api'
param workerName string = 'technical-debt-worker'
param location string = resourceGroup().location

resource api 'Microsoft.App/containerApps@2024-03-01' = {
  name: apiName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${apiIdentityResourceId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      ingress: {
        external: false
        targetPort: 8080
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          args: [
            '--api'
          ]
          env: [
            { name: 'DEBT_IDENTITY_CLIENT_ID', value: apiIdentityClientId }
            { name: 'DEBT_TASK_CONTAINER_URL', value: taskContainerUrl }
            { name: 'DEBT_TENANT_ID', value: tenantId }
            { name: 'DEBT_API_AUDIENCE', value: apiAudience }
            { name: 'ASPNETCORE_HTTP_PORTS', value: '8080' }
          ]
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 2
      }
    }
  }
}

resource worker 'Microsoft.App/jobs@2024-03-01' = {
  name: workerName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${workerIdentityResourceId}': {}
    }
  }
  properties: {
    environmentId: environmentId
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 240
      replicaRetryLimit: 0
      scheduleTriggerConfig: {
        cronExpression: '* * * * *'
        parallelism: 1
        replicaCompletionCount: 1
      }
    }
    template: {
      containers: [
        {
          name: 'worker'
          image: image
          args: [
            '--run-next'
          ]
          env: [
            { name: 'DEBT_IDENTITY_CLIENT_ID', value: workerIdentityClientId }
            { name: 'DEBT_TASK_CONTAINER_URL', value: taskContainerUrl }
            { name: 'DEBT_RESPONSES_URL', value: responsesUrl }
            { name: 'DEBT_TOKEN_SCOPE', value: tokenScope }
            { name: 'DEBT_MODEL', value: model }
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
