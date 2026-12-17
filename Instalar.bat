@echo off
rem Crea la tarea que arranca el monitor al iniciar sesion y el acceso directo del escritorio.
start "" "%~dp0MonitorPC.exe" --instalar
