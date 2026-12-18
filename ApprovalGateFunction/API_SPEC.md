# OpenAPI / Swagger 仕様書

## Approval Gate API Specification

エージェント（Foundry / Copilot Studio / Dify など）は **APIM 経由でのみ** 承認ゲートを呼び出せる。
Functions への直接アクセスはアクセス制限と Function キーで拒否される。

- **認証**: エージェントごとに発行された APIM サブスクリプションキー（`Ocp-Apim-Subscription-Key` ヘッダー）
- **agentId**: 呼び出し元の APIM サブスクリプション ID が agentId になる（APIM が強制）。
  リクエストで別の値を指定すると 403。省略可能
- **実行制御**: 承認された操作は、ゲート（Functions のマネージド ID）が代理実行する。
  エージェントは実行先の権限を持たず、結果は `GET /approval/status/{requestId}` で取得する

```yaml
openapi: 3.0.0
info:
  title: Approval Gate API
  version: 1.1.0
  description: AI Agent Approval Gate - request submission, approval, and gated execution

servers:
  - url: https://apim-approval-gate-pv-dev.azure-api.net/approval
    description: Azure API Management (dev、VNet 内部モード。VNet 内からだけ届く)

paths:
  /request:
    post:
      summary: Submit Approval Request
      description: |
        操作の実行を依頼する。リスクレベルはゲートが判定する（エージェントは指定しない）。
        - Low: 自動承認され、ゲートが実行キューに投入して実行する
        - Medium / High: Teams で承認者に承認を依頼し、承認された場合のみゲートが実行する
      operationId: submitApprovalRequest
      requestBody:
        required: true
        content:
          application/json:
            schema:
              $ref: '#/components/schemas/ApprovalRequestInput'
            example:
              action: DataDelete
              operationParams:
                targetContainer: DemoRecords
                category: test-cat-A
      responses:
        '202':
          description: 受付済み（自動承認 / 承認待ち）
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ApprovalRequestResponse'
              example:
                requestId: 2ddc7b9d-8ce4-45ac-a2ec-e8100bfc5640
                status: Pending
                riskLevel: High
                requiresApproval: true
                message: Request pending approval. The gate will execute the operation after approval.
                statusPath: /approval/status/2ddc7b9d-8ce4-45ac-a2ec-e8100bfc5640?agentId=agent-test-dev
        '400':
          description: 不正なリクエスト（JSON でない、許可リストにない操作、パラメータ不正）
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ErrorResponse'
        '401':
          description: サブスクリプションキーがない、または無効
        '403':
          description: agentId が呼び出し元（APIM サブスクリプション）と一致しない
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ErrorResponse'
        '429':
          description: レート制限超過（エージェントごとに 100 回 / 60 秒）
        '500':
          description: 内部エラー
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ErrorResponse'

  /status/{requestId}:
    get:
      summary: Get Approval Status
      description: 承認状態と実行結果を取得する。自分（呼び出し元エージェント）の要求のみ参照できる。
      operationId: getApprovalStatus
      parameters:
        - name: requestId
          in: path
          required: true
          schema:
            type: string
        - name: agentId
          in: query
          required: false
          description: 省略可能。指定する場合は呼び出し元と一致する必要がある
          schema:
            type: string
      responses:
        '200':
          description: 状態と実行結果
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/ApprovalStatusResponse'
              example:
                requestId: def88e75-025a-4e2d-b291-a8a0e9cfc68a
                agentId: agent-test-dev
                action: DataDelete
                riskLevel: High
                status: Executed
                approver: approver@example.com
                approvedAt: '2026-12-04T06:05:33Z'
                executedAt: '2026-12-04T06:06:12Z'
                executionResult:
                  targetContainer: DemoRecords
                  category: test-cat-B
                  deletedCount: 5
                auditLog:
                  - { timestamp: '2026-12-04T06:04:56Z', action: Created, detail: 'Request created with risk level: High' }
                  - { timestamp: '2026-12-04T06:05:33Z', action: Approved, detail: 'By: approver@example.com | Comment: ' }
                  - { timestamp: '2026-12-04T06:06:12Z', action: Executing, detail: Execution started by approval gate }
                  - { timestamp: '2026-12-04T06:06:12Z', action: Executed, detail: 'targetContainer=DemoRecords, category=test-cat-B, deletedCount=5' }
        '403':
          description: agentId が呼び出し元と一致しない
        '404':
          description: 要求が存在しない（または他のエージェントの要求）

components:
  schemas:
    ApprovalRequestInput:
      type: object
      required:
        - action
        - operationParams
      properties:
        agentId:
          type: string
          description: 省略可能。呼び出し元の APIM サブスクリプション ID と一致しない場合は 403
        action:
          type: string
          description: 実行を依頼する操作（許可リスト。実行処理が登録された操作のみ）
          enum:
            - InfoRead     # Low: 指定カテゴリの件数を返す
            - DataDelete   # High: 指定カテゴリのデータを削除する
        operationParams:
          type: object
          description: 操作のパラメータ（InfoRead / DataDelete 共通）
          required:
            - targetContainer
            - category
          properties:
            targetContainer:
              type: string
              description: 操作対象のコンテナ（許可リスト EXECUTOR_ALLOWED_CONTAINERS のみ）
              example: DemoRecords
            category:
              type: string
              description: 操作対象のカテゴリ（パーティションキー）
              example: test-cat-A

    ApprovalRequestResponse:
      type: object
      properties:
        requestId:
          type: string
        status:
          type: string
          enum: [Pending, Approved]
        riskLevel:
          type: string
          enum: [Low, Medium, High]
        requiresApproval:
          type: boolean
        message:
          type: string
        statusPath:
          type: string
          description: 状態確認 API のパス

    ApprovalStatusResponse:
      type: object
      properties:
        requestId: { type: string }
        agentId: { type: string }
        action: { type: string }
        riskLevel: { type: string, enum: [Low, Medium, High] }
        status:
          type: string
          enum: [Pending, Approved, Rejected, Expired, Executing, Executed, ExecutionFailed]
        approver: { type: string, nullable: true }
        approvedAt: { type: string, format: date-time, nullable: true }
        executedAt: { type: string, format: date-time, nullable: true }
        executionResult:
          type: object
          nullable: true
          description: 実行結果。ExecutionFailed の場合は error を含む
        auditLog:
          type: array
          items:
            type: object
            properties:
              timestamp: { type: string, format: date-time }
              action: { type: string }
              detail: { type: string }

    ErrorResponse:
      type: object
      properties:
        error:
          type: string

  securitySchemes:
    ApiKey:
      type: apiKey
      in: header
      name: Ocp-Apim-Subscription-Key
      description: エージェントごとに発行する APIM サブスクリプションキー（プロダクト approval-gate-agents）

security:
  - ApiKey: []
```

