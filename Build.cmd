@echo off
setlocal
cd /d "%~dp0"
echo Building FormsHub MAS v0.5.2...
dotnet build FormsHub.MAS.sln --configuration Release --disable-build-servers -m:1
if errorlevel 1 exit /b 1
dotnet "Coordinator\bin\Release\net10.0\FormsHub.Coordinator.dll" --self-test
if errorlevel 1 exit /b 1
dotnet "Tests\FormsHub.Workflow.Checks\bin\Release\net10.0\FormsHub.Workflow.Checks.dll"
if errorlevel 1 exit /b 1
exit /b 0
