param([Parameter(Mandatory=$true)][string]$BackupFile)
$ErrorActionPreference = "Stop"
$service = Get-Service -Name "IDEALServer" -ErrorAction Stop
$server = Join-Path $env:ProgramFiles "IDEAL\app\Ideal.Server.exe"
if (-not (Test-Path $server)) { throw "IDEAL.Server.exe introuvable: $server" }
if (-not (Test-Path $BackupFile)) { throw "Sauvegarde introuvable: $BackupFile" }
$wasRunning = $service.Status -eq "Running"
try {
    if ($wasRunning) { Stop-Service -Name "IDEALServer" -Force; (Get-Service IDEALServer).WaitForStatus("Stopped",[TimeSpan]::FromSeconds(60)) }
    & $server --verify-backup $BackupFile
    if ($LASTEXITCODE -ne 0) { throw "La vérification de la sauvegarde a échoué." }
    $confirm = Read-Host "Cette opération remplace la base locale. Tapez RESTORE pour confirmer"
    if ($confirm -cne "RESTORE") { throw "Restauration annulée." }
    & $server --restore-backup $BackupFile --confirm-restore
    if ($LASTEXITCODE -ne 0) { throw "La restauration a échoué. Consultez le journal serveur." }
    Write-Host "Restauration vérifiée. Copie de sécurité créée avant remplacement." -ForegroundColor Green
}
finally {
    if ($wasRunning) { Start-Service -Name "IDEALServer" }
}