## 状態遷移

| 状態 | 説明 |
|------|------|
| Pending | 承認待ち（Teams で承認者に依頼中） |
| Approved | 承認済み（Low は自動承認）。実行キューで実行待ち |
| Rejected | 却下。実行されない |
| Expired | 承認期限切れ（既定 24 時間）。実行されない |
| Executing | ゲートが実行中 |
| Executed | 実行完了。`executionResult` に結果 |
| ExecutionFailed | 実行失敗。承認時と内容が異なる（ハッシュ不一致）、承認期限切れなど |

承認から実行までは数十秒〜1 分程度かかる（キューのポーリング間隔による）。

## HTTP Status Codes

| Code | Meaning | Description |
|------|---------|-------------|
| 200 | OK | 状態確認の成功 |
| 202 | Accepted | 承認要求を受付（自動承認 / 承認待ち） |
| 400 | Bad Request | JSON でない、許可リストにない操作、パラメータ不正 |
| 401 | Unauthorized | サブスクリプションキーがない、または無効 |
| 403 | Forbidden | agentId が呼び出し元と一致しない |
| 404 | Not Found | 要求が存在しない（または他のエージェントの要求） |
| 429 | Too Many Requests | レート制限超過 |
| 500 | Server Error | 内部エラー |

---

**OpenAPI Specification Version:** 3.0.0
**Last Updated:** 2026-12-04