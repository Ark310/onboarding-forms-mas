@echo off
setlocal
cd /d "%~dp0"
start "" "http://127.0.0.1:5085"
dotnet "Coordinator\bin\Release\net10.0\FormsHub.Coordinator.dll" --web --portal live
pause
