@echo off
setlocal
cd /d "%~dp0"
set "CODEX_HOME=%LOCALAPPDATA%\FormsHubProbe\codex-home"
echo Signing in to the dedicated review login. Choose your Contoso ChatGPT account.
echo This uses ChatGPT sign-in, not an API key. No existing credentials are copied.
node "%APPDATA%\npm\node_modules\@openai\codex\bin\codex.js" login
exit /b %errorlevel%
