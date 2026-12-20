# ==============================================================================
# NexusRemote - Unified All-In-One Installer (App + Firewall + Mesh VPN P2P)
# ==============================================================================
param(
    [ValidateSet("Tailscale", "ZeroTier", "None")]
    [string]$Vpn = "Tailscale",
    [string]$TailscaleAuthKey = "",
    [string]$ZeroTierNetworkId = "",
    [switch]$InstallService
)

$ErrorActionPreference = "Continue"
$scriptDir = $PSScriptRoot
$installDir = Join-Path $env:ProgramFiles "NexusRemote"

Write-Host "==================================================================" -ForegroundColor Cyan
Write-Host "   NexusRemote All-In-One Installer (Desktop + Terminal + VPN)    " -ForegroundColor Cyan
Write-Host "==================================================================" -ForegroundColor Cyan

# Ensure Administrator
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "[!] Elevating to Administrator..." -ForegroundColor Yellow
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Vpn $Vpn"
    if ($TailscaleAuthKey) { $argList += " -TailscaleAuthKey `"$TailscaleAuthKey`"" }
    if ($ZeroTierNetworkId) { $argList += " -ZeroTierNetworkId `"$ZeroTierNetworkId`"" }
    if ($InstallService) { $argList += " -InstallService" }
    Start-Process powershell.exe -ArgumentList $argList -Verb RunAs
    exit
}

# 1. Install NexusRemote binaries
Write-Host "`n[1/5] Installing NexusRemote to $installDir..." -ForegroundColor Green
$sourceExe = Join-Path $scriptDir "NexusRemote.exe"
if (-not (Test-Path $sourceExe)) {
    $sourceExe = Join-Path $scriptDir "publish\NexusRemote.exe"
}
if (-not (Test-Path $sourceExe)) {
    Write-Host "[ERROR] NexusRemote.exe not found next to installer!" -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}

# Stop running NexusRemote if upgrading
Get-Process -Name "NexusRemote" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

New-Item -ItemType Directory -Path $installDir -Force | Out-Null
Copy-Item $sourceExe (Join-Path $installDir "NexusRemote.exe") -Force
if (Test-Path (Join-Path $scriptDir "allow-firewall.bat")) {
    Copy-Item (Join-Path $scriptDir "allow-firewall.bat") (Join-Path $installDir "allow-firewall.bat") -Force
}

$installedExe = Join-Path $installDir "NexusRemote.exe"

# 2. Create Desktop & Start Menu shortcuts
Write-Host "[2/5] Creating Desktop and Start Menu shortcuts..." -ForegroundColor Green
try {
    $wsh = New-Object -ComObject WScript.Shell
    $desktopShortcut = $wsh.CreateShortcut((Join-Path ([Environment]::GetFolderPath("Desktop")) "NexusRemote.lnk"))
    $desktopShortcut.TargetPath = $installedExe
    $desktopShortcut.WorkingDirectory = $installDir
    $desktopShortcut.Description = "NexusRemote - Remote Desktop & ConPTY Terminal"
    $desktopShortcut.Save()

    $startMenuDir = Join-Path ([Environment]::GetFolderPath("CommonPrograms")) "NexusRemote"
    New-Item -ItemType Directory -Path $startMenuDir -Force | Out-Null
    $startShortcut = $wsh.CreateShortcut((Join-Path $startMenuDir "NexusRemote.lnk"))
    $startShortcut.TargetPath = $installedExe
    $startShortcut.WorkingDirectory = $installDir
    $startShortcut.Save()
} catch {
    Write-Host "[WARN] Could not create shortcut: $($_.Exception.Message)" -ForegroundColor Yellow
}

# 3. Configure Windows Defender Firewall
Write-Host "[3/5] Configuring Windows Defender Firewall (TCP 52100 & UDP 52101)..." -ForegroundColor Green
Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match 'nexusremote' } | Remove-NetFirewallRule -ErrorAction SilentlyContinue

New-NetFirewallRule -DisplayName "NexusRemote Agent (TCP 52100)" -Direction Inbound -LocalPort 52100 -Protocol TCP -Action Allow -Profile Any -EdgeTraversalPolicy Allow | Out-Null
New-NetFirewallRule -DisplayName "NexusRemote Agent (UDP 52101)" -Direction Inbound -LocalPort 52101 -Protocol UDP -Action Allow -Profile Any | Out-Null
New-NetFirewallRule -DisplayName "NexusRemote App" -Direction Inbound -Program $installedExe -Action Allow -Profile Any -EdgeTraversalPolicy Allow | Out-Null

