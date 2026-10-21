@echo off
setlocal
cd /d "%~dp0"
dotnet "Coordinator\bin\Release\net10.0\FormsHub.Coordinator.dll" --portal live %*
pause
