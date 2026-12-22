# Kavach Step 2: On-Prem Agent project hatana
# Ise solution ke root folder mein chalaiye (jahan PrivacyGuard.slnx hai):
#   powershell -ExecutionPolicy Bypass -File .\delete_onprem_agent.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$agent = Join-Path $root "PrivacyGuard.OnPremAgent"
if (Test-Path $agent) {
    Remove-Item -LiteralPath $agent -Recurse -Force
    Write-Host "Deleted: PrivacyGuard.OnPremAgent"
} else {
    Write-Host "Already gone: PrivacyGuard.OnPremAgent"
}
