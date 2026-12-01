# PluginUpdater

Keeps all your Ireground plugins and Windows apps up to date from one window.

## Install

Go to **Releases** → download `PluginUpdater-Setup-x.y.z.exe` → run it. No admin needed.
(If Windows says "Windows protected your PC": **More info → Run anyway**.)

## What it does

- Finds every Ireground repo on GitHub that publishes a Windows build — **new plugins show up by themselves**.
- **Plugins** section: VST3s, installed into `C:\Program Files\Common Files\VST3` (change it with **VST3 folder…**).
- **Apps** section: Cubby, BlendIn, Versecut, WhatYouHear, Quick Mark and PluginUpdater itself.
- Shows *Installed* vs *Latest* for each, with **Update all** for everything that's ticked.
- **Tick box** on each row: untick to skip it (skipped items are left out of *Update all*).
- **What's new**: the latest changes; ones newer than what you have get a blue dot.
- **Roll back**: goes back to the previous version. Press it again to return.
- Warns you if **REAPER/Bitwig** is open (Windows locks loaded plugins, so they can't be replaced).
- Windows asks for admin permission **once per update run** (Program Files needs it).
- **Check for updates when Windows starts**: checks quietly ~20 s after startup and only shows a tray
  notification if something's new.

## Plugin list

[PLUGINS.md](PLUGINS.md) lists every plugin with a screenshot. It updates itself every 6 hours when a plugin is new or has a new build.

## Notes

- Your data is in `%LOCALAPPDATA%\PluginUpdater` (settings, the last backup of each plugin/app, cache).
- Portable apps (Cubby, Quick Mark): the first time, it asks where the app lives. Files the app keeps in its
  own folder (like Cubby's settings) are left alone.
- Every plugin repo publishes its newest build as a `latest` release; that's what PluginUpdater installs.
