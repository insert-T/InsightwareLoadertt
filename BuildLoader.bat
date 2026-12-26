@echo off
chcp 65001 >nul
cd /d "%~dp0InsightwareLoader"

echo === InsightwareLoader: сборка через dotnet CLI ===

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [!] Не найден dotnet SDK. Установи: winget install Microsoft.DotNet.SDK.8
    pause
    exit /b 1
)

rem --- Проверка, что файлы в этой папке НОВЫЕ (из v3+) ---
findstr /c:"x:Name=\"AuthView\"" MainWindow.xaml >nul 2>nul
if errorlevel 1 (
    echo [!] В ЭТОЙ ПАПКЕ СТАРЫЙ MainWindow.xaml. Распакуй свежий архив
    echo     в ЧИСТУЮ папку и запусти этот bat ещё раз.
    pause
    exit /b 1
)
findstr /c:"public string Dir" Installer.cs >nul 2>nul
if errorlevel 1 (
    echo [!] В ЭТОЙ ПАПКЕ СТАРЫЙ Installer.cs. Распакуй свежий архив в чистую папку.
    pause
    exit /b 1
)
echo [ok] Файлы свежие, проверка пройдена.

rem --- Полная зачистка сгенерированного ---
if exist bin rmdir /s /q bin
if exist obj rmdir /s /q obj
if exist "%~dp0.vs" rmdir /s /q "%~dp0.vs"

echo === dotnet build ===
dotnet build -c Release
if errorlevel 1 (
    echo.
    echo [!] Сборка упала — пришли ПЕРВУЮ ошибку из списка выше.
    pause
    exit /b 1
)

echo.
echo [ok] Готово: bin\Release\net8.0-windows\InsightwareLoader.exe
pause
