@echo off
rem 木材建材・住宅 AI 構築シミュレーター を起動する。dist が無ければ発行してから起動する。
chcp 65001 >nul
pushd "%~dp0"
if not exist "dist\LumberAiSim.exe" (
  echo dist が無いので発行します...
  dotnet publish src\LumberAiSim.App -c Release -o dist -nologo -v:q || pause
)
start "" "dist\LumberAiSim.exe"
popd
