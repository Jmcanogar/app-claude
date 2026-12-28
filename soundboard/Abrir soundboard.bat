@echo off
cd /d "%~dp0"
if not exist ".venv\ok" goto instalar
".venv\Scripts\python.exe" -c "" >nul 2>nul && goto abrir

:instalar
echo Preparando la soundboard. Solo pasa la primera vez y tarda un par de minutos...
set "PY=py -3.11"
%PY% -c "" >nul 2>nul && goto crear
set "PY=py -3"
%PY% -c "" >nul 2>nul && goto crear
set "PY=python"
%PY% -c "" >nul 2>nul && goto crear
echo.
echo Falta Python. Instalalo siguiendo el paso 1 de TUTORIAL.html y vuelve a abrir esto.
pause
exit /b 1

:crear
%PY% -m venv --clear .venv || goto fallo
".venv\Scripts\python.exe" -m pip install -q --disable-pip-version-check -r requirements.txt || goto fallo
echo ok> ".venv\ok"

:abrir
start "" ".venv\Scripts\pythonw.exe" app.py
exit /b 0

:fallo
echo.
echo Algo ha fallado al instalar. Mira el mensaje de arriba y comprueba que tienes internet.
pause
exit /b 1
