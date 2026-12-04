<#
.SYNOPSIS
  実行制御デモ用の業務データを Cosmos DB の DemoRecords コンテナに投入する（管理者用）。
.EXAMPLE
  ./tests/seed-demo-records.ps1 -Category test-cat-A -Count 5
#>
param(
    [Parameter(Mandatory)] [string] $Category,
    [int] $Count = 5,
    [string] $ResourceGroup = 'RG-NTT_AI_READY-dev-001',
    [string] $Account = 'cosmos-approval-gate-dev',
    [string] $Database = 'ApprovalGateDB',
    [string] $Container = 'DemoRecords'
)

$ErrorActionPreference = 'Stop'
$key = az cosmosdb keys list -g $ResourceGroup -n $Account --query primaryMasterKey -o tsv
$resourceLink = "dbs/$Database/colls/$Container"

function Get-AuthHeader([string] $verb, [string] $resourceType, [string] $link) {
    $date = [DateTime]::UtcNow.ToString('r')
    $payload = "$($verb.ToLowerInvariant())`n$resourceType`n$link`n$($date.ToLowerInvariant())`n`n"
    $hmac = New-Object Security.Cryptography.HMACSHA256 (, [Convert]::FromBase64String($key))
    $sig = [Convert]::ToBase64String($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($payload)))
    @{
        Authorization                   = [Uri]::EscapeDataString("type=master&ver=1.0&sig=$sig")
        'x-ms-date'                     = $date
        'x-ms-version'                  = '2018-12-31'
        'x-ms-documentdb-partitionkey'  = "[`"$Category`"]"
        'x-ms-documentdb-is-upsert'     = 'True'
    }
}

1..$Count | ForEach-Object {
    $doc = @{ id = "$Category-$_"; category = $Category; name = "Demo record $_"; createdAt = (Get-Date).ToUniversalTime().ToString('o') } | ConvertTo-Json
    Invoke-RestMethod -Method Post -Uri "https://$Account.documents.azure.com/$resourceLink/docs" `
        -Headers (Get-AuthHeader 'post' 'docs' $resourceLink) -Body $doc -ContentType 'application/json' | Out-Null
}
Write-Output "Seeded $Count records into $Container (category=$Category)"