# 4. Install Mesh VPN P2P (Tailscale or ZeroTier)
if ($Vpn -eq "Tailscale") {
    Write-Host "[4/5] Checking / Installing Tailscale Mesh VPN P2P..." -ForegroundColor Green
    $tsExe = Join-Path $env:ProgramFiles "Tailscale\tailscale.exe"
    if (-not (Test-Path $tsExe)) {
        $winget = Get-Command winget -ErrorAction SilentlyContinue
        if ($winget) {
            Write-Host "      Installing Tailscale via winget..." -ForegroundColor Gray
            winget install --id Tailscale.Tailscale -e --accept-package-agreements --accept-source-agreements --silent
        }
        if (-not (Test-Path $tsExe)) {
            Write-Host "      Downloading official Tailscale installer..." -ForegroundColor Gray
            $tmpTs = Join-Path $env:TEMP "tailscale-setup-latest.exe"
            Invoke-WebRequest -Uri "https://pkgs.tailscale.com/stable/tailscale-setup-latest.exe" -OutFile $tmpTs -UseBasicParsing
            Start-Process -FilePath $tmpTs -ArgumentList "/quiet" -Wait
        }
    } else {
        Write-Host "      Tailscale is already installed." -ForegroundColor Gray
    }

    if ((Test-Path $tsExe) -and $TailscaleAuthKey) {
        Write-Host "      Connecting Tailscale using provided Auth Key..." -ForegroundColor Gray
        & $tsExe up --unattended --authkey=$TailscaleAuthKey
    }
}
elseif ($Vpn -eq "ZeroTier") {
    Write-Host "[4/5] Checking / Installing ZeroTier One Mesh VPN P2P..." -ForegroundColor Green
    $ztCli = Join-Path $env:ProgramData "ZeroTier\One\zerotier-cli.bat"
    if (-not (Test-Path $ztCli)) {
        $winget = Get-Command winget -ErrorAction SilentlyContinue
        if ($winget) {
            Write-Host "      Installing ZeroTier One via winget..." -ForegroundColor Gray
            winget install --id ZeroTier.ZeroTierOne -e --accept-package-agreements --accept-source-agreements --silent
        }
        if (-not (Test-Path $ztCli)) {
            Write-Host "      Downloading official ZeroTier One MSI..." -ForegroundColor Gray
            $tmpZt = Join-Path $env:TEMP "ZeroTierOne.msi"
            Invoke-WebRequest -Uri "https://download.zerotier.com/dist/ZeroTier%20One.msi" -OutFile $tmpZt -UseBasicParsing
            Start-Process -FilePath "msiexec.exe" -ArgumentList "/i `"$tmpZt`" /passive" -Wait
        }
    } else {
        Write-Host "      ZeroTier One is already installed." -ForegroundColor Gray
    }

    if ((Test-Path $ztCli) -and $ZeroTierNetworkId) {
        Write-Host "      Joining ZeroTier Network $ZeroTierNetworkId..." -ForegroundColor Gray
        & cmd.exe /c "`"$ztCli`" join $ZeroTierNetworkId"
    }
}
else {
    Write-Host "[4/5] Skipping Mesh VPN installation (LAN-only mode)." -ForegroundColor Yellow
}

# 5. Optional Interactive Unattended Background Agent (Session 1) + Launch GUI
if ($InstallService) {
    Write-Host "[5/5] Installing NexusRemote Interactive Unattended Agent (Session 1)..." -ForegroundColor Green
    sc.exe stop NexusRemote 2>$null | Out-Null
    sc.exe delete NexusRemote 2>$null | Out-Null
    $action = New-ScheduledTaskAction -Execute $installedExe -Argument "--background"
    $trigger = New-ScheduledTaskTrigger -AtLogOn
    $principal = New-ScheduledTaskPrincipal -GroupId "BUILTIN\Users" -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 0)
    Register-ScheduledTask -TaskName "NexusRemote Unattended Agent" -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
} else {
    Write-Host "[5/5] Launching NexusRemote..." -ForegroundColor Green
}

Start-Process -FilePath $installedExe -WorkingDirectory $installDir

Write-Host "`n==================================================================" -ForegroundColor Green
Write-Host "  INSTALLATION COMPLETE!" -ForegroundColor Green
Write-Host "  - App installed to: $installedExe" -ForegroundColor White
Write-Host "  - Firewall opened:  TCP 52100 & UDP 52101" -ForegroundColor White
Write-Host "  - Mesh VPN P2P:     $Vpn ready (click 'Mesh VPN' inside the app)" -ForegroundColor White
Write-Host "==================================================================" -ForegroundColor Green
Start-Sleep -Seconds 3
