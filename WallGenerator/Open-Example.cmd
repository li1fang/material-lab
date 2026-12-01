@echo off
setlocal
pushd "%~dp0"
python wallgen.py play examples/brick-window.json
if errorlevel 1 pause
popd
