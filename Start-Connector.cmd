@echo off
setlocal
cd /d "%~dp0"
set "ASPNETCORE_ENVIRONMENT=Development"
dotnet "Connector\src\FormsHub.KbConnector.Web\bin\Release\net10.0\FormsHub.KbConnector.Web.dll" --urls http://127.0.0.1:5080
pause
