# OpenAPI / Swagger 仕様書

## Approval Gate API Specification

```yaml
openapi: 3.0.0
info:
  title: Approval Gate API
  version: 1.0.0
  description: AI Agent Approval Gate - Request and State Management
  contact:
    name: Approval Gate Team

servers:
  - url: https://apim-approval-dev.azure-api.net
    description: Azure API Management
  - url: http://localhost:7071
    description: Local Development

paths:
  /api/approval/request:
    post:
      summary: Submit Approval Request
      description: Submit a new approval request from an AI agent
      operationId: submitApprovalRequest
      tags:
        - Approval Requests
      requestBody:
        required: true
        content:
          application/json:
            schema:
              $ref: '#/components/schemas/ApprovalRequestInput'
            example:
              agentId: agent-copilot-001
              action: DataDelete
              operationParams:
                resourceId: /subscriptions/xxx/resourceGroups/yyy
                affectedRecords: 10000
                resourceType: Database
      responses:
        '200':
          description: Request approved automatically
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ApprovalRequestResponse'
              example:
                requestId: req-20261203-001
                status: Approved
                riskLevel: Low
                requiresApproval: false
                message: Request approved automatically
        '202':
          description: Request accepted, pending approval
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ApprovalRequestResponse'
              example:
                requestId: req-20261203-002
                status: Pending
                riskLevel: High
                requiresApproval: true
                message: Request pending approval
        '400':
          description: Invalid request
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ErrorResponse'
        '500':
          description: Internal server error
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ErrorResponse'

components:
  schemas:
    ApprovalRequestInput:
      type: object
      required:
        - agentId
        - action
        - operationParams
      properties:
        agentId:
          type: string
          description: Unique identifier of the requesting agent
          example: agent-copilot-001
        action:
          type: string
          description: Operation to be performed
          enum:
            - InfoRead
            - StatusCheck
            - ResourceModify
            - ConfigChange
            - DataDelete
            - RoleAssign
            - KeyRotation
            - ResourceDelete
            - PolicyModify
            - SecretAccess
        operationParams:
          type: object
          description: Parameters for the operation
          example:
            resourceId: /subscriptions/xxx/resourceGroups/yyy
            affectedRecords: 10000
            resourceType: Database

    ApprovalRequestResponse:
      type: object
      properties:
        requestId:
          type: string
          description: Unique request identifier
          example: req-20261203-001
        status:
          type: string
          enum:
            - Pending
            - Approved
            - Rejected
            - Expired
          description: Current approval status
        riskLevel:
          type: string
          enum:
            - Low
            - Medium
            - High
          description: Risk level of the operation
        requiresApproval:
          type: boolean
          description: Whether human approval is required
        message:
          type: string
          description: Status message

    ErrorResponse:
      type: object
      properties:
        error:
          type: string
          description: Error message
        timestamp:
          type: string
          format: date-time
          description: Error timestamp

  securitySchemes:
    ApiKey:
      type: apiKey
      in: header
      name: Ocp-Apim-Subscription-Key
      description: API Management subscription key

security:
  - ApiKey: []
```

## HTTP Status Codes

| Code | Meaning | Description |
|------|---------|-------------|
| 200 | OK | Request auto-approved |
| 202 | Accepted | Request accepted, pending approval |
| 400 | Bad Request | Invalid request format |
| 401 | Unauthorized | Missing/invalid authentication |
| 429 | Too Many Requests | Rate limit exceeded |
| 500 | Server Error | Internal server error |

## Error Handling

### Example Error Response

```json
{
  "error": "Invalid action type: InvalidAction",
  "timestamp": "2026-12-03T16:14:26Z"
}
```

---

**OpenAPI Specification Version:** 3.0.0
**Last Updated:** 2026-12-03
