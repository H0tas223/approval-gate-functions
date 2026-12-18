# Azure Functions 開発ガイド

## プロジェクト概要

**ApprovalGateFunction** は、AIエージェント向けの承認ゲート（Human-in-the-Loop）を実装する Azure Functions プロジェクトです。

## ファイル構成

```
ApprovalGateFunction/
├── ApprovalGateFunction.csproj         # .NET 10 プロジェクト定義
├── Program.cs                          # DI & Configuration
├── host.json                           # Functions ランタイム設定
├── local.settings.json                 # ローカル環境設定
├── Functions/
│   └── ApprovalRequestTrigger.cs       # HTTP Trigger 関数
├── Services/
│   ├── RiskAssessmentEngine.cs        # リスク判定エンジン
│   ├── CosmosDbStateManager.cs        # Cosmos DB CRUD
│   └── LogicAppsClient.cs             # Logic Apps トリガー
├── Models/
│   └── ApprovalModels.cs              # DTOs & Entities
└── workflows/
    └── ApprovalWorkflow.json           # Logic Apps ワークフロー定義
```

## 技術スタック

- **Runtime:** .NET 10 Isolated Worker Model（Flex Consumption）
- **Database:** Azure Cosmos DB (SQL API)
- **State Management:** Key Vault (Secrets)
- **Workflow:** Azure Logic Apps
- **Monitoring:** Application Insights
- **Authentication:** Managed Identity + Entra ID

## 開発環境セットアップ

### 前提条件

- .NET 10 SDK
- Azure Functions Core Tools (v4.x)
- Azure CLI
- Visual Studio Code or Visual Studio 2022

### インストール手順

```bash
# 1. .NET 10 SDK インストール確認
dotnet --version

# 2. Azure Functions Core Tools インストール
npm install -g azure-functions-core-tools@4

# 3. プロジェクトフォルダに移動
cd ApprovalGateFunction

# 4. 依存関係復元
dotnet restore

# 5. ローカルテスト実行
func start
```

## 環境変数設定

### local.settings.json（ローカル）

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "...",
    "COSMOSDB_CONNECTION_STRING": "...",
    "KEYVAULT_ENDPOINT": "https://kv-approval-dev.vault.azure.net/",
    "LOGIC_APPS_CALLBACK_URL": "...",
    "APPINSIGHTS_INSTRUMENTATIONKEY": "..."
  }
}
```

### Azure App Settings（本番）

設定は infra リポジトリ（`modules/functions.bicep`）で管理する。手で変更しない。

| 設定 | 値 |
|---|---|
| `AzureWebJobsStorage__accountName` | ホスト用ストレージ名（共有キー無効。マネージド ID で接続。キュー トリガーと実行キューも同じ） |
| `COSMOSDB_ENDPOINT` | Cosmos DB（サーバーレス、プライベート エンドポイント）。マネージド ID で接続 |
| `LOGIC_APPS_CALLBACK_URL` | Key Vault 参照（`logicapp-approval-callback-url`）。infra の `deploy-logicapp` ワークフローが書き込む |
| `EXECUTOR_ALLOWED_CONTAINERS` | 代理実行の対象にできるコンテナー |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Application Insights（AMPLS 経由） |

## API 仕様

### POST /api/approval/request

**リクエスト:**

```json
{
  "agentId": "agent-copilot-001",
  "action": "DataDelete",
  "operationParams": {
    "resourceId": "/subscriptions/{id}/resourceGroups/{rg}",
    "affectedRecords": 10000,
    "resourceType": "Database"
  }
}
```

**レスポンス (202 Accepted):**

```json
{
  "requestId": "req-20261203-001",
  "status": "Accepted",
  "riskLevel": "High",
  "requiresApproval": true,
  "message": "Request pending approval"
}
```

**レスポンス (200 OK - Auto Approved):**

```json
{
  "requestId": "req-20261203-002",
  "status": "Approved",
  "riskLevel": "Low",
  "requiresApproval": false,
  "message": "Request approved automatically"
}
```

## リスク判定ルール

| Action | Risk Level | Requires Approval |
|--------|------------|------------------|
| InfoRead | Low | No |
| StatusCheck | Low | No |
| ResourceModify | Medium | Yes |
| ConfigChange | Medium | Yes |
| DataDelete | High | **Yes** |
| RoleAssign | High | **Yes** |
| KeyRotation | High | **Yes** |
| ResourceDelete | High | **Yes** |

### 追加判定条件

- **影響度:** affectedRecords > 10,000 → リスク上昇
- **クリティカルリソース:** Database, KeyVault, RoleDefinition → リスク上昇

## ローカルテスト

### 1. Functions を起動

```bash
func start
```

### 2. HTTP テストツールで送信

**curl:**

```bash
curl -X POST http://localhost:7071/api/approval/request \
  -H "Content-Type: application/json" \
  -d '{
    "agentId": "test-agent-001",
    "action": "DataDelete",
    "operationParams": {
      "resourceId": "db/users",
      "affectedRecords": 50000,
      "resourceType": "Database"
    }
  }'
