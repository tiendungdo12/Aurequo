@echo off
call "%~dp0run.cmd" --debug %*
exit /b %ERRORLEVEL%
