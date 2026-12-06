param(
    [string]$InstallPath,
    [switch]$NoPrompt,
    [switch]$WaitForAppExit,
    [switch]$RestartApp
)

$ErrorActionPreference = 'Stop'

$packagePath = $PSScriptRoot
$sourceExe = Join-Path $packagePath 'GamingHub.exe'
if (-not (Test-Path -LiteralPath $sourceExe -PathType Leaf)) {
    throw "GamingHub.exe wurde im Paketordner nicht gefunden: $packagePath"
}

if ($WaitForAppExit) {
    while (@(Get-Process -Name 'GamingHub' -ErrorAction SilentlyContinue).Count -gt 0) {
        Start-Sleep -Milliseconds 500
    }
}
else {
    $running = @(Get-Process -Name 'GamingHub' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        throw 'Gaming Hub läuft noch. Bitte schließe ihn selbst und starte den Installer erneut. Der Installer beendet keine Apps.'
    }
}

$defaultInstallPath = Join-Path $env:LOCALAPPDATA 'Programs\GamingHub'
if (-not $NoPrompt) {
    $enteredPath = Read-Host "Installationsordner (Enter für '$defaultInstallPath')"
    if (-not [string]::IsNullOrWhiteSpace($enteredPath)) { $InstallPath = $enteredPath.Trim().Trim('"') }
}
elseif ([string]::IsNullOrWhiteSpace($InstallPath)) {
    throw 'Im automatischen Installationsmodus muss -InstallPath angegeben werden.'
}

if ([string]::IsNullOrWhiteSpace($InstallPath)) { $InstallPath = $defaultInstallPath }
$installPath = [System.IO.Path]::GetFullPath($InstallPath)

if ($installPath.TrimEnd('\') -ieq $packagePath.TrimEnd('\')) {
    throw 'Bitte einen anderen Installationsordner wählen als den entpackten Paketordner.'
}

$installParent = Split-Path -Parent $installPath
New-Item -ItemType Directory -Path $installParent -Force | Out-Null

$token = [Guid]::NewGuid().ToString('N')
$stagingPath = "$installPath.new-$token"
$rollbackPath = "$installPath.rollback-$token"
$hadPreviousInstall = Test-Path -LiteralPath $installPath
$dataPath = Join-Path $env:LOCALAPPDATA 'GamingHub'

try {
    New-Item -ItemType Directory -Path $stagingPath -Force | Out-Null
    if ($hadPreviousInstall) {
        # Preserve any user-added files from the old portable folder as well as the installed program files.
        Get-ChildItem -LiteralPath $installPath -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $stagingPath -Recurse -Force
        }
    }
    Get-ChildItem -LiteralPath $packagePath -Force | Where-Object {
        $_.Name -notin @('Install-GamingHub.ps1', 'Install-GamingHub.cmd')
    } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $stagingPath -Recurse -Force
    }
    if (-not (Test-Path -LiteralPath (Join-Path $stagingPath 'GamingHub.exe') -PathType Leaf)) {
        throw 'Das entpackte Paket enthält keine GamingHub.exe.'
    }

    # The app stores settings separately in %LOCALAPPDATA%\GamingHub. Back them up before replacing binaries.
    if (Test-Path -LiteralPath $dataPath -PathType Container) {
        $backupRoot = Join-Path $env:LOCALAPPDATA 'GamingHub-Backups'
        New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
        $dataBackup = Join-Path $backupRoot (Get-Date -Format 'yyyyMMdd-HHmmss-fff')
        New-Item -ItemType Directory -Path $dataBackup -Force | Out-Null
        Get-ChildItem -LiteralPath $dataPath -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $dataBackup -Recurse -Force
        }
        Write-Host "Einstellungen gesichert nach: $dataBackup"
    }

    if ($hadPreviousInstall) {
        Move-Item -LiteralPath $installPath -Destination $rollbackPath
    }
    try {
        Move-Item -LiteralPath $stagingPath -Destination $installPath
    }
    catch {
        if ($hadPreviousInstall -and (Test-Path -LiteralPath $rollbackPath)) {
            Move-Item -LiteralPath $rollbackPath -Destination $installPath
        }
        throw
    }

    if ($hadPreviousInstall -and (Test-Path -LiteralPath $rollbackPath)) {
        Remove-Item -LiteralPath $rollbackPath -Recurse -Force
    }

    $startMenu = [Environment]::GetFolderPath('Programs')
    $shortcutPath = Join-Path $startMenu 'Gaming Hub.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = Join-Path $installPath 'GamingHub.exe'
    $shortcut.WorkingDirectory = $installPath
    $shortcut.Description = 'Gaming Hub'
    $shortcut.Save()

    if ($RestartApp) {
        Start-Process -FilePath (Join-Path $installPath 'GamingHub.exe') -WorkingDirectory $installPath
    }

    Write-Host ''
    Write-Host 'Gaming Hub wurde installiert/aktualisiert.' -ForegroundColor Green
    Write-Host "Programm: $installPath"
    Write-Host "Deine Einstellungen bleiben unter: $dataPath"
    Write-Host "Du kannst den Gaming Hub jetzt über das Startmenü öffnen."
}
finally {
    if (Test-Path -LiteralPath $stagingPath) {
        Remove-Item -LiteralPath $stagingPath -Recurse -Force -ErrorAction SilentlyContinue
    }
}
