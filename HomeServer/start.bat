@echo off
setlocal
title HomeServer - Relay Client
pushd "%~dp0" || exit /b 1
node "%~dp0server.js"
set "relayExit=%errorlevel%"
popd
if not "%relayExit%"=="0" pause
exit /b %relayExit%
