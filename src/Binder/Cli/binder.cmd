@echo off
rem Starts Binder from a terminal: "binder" opens a window, "binder ." the current folder, "binder D:\Work" that folder.
start "" "%~dp0..\Binder.exe" %*
