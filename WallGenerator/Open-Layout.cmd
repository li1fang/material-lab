@echo off
setlocal
pushd "%~dp0"
python wallgen.py play examples/west-fence.json
if errorlevel 1 pause
popd