```

**VS Code REST Client:**

```http
POST http://localhost:7071/api/approval/request
Content-Type: application/json

{
  "agentId": "test-agent-001",
  "action": "DataDelete",
  "operationParams": {
    "resourceId": "db/users",
    "affectedRecords": 50000,
    "resourceType": "Database"
  }
}
```

### 3. Application Insights ローカル確認

```bash
# 関数ログ表示
func logs stream
```

## 本番デプロイメント

Function App（Flex Consumption）はプライベート エンドポイントだけで受け付けるため、手元の PC からは配置できない。
GitHub Actions の `build-deploy`（`.github/workflows/build-deploy.yml`）で配置する。

1. build ジョブ（GitHub ホストのランナー）が `dotnet publish` してパッケージを作る
2. deploy ジョブ（VNet 内のセルフホスト ランナー、作業用 VM のマネージド ID）が `az functionapp deployment source config-zip` で配置する

push での自動配置は、リポジトリ変数 `DEPLOY_ENABLED` を `true` にすると有効になる。環境がない間はビルドだけ動く。手動配置は Actions から `build-deploy` を実行する。

## トラブルシューティング

### エラー: "Cosmos DB に接続できない"

```bash
# 接続文字列確認
az keyvault secret show \
  --vault-name kv-approval-dev \
  --name cosmos-connection-string

# local.settings.json を更新
# または env 変数を設定
export COSMOSDB_CONNECTION_STRING="AccountEndpoint=...;AccountKey=...;"
```

### エラー: "Key Vault アクセス拒否"

```bash
# Managed Identity に Key Vault アクセス権を付与
az keyvault set-policy \
  --name kv-approval-dev \
  --object-id <FUNCTION_PRINCIPAL_ID> \
  --secret-permissions get list
```

### エラー: "Logic Apps トリガー失敗"

- Logic Apps コールバック URL が正しいか確認
- LOGIC_APPS_CALLBACK_URL 環境変数を確認
- Logic Apps ワークフロー定義を確認

## 拡張開発

### カスタムリスク判定ルール追加

**RiskAssessmentEngine.cs の RuleMap に追加:**

```csharp
["MyCustomAction"] = (true, "High"),  // 人間承認必須
```

### Cosmos DB コンテナ追加

**Program.cs の DI設定に追加:**

```csharp
services.AddSingleton<IAuditLogger>(provider =>
    new AuditLogger(
        connectionString: Environment.GetEnvironmentVariable("COSMOSDB_CONNECTION_STRING") ?? "...",
        databaseId: "ApprovalGateDB",
        containerId: "AuditLogs"  // 新規コンテナ
    )
);
```

## ベストプラクティス

✅ **推奨事項:**
- 非同期処理を活用 (async/await)
- 依存性注入で疎結合設計
- Application Insights でフルトレース
- Key Vault でシークレット管理
- Cosmos DB TTL で自動クリーンアップ
- リトライポリシーでレジリエンス確保

❌ **避けるべき:**
- 同期的な DB アクセス
- ハードコードされた認証情報
- 無限ループ / 無限リトライ
- エラーハンドリングなし

## 参考資料

- [Azure Functions .NET 8 Isolated](https://learn.microsoft.com/azure/azure-functions/dotnet-isolated-process-guide)
- [Cosmos DB .NET SDK](https://learn.microsoft.com/azure/cosmos-db/sql/sql-api-sdk-dotnet-standard)
- [Azure Functions Core Tools](https://learn.microsoft.com/azure/azure-functions/functions-run-local)
- [Logic Apps HTTP Actions](https://learn.microsoft.com/azure/connectors/connectors-native-http)

---

**Last Updated:** 2026-12-03
