@echo off
setlocal
set "APP_DIR=%~dp0"
set "APP_EXE=%APP_DIR%Solar_Power_Plant.exe"

if not exist "%APP_EXE%" (
    echo Solar Power Plant не найдена в этой папке.
    echo Ожидаемый файл:
    echo %APP_EXE%
    pause
    exit /b 1
)

start "" "%APP_EXE%"
endlocal
