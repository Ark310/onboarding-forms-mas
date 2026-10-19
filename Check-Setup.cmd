@echo off
cd /d "%~dp0"
dotnet run --project "Coordinator\FormsHub.Coordinator.csproj" --configuration Release --no-build -- --doctor
pause
