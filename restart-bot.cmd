@echo off
set "version="
if exist "%~dp0bot\current.txt" set /p version=<"%~dp0bot\current.txt"
set "helper=%~dp0bot\versions\%version%\CozyBotHelper.exe"
if not exist "%helper%" goto missing
start "" "%helper%" restart
exit /b

:missing
echo The restart tool isn't where it should be:
echo "%helper%"
pause
