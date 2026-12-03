# ローカルテスト実行ガイド

**状態:** 環境セットアップが必要です

## 必要なツールのインストール

### 1. .NET 8 SDK をインストール

**Windows:**
```powershell
# チョコレート経由
choco install dotnet-sdk

# または、公式サイトからダウンロード
# https://dotnet.microsoft.com/download/dotnet/8.0
```

**macOS:**
```bash
brew install dotnet-sdk
```

**Linux (Ubuntu/Debian):**
```bash
wget https://dot.net/v1/dotnet-install.sh -O dotnet-install.sh
chmod +x dotnet-install.sh
./dotnet-install.sh --version 8.0
```

### 2. Azure Functions Core Tools をインストール

**Windows (npm経由):**
```powershell
npm install -g azure-functions-core-tools@4

# または Chocolatey 経由
choco install azure-functions-core-tools
```

**macOS:**
```bash
brew tap azure/tap
brew install azure-functions-core-tools@4
```

**Linux:**
```bash
# Ubuntu/Debian
curl https://packages.microsoft.com/keys/microsoft.asc | gpg --dearmor > microsoft.gpg
sudo mv microsoft.gpg /etc/apt/trusted.gpg.d/microsoft.gpg
sudo sh -c 'echo "deb [arch=amd64,arm64,armhf signed-by=/etc/apt/trusted.gpg.d/microsoft.gpg] https://packages.microsoft.com/repos/azure-cli/ $(lsb_release -cs) main" > /etc/apt/sources.list.d/azure-cli.list'
sudo apt-get update
sudo apt-get install azure-functions-core-tools-4
```

### 3. インストール確認

```powershell
# .NET SDK
dotnet --version          # 8.0.0 以上

# Azure Functions Core Tools
func --version            # 4.x 以上
```

---

## ローカルテスト実行手順

**前提:** .NET 8 SDK と Azure Functions Core Tools が インストール済み

### Phase 1: プロジェクト準備（3分）

```bash
cd C:\approval-gate-functions\ApprovalGateFunction

# 依存関係復元
dotnet restore

# NuGet パッケージ確認
dotnet list package
```

### Phase 2: Functions 起動（2分）

```bash
func start

# 出力例:
# Azure Functions Core Tools
# Function Runtime Version: 4.x
# 
# Functions:
#   ApprovalRequest: [POST] http://localhost:7071/api/approval/request
#
# For detailed output, run func with --verbose flag.
# Listening on :7071
# Hit ENTER to stop the func runtime
```

### Phase 3: テストリクエスト送信（5分）

**別のターミナルウィンドウで実行:**

```bash
# テスト 1: 低リスク操作（自動承認）
curl -X POST http://localhost:7071/api/approval/request \
  -H "Content-Type: application/json" \
  -d '{
    "agentId": "agent-test-001",
    "action": "StatusCheck",
    "operationParams": {}
  }'

# 期待結果:
# 200 OK
# {
#   "requestId": "req-xxxxxxxx-xxxx",
#   "status": "Approved",
#   "riskLevel": "Low",
#   "requiresApproval": false,
#   "message": "Request approved automatically"
# }
```

```bash
# テスト 2: 高リスク操作（人間承認待機）
curl -X POST http://localhost:7071/api/approval/request \
  -H "Content-Type: application/json" \
  -d '{
    "agentId": "agent-test-002",
    "action": "DataDelete",
    "operationParams": {
      "resourceId": "db/users",
      "affectedRecords": 50000,
      "resourceType": "Database"
    }
  }'

# 期待結果:
# 202 Accepted
# {
#   "requestId": "req-xxxxxxxx-xxxx",
#   "status": "Pending",
#   "riskLevel": "High",
#   "requiresApproval": true,
#   "message": "Request pending approval"
# }
```

```bash
# テスト 3: 無効なリクエスト
curl -X POST http://localhost:7071/api/approval/request \
  -H "Content-Type: application/json" \
  -d '{}'

# 期待結果:
# 400 Bad Request
```

---

## 予想される動作

| テスト | リスク | 承認要否 | HTTP Status | 説明 |
|--------|--------|---------|------------|------|
| **StatusCheck** | Low | ✗ | 200 | 自動承認 |
| **DataDelete** | High | ✓ | 202 | 人間承認待機 |
| **ResourceModify** | Medium | ✓ | 200 | 条件付き自動承認 |
| **Invalid** | - | - | 400 | 不正なリクエスト |

---

## トラブルシューティング

### エラー: "No Azure Functions Core Tools found"
```
Solution: Azure Functions Core Tools をインストール
npm install -g azure-functions-core-tools@4
```

### エラー: ".NET SDK not found"
```
Solution: .NET 8 SDK をインストール
choco install dotnet-sdk
# または https://dotnet.microsoft.com/download/dotnet/8.0
```

### エラー: "Cosmos DB に接続できない"
```
Expected: local.settings.json のプレースホルダーなので OK
→ 本番デプロイ時に実際の接続文字列を設定
```

### エラー: "port 7071 is already in use"
```
Solution: 別ポートで実行
func start --port 7072
```

---

## ローカルテスト後の確認

### 1. Functions ログを確認

```
func start の出力に以下が表示されるか確認:
✓ Received approval request
✓ Approval request saved: req-xxxxxxxx
✓ Response sent
```

### 2. エラーログを確認

```
エラーが発生した場合：
❌ Error processing approval request
❌ Exception: ...
```

---

## 次のステップ

✅ ローカルテストが成功したら：

1. **Cosmos DB 連携テスト**
   - local.settings.json に実際の Cosmos DB 接続文字列を設定
   - Cosmos DB Data Explorer で "ApprovalRequests" コンテナを確認

2. **Logic Apps トリガーテスト**
   - LOGIC_APPS_CALLBACK_URL を設定
   - 高リスク操作で Logic Apps ワークフローがトリガーされるか確認

3. **Azure へのデプロイ**
   - `func azure functionapp publish func-approval-dev-japaneast --build remote`

---

**ツールのインストール完了後、このガイドを参照してテストを実行してください。**
