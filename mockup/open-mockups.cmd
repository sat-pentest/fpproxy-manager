@echo off
rem Serves the FpProxyManager folder on 127.0.0.1:8765 so mockups can load ../ui/fonts (file:// may block web fonts).
rem Close this window to stop the server.
cd /d "%~dp0.."
start "" "http://127.0.0.1:8765/mockup/font-options.html"
start "" "http://127.0.0.1:8765/mockup/flow-backgrounds.html"
python -m http.server 8765 --bind 127.0.0.1
