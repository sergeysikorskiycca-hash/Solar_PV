@echo off
setlocal
set "APP_DIR=%~dp0Solar_Power_Plant_App\publish\win-x64"
set "APP_EXE=%APP_DIR%\Solar_Power_Plant.exe"

if not exist "%APP_EXE%" (
    echo Программа еще не опубликована.
    echo Сначала выполните согласованную публикацию проекта.
    echo Ожидаемый файл:
    echo %APP_EXE%
    pause
    exit /b 1
)

start "" "%APP_EXE%"
endlocal
