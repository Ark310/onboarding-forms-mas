@echo off
setlocal
cd /d "%~dp0"
echo FormsHub v0.5.2 - LIVE private internal POC
echo Close the old connector and support windows before starting.
echo.
powershell.exe -NoProfile -Command "$amlSocket = New-Object System.Net.Sockets.TcpClient; try { if ($amlSocket.ConnectAsync('127.0.0.1',5080).Wait(500)) { exit 0 }; exit 1 } catch { exit 1 } finally { $amlSocket.Dispose() }"
if not errorlevel 1 (
 echo Port 5080 is already occupied. Stop the old connector window with Ctrl+C, then run this file again.
 pause
 exit /b 1
)
call Build.cmd
if errorlevel 1 (
 echo Build or checks failed. Nothing was launched.
 pause
 exit /b 1
)
dotnet "PortalBrowserProbe\bin\Release\net10.0\PortalBrowserProbe.dll" doctor
if errorlevel 1 (
 call Start-Private-Login.cmd
 if errorlevel 1 (
  echo Private model login failed. No portal data was read.
  pause
  exit /b 1
 )
)
start "FormsHub v0.5.2 KB Connector" "%ComSpec%" /k call "%~dp0Start-Connector.cmd"
powershell.exe -NoProfile -Command "for ($amlTry=0; $amlTry -lt 30; $amlTry++) { try { $amlHealth=Invoke-RestMethod 'http://127.0.0.1:5080/health' -TimeoutSec 2; if ($amlHealth.status -eq 'RUNNING' -and $amlHealth.key_configured) { exit 0 } } catch {}; Start-Sleep -Seconds 1 }; exit 1"
if errorlevel 1 (
 echo Connector is not ready. Check its window. The existing ReadMe user secret is reused; do not paste keys into chat.
 pause
 exit /b 1
)
start "FormsHub v0.5.2 Portal Activity" "%ComSpec%" /k call "%~dp0Start-Portal.cmd"
call Start-Support.cmd
