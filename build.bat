@echo off
chcp 65001 >nul
set GODOT=%~dp0..\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe
if not exist "%GODOT%" (
    echo НЕ НАЙДЕН ДВИЖОК: %GODOT%
    pause
    exit /b 1
)
mkdir "%~dp0exports\windows" 2>nul
mkdir "%~dp0exports\linux" 2>nul
echo === Сборка Windows ===
"%GODOT%" --headless --path "%~dp0." --export-release "Windows Desktop" "%~dp0exports\windows\CrossRogue.exe"
echo === Сборка Linux ===
"%GODOT%" --headless --path "%~dp0." --export-release "Linux" "%~dp0exports\linux\CrossRogue.x86_64"
echo === Готово. Смотри папку exports ===
pause