@echo off
cd /d "%~dp0"
dotnet run --project "Connector\src\FormsHub.KbConnector.Web\FormsHub.KbConnector.Web.csproj" --configuration Release --no-build --launch-profile FormsHub.KbConnector.Web
pause
