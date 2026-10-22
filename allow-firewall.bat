@echo off
setlocal
echo ===================================================
echo   NexusRemote Windows Defender Firewall Configurator
echo ===================================================

:: Check for administrative rights
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [!] Requesting administrative privileges...
    powershell -Command "Start-Process cmd -ArgumentList '/c \"%~fnx0\"' -Verb RunAs"
    exit /b
)

echo [*] Removing any conflicting or blocking firewall rules...
powershell -NoProfile -Command "Remove-NetFirewallRule -DisplayName 'nexusremote.exe' -ErrorAction SilentlyContinue; Remove-NetFirewallRule -DisplayName 'nexusremote.agent.exe' -ErrorAction SilentlyContinue; Remove-NetFirewallRule -DisplayName 'NexusRemote Agent (TCP 52100)' -ErrorAction SilentlyContinue; Remove-NetFirewallRule -DisplayName 'NexusRemote Agent (UDP 52101)' -ErrorAction SilentlyContinue;"

echo [*] Adding Inbound TCP rule for Port 52100 (NexusRemote Control / Screen / Terminal)...
netsh advfirewall firewall add rule name="NexusRemote Agent (TCP 52100)" dir=in action=allow protocol=TCP localport=52100

echo [*] Adding Inbound UDP rule for Port 52101 (NexusRemote LAN Auto-Discovery)...
netsh advfirewall firewall add rule name="NexusRemote Agent (UDP 52101)" dir=in action=allow protocol=UDP localport=52101

:: If NexusRemote.exe is in the same directory, allow it directly
if exist "%~dp0NexusRemote.exe" (
    echo [*] Adding Application Inbound rule for NexusRemote.exe...
    netsh advfirewall firewall add rule name="NexusRemote App" dir=in action=allow program="%~dp0NexusRemote.exe" enable=yes
)

echo.
echo [OK] Windows Defender Firewall has been successfully configured!
echo [OK] TCP 52100 (Remote Connection) and UDP 52101 (LAN Discovery) are now allowed.
echo.
pause
