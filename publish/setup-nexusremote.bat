@echo off
setlocal
echo ==================================================================
echo   NexusRemote All-In-One Setup (App + Firewall + Tailscale P2P)
echo ==================================================================
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-nexusremote.ps1" -Vpn Tailscale
